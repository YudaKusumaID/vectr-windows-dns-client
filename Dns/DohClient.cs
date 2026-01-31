using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.IO;
using Vectr.Services;

namespace Vectr.Dns;

/// <summary>
/// DNS over HTTPS (DoH) client - RFC 8484.
/// Uses HTTP POST to send DNS queries.
/// Uses Bootstrap DNS to resolve server hostname, bypassing system DNS loop.
/// </summary>
public class DohClient : IDnsClient
{
    
    private readonly string _serverUrl;
    private readonly string _hostname;
    private readonly int _port;
    private HttpClient? _httpClient;
    private IPAddress? _resolvedAddress;
    private bool _disposed;
    private bool _isReconnecting;

    public DnsClientState State { get; private set; } = DnsClientState.Disconnected;

    public DohClient(string serverUrl)
    {
        // Normalize URL - ensure https:// prefix
        var url = serverUrl;
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = $"https://{url}";
        }

        // Parse URL to check path
        var uri = new Uri(url);
        _hostname = uri.Host;
        _port = uri.Port == -1 ? 443 : uri.Port;
        
        // If no path or just /, add /dns-query
        if (string.IsNullOrEmpty(uri.AbsolutePath) || uri.AbsolutePath == "/")
        {
            var builder = new UriBuilder(uri)
            {
                Path = "/dns-query"
            };
            _serverUrl = builder.Uri.ToString();
        }
        else
        {
            _serverUrl = uri.ToString();
        }
        
        System.Diagnostics.Debug.WriteLine($"DoH Client URL: {_serverUrl}");
    }

    /// <summary>
    /// Create a DohClient from a https:// URL.
    /// </summary>
    public static DohClient FromUrl(string url)
    {
        return new DohClient(url);
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        State = DnsClientState.Connecting;
        
        try
        {
            // Resolve hostname using System DNS (OS Default)
            // This runs BEFORE Vectr sets System DNS to 127.0.0.1, so it uses the ISP/Router DNS
            var addresses = await System.Net.Dns.GetHostAddressesAsync(_hostname, cancellationToken);
            
            if (addresses.Length == 0)
            {
                throw new InvalidOperationException($"Could not resolve {_hostname}");
            }
            
            // Prefer IPv4 for compatibility
            _resolvedAddress = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) 
                               ?? addresses[0];
            
            System.Diagnostics.Debug.WriteLine($"DoH: Resolved {_hostname} to {_resolvedAddress}");
            
            // Create HttpClient with custom handler that uses pre-resolved IP
            var handler = new SocketsHttpHandler
            {
                ConnectCallback = async (context, ct) =>
                {
                    // Connect directly to resolved IP instead of doing DNS lookup
                    var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        await socket.ConnectAsync(_resolvedAddress!, _port, ct);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                },
                PooledConnectionLifetime = TimeSpan.FromMinutes(10)
            };

            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            _httpClient.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/dns-message"));
            
            State = DnsClientState.Connected;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"DoH: Connect failed: {ex.Message}");
            State = DnsClientState.Error;
            throw new InvalidOperationException($"Failed to connect to DoH server: {ex.Message}", ex);
        }
    }

    public async Task<byte[]> QueryRawAsync(byte[] queryBytes, CancellationToken cancellationToken = default)
    {
        // Fail-fast: If we're reconnecting, throw immediately
        if (_isReconnecting)
        {
            throw new InvalidOperationException("DoH client is reconnecting, try again later");
        }
        
        // Use timeout for the entire query operation
        using var timeoutCts = new CancellationTokenSource(DnsClientConfig.QueryTimeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        
        try
        {
            // If not connected, fail immediately and trigger background reconnect
            if (_httpClient == null)
            {
                TriggerBackgroundReconnect(cancellationToken);
                throw new InvalidOperationException("DoH not connected, reconnecting in background");
            }

            // Create request with DNS message content type
            using var request = new HttpRequestMessage(HttpMethod.Post, _serverUrl);
            request.Headers.UserAgent.ParseAdd("Vectr/1.0");
            request.Content = new ByteArrayContent(queryBytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");

            // Send POST request
            using var response = await _httpClient.PostAsync(_serverUrl, request.Content, linkedCts.Token);
            
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"DoH response: {(int)response.StatusCode} ({response.ReasonPhrase})");
            }

            return await response.Content.ReadAsByteArrayAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"DoH query timed out after {DnsClientConfig.QueryTimeoutMs}ms");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException)
        {
            // Connection error - trigger background reconnect
            System.Diagnostics.Debug.WriteLine($"DoH connection error: {ex.Message}");
            TriggerBackgroundReconnect(cancellationToken);
            throw;
        }
    }
    
    private void TriggerBackgroundReconnect(CancellationToken cancellationToken)
    {
        if (_isReconnecting) return;
        
        _isReconnecting = true;
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeoutCts = new CancellationTokenSource(DnsClientConfig.ConnectionTimeoutMs);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
                await ConnectAsync(linkedCts.Token);
                System.Diagnostics.Debug.WriteLine("DoH: Background reconnect successful");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DoH: Background reconnect failed: {ex.Message}");
            }
            finally
            {
                _isReconnecting = false;
            }
        }, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;

        _httpClient?.Dispose();
        State = DnsClientState.Disconnected;

        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
}

