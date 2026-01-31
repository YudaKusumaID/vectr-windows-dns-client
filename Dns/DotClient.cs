using System.Buffers.Binary;
using System.IO;
using System.Net.Security;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Vectr.Dns;

/// <summary>
/// DNS over TLS (DoT) client - RFC 7858.
/// Uses TCP with TLS on port 853.
/// </summary>
public class DotClient : IDnsClient
{

    private readonly string _serverHost;
    private readonly int _serverPort;
    private TcpClient? _tcpClient;
    private SslStream? _sslStream;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private bool _disposed;
    private bool _isReconnecting;

    public DnsClientState State { get; private set; } = DnsClientState.Disconnected;

    public DotClient(string serverHost, int serverPort = 853)
    {
        _serverHost = serverHost;
        _serverPort = serverPort;
    }

    /// <summary>
    /// Create a DotClient from a tls:// URL.
    /// </summary>
    public static DotClient FromUrl(string url)
    {
        var (host, port) = DnsClientUtils.ParseUrl(url, "tls://", DnsClientConfig.DefaultDotPort);
        return new DotClient(host, port);
    }

    private IPAddress? _cachedServerIp;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        await _connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (_sslStream != null)
                return; // Already connected

            State = DnsClientState.Connecting;

            // Resolve and cache IP if not already cached
            if (_cachedServerIp == null)
            {
                try
                {
                    var ips = await System.Net.Dns.GetHostAddressesAsync(_serverHost, cancellationToken);
                    _cachedServerIp = ips.FirstOrDefault(i => i.AddressFamily == AddressFamily.InterNetwork) ?? ips.FirstOrDefault();

                    if (_cachedServerIp == null)
                        throw new Exception($"Could not resolve IP for {_serverHost}");

                    System.Diagnostics.Debug.WriteLine($"DoT: Resolved {_serverHost} to {_cachedServerIp}");
                }
                catch (Exception ex)
                {
                    throw new Exception($"Failed to resolve DoT host '{_serverHost}': {ex.Message}", ex);
                }
            }

            _tcpClient = new TcpClient();
            await _tcpClient.ConnectAsync(_cachedServerIp, _serverPort, cancellationToken);

            _sslStream = new SslStream(
                _tcpClient.GetStream(),
                leaveInnerStreamOpen: false,
                userCertificateValidationCallback: null);

            var sslOptions = new SslClientAuthenticationOptions
            {
                TargetHost = _serverHost,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            };

            await _sslStream.AuthenticateAsClientAsync(sslOptions, cancellationToken);

            State = DnsClientState.Connected;
        }
        catch
        {
            State = DnsClientState.Error;
            throw;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async Task<byte[]> QueryRawAsync(byte[] queryBytes, CancellationToken cancellationToken = default)
    {
        // Use timeout for the entire query operation
        using var timeoutCts = new CancellationTokenSource(DnsClientConfig.QueryTimeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        if (_isReconnecting)
        {
            var waitStart = DateTime.UtcNow;
            while (_isReconnecting && (DateTime.UtcNow - waitStart).TotalMilliseconds < 3000)
            {
                await Task.Delay(50, linkedCts.Token);
            }

            if (_isReconnecting)
            {
                throw new InvalidOperationException("DoT client reconnection taking too long");
            }
        }

        // If not connected, trigger reconnect and wait briefly
        if (_sslStream == null || State != DnsClientState.Connected)
        {
            TriggerBackgroundReconnect(cancellationToken);

            // Wait briefly for reconnection to complete
            var waitStart = DateTime.UtcNow;
            while (State != DnsClientState.Connected && (DateTime.UtcNow - waitStart).TotalMilliseconds < 3000)
            {
                await Task.Delay(50, linkedCts.Token);
            }

            if (State != DnsClientState.Connected)
            {
                throw new InvalidOperationException("DoT connection failed");
            }
        }

        // Try to acquire lock with reasonable timeout
        if (!await _connectionLock.WaitAsync(2000, linkedCts.Token))
        {
            throw new TimeoutException("DoT client busy, query timed out waiting for lock");
        }

        try
        {
            // Double-check connection state after acquiring lock
            if (_sslStream == null || State != DnsClientState.Connected)
            {
                TriggerBackgroundReconnect(cancellationToken);
                throw new InvalidOperationException("DoT not connected, reconnecting in background");
            }

            // DoT uses TCP length prefix (2 bytes, big-endian)
            var prefixedQuery = new byte[2 + queryBytes.Length];
            BinaryPrimitives.WriteUInt16BigEndian(prefixedQuery.AsSpan(0, 2), (ushort)queryBytes.Length);
            queryBytes.CopyTo(prefixedQuery, 2);

            // Send query
            await _sslStream.WriteAsync(prefixedQuery, linkedCts.Token);
            await _sslStream.FlushAsync(linkedCts.Token);

            // Read response length prefix
            var lengthBuffer = new byte[2];
            await ReadExactAsync(_sslStream, lengthBuffer, linkedCts.Token);
            var responseLength = BinaryPrimitives.ReadUInt16BigEndian(lengthBuffer);

            // Read response body
            var responseBuffer = new byte[responseLength];
            await ReadExactAsync(_sslStream, responseBuffer, linkedCts.Token);

            return responseBuffer;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"DoT query timed out after {DnsClientConfig.QueryTimeoutMs}ms");
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Connection error - clean up and trigger background reconnect
            System.Diagnostics.Debug.WriteLine($"DoT connection error: {ex.Message}");
            await CleanupConnectionAsync();
            TriggerBackgroundReconnect(cancellationToken);
            throw;
        }
        finally
        {
            if (_connectionLock.CurrentCount == 0)
            {
                _connectionLock.Release();
            }
        }
    }

    private async Task CleanupConnectionAsync()
    {
        try
        {
            if (_sslStream != null) await _sslStream.DisposeAsync();
            if (_tcpClient != null) _tcpClient.Dispose();
        }
        catch { }

        _sslStream = null;
        _tcpClient = null;
        State = DnsClientState.Disconnected;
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
                System.Diagnostics.Debug.WriteLine("DoT: Background reconnect successful");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DoT: Background reconnect failed: {ex.Message}");
            }
            finally
            {
                _isReconnecting = false;
            }
        }, cancellationToken);
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead), ct);
            if (read == 0)
                throw new EndOfStreamException("Connection closed by server");
            totalRead += read;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (_sslStream != null)
        {
            await _sslStream.DisposeAsync();
            _sslStream = null;
        }

        _tcpClient?.Dispose();
        _tcpClient = null;

        _connectionLock.Dispose();
        State = DnsClientState.Disconnected;

        GC.SuppressFinalize(this);
    }
}
