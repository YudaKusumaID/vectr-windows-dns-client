using System.Buffers.Binary;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;

namespace Vectr.Dns;

/// <summary>
/// DNS over QUIC client using System.Net.Quic.
/// Implements RFC 9250 (DNS over Dedicated QUIC Connections).
/// </summary>
public class DoqClient : IDnsClient
{

    private readonly string _serverHost;
    private readonly int _serverPort;
    private QuicConnection? _connection;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private bool _disposed;
    private bool _isReconnecting;

    /// <summary>
    /// Event raised when connection state changes.
    /// </summary>
    public event EventHandler<DoqConnectionState>? ConnectionStateChanged;

    /// <summary>
    /// Current connection state (legacy).
    /// </summary>
    public DoqConnectionState DoqState { get; private set; } = DoqConnectionState.Disconnected;

    /// <summary>
    /// Current connection state (IDnsClient interface).
    /// </summary>
    public DnsClientState State => DoqState switch
    {
        DoqConnectionState.Disconnected => DnsClientState.Disconnected,
        DoqConnectionState.Connecting => DnsClientState.Connecting,
        DoqConnectionState.Connected => DnsClientState.Connected,
        DoqConnectionState.Error => DnsClientState.Error,
        _ => DnsClientState.Disconnected
    };

    public DoqClient(string serverHost, int serverPort = 853)
    {
        _serverHost = serverHost;
        _serverPort = serverPort;
    }

    /// <summary>
    /// Create a DoqClient from a quic:// URL.
    /// </summary>
    public static DoqClient FromUrl(string url)
    {
        var (host, port) = DnsClientUtils.ParseUrl(url, "quic://", DnsClientConfig.DefaultDoqPort);
        return new DoqClient(host, port);
    }

    /// <summary>
    /// Connect to the DoQ server.
    /// </summary>
    private IPAddress? _cachedServerIp;

    /// <summary>
    /// Connect to the DoQ server.
    /// </summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        await _connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection != null)
                return; // Already connected

            SetState(DoqConnectionState.Connecting);

            // Resolve and cache IP if not already cached
            if (_cachedServerIp == null)
            {
                try
                {
                    var ips = await System.Net.Dns.GetHostAddressesAsync(_serverHost, cancellationToken);
                    _cachedServerIp = ips.FirstOrDefault(i => i.AddressFamily == AddressFamily.InterNetwork) ?? ips.FirstOrDefault();

                    if (_cachedServerIp == null)
                        throw new Exception($"Could not resolve IP for {_serverHost}");

                    System.Diagnostics.Debug.WriteLine($"DoQ: Resolved {_serverHost} to {_cachedServerIp}");
                }
                catch (Exception ex)
                {
                    throw new Exception($"Failed to resolve DoQ host '{_serverHost}': {ex.Message}", ex);
                }
            }

            var options = new QuicClientConnectionOptions
            {
                RemoteEndPoint = new IPEndPoint(_cachedServerIp, _serverPort),
                DefaultCloseErrorCode = 0,
                DefaultStreamErrorCode = 0,
                MaxInboundUnidirectionalStreams = 0,
                MaxInboundBidirectionalStreams = 100,
                ClientAuthenticationOptions = new SslClientAuthenticationOptions
                {
                    ApplicationProtocols = new List<SslApplicationProtocol>
                    {
                        new("doq")
                    },
                    TargetHost = _serverHost
                }
            };

            _connection = await QuicConnection.ConnectAsync(options, cancellationToken);
            SetState(DoqConnectionState.Connected);
        }
        catch
        {
            SetState(DoqConnectionState.Error);
            throw;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    /// <summary>
    /// Send a DNS query and receive the response.
    /// </summary>
    public async Task<DnsMessage> QueryAsync(DnsMessage query, CancellationToken cancellationToken = default)
    {
        if (_connection == null)
        {
            throw new InvalidOperationException("Not connected. Call ConnectAsync first.");
        }

        // Encode the query
        var queryBytes = query.ToBytes();

        // DoQ uses length-prefixed messages (2 bytes, big-endian)
        var prefixedQuery = new byte[2 + queryBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(prefixedQuery.AsSpan(0, 2), (ushort)queryBytes.Length);
        queryBytes.CopyTo(prefixedQuery, 2);

        // Open a bidirectional stream for this query
        await using var stream = await _connection.OpenOutboundStreamAsync(
            QuicStreamType.Bidirectional,
            cancellationToken);

        // Send query
        await stream.WriteAsync(prefixedQuery, cancellationToken);

        // Signal that we're done sending
        stream.CompleteWrites();

        // Read response length prefix
        var lengthBuffer = new byte[2];
        var bytesRead = await ReadExactAsync(stream, lengthBuffer, cancellationToken);
        if (bytesRead < 2)
        {
            throw new InvalidOperationException("Failed to read response length");
        }

        var responseLength = BinaryPrimitives.ReadUInt16BigEndian(lengthBuffer);

        // Read response body
        var responseBuffer = new byte[responseLength];
        bytesRead = await ReadExactAsync(stream, responseBuffer, cancellationToken);
        if (bytesRead < responseLength)
        {
            throw new InvalidOperationException($"Incomplete response: expected {responseLength}, got {bytesRead}");
        }

        return DnsMessage.Parse(responseBuffer);
    }

    /// <summary>
    /// Send a DNS query using raw bytes and return raw response bytes.
    /// Fail-fast mode: no retry, background reconnect on failure.
    /// </summary>
    public async Task<byte[]> QueryRawAsync(byte[] queryBytes, CancellationToken cancellationToken = default)
    {
        // Fail-fast: If we're reconnecting, throw immediately
        if (_isReconnecting)
        {
            throw new InvalidOperationException("DoQ client is reconnecting, try again later");
        }

        using var timeoutCts = new CancellationTokenSource(DnsClientConfig.QueryTimeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            // If not connected, fail immediately and trigger background reconnect
            if (_connection == null)
            {
                TriggerBackgroundReconnect(cancellationToken);
                throw new InvalidOperationException("DoQ not connected, reconnecting in background");
            }

            await using var stream = await _connection.OpenOutboundStreamAsync(
                QuicStreamType.Bidirectional,
                linkedCts.Token);

            // DoQ uses length-prefixed messages
            var prefixedQuery = new byte[2 + queryBytes.Length];
            BinaryPrimitives.WriteUInt16BigEndian(prefixedQuery.AsSpan(0, 2), (ushort)queryBytes.Length);
            queryBytes.CopyTo(prefixedQuery, 2);

            await stream.WriteAsync(prefixedQuery, linkedCts.Token);
            stream.CompleteWrites();

            // Read response
            var lengthBuffer = new byte[2];
            await ReadExactAsync(stream, lengthBuffer, linkedCts.Token);
            var responseLength = BinaryPrimitives.ReadUInt16BigEndian(lengthBuffer);

            var responseBuffer = new byte[responseLength];
            await ReadExactAsync(stream, responseBuffer, linkedCts.Token);

            return responseBuffer;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"DoQ query timed out after {DnsClientConfig.QueryTimeoutMs}ms");
        }
        catch (Exception ex) when (ex is QuicException or SocketException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine($"DoQ connection error: {ex.Message}");
            await DisconnectAsync();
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
                System.Diagnostics.Debug.WriteLine("DoQ: Background reconnect successful");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DoQ: Background reconnect failed: {ex.Message}");
            }
            finally
            {
                _isReconnecting = false;
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Disconnect from the server.
    /// </summary>
    public async Task DisconnectAsync()
    {
        await _connectionLock.WaitAsync();
        try
        {
            if (_connection != null)
            {
                await _connection.CloseAsync(0);
                await _connection.DisposeAsync();
                _connection = null;
            }
            SetState(DoqConnectionState.Disconnected);
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private static async Task<int> ReadExactAsync(QuicStream stream, byte[] buffer, CancellationToken ct)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead), ct);
            if (read == 0)
                break;
            totalRead += read;
        }
        return totalRead;
    }

    private void SetState(DoqConnectionState state)
    {
        DoqState = state;
        ConnectionStateChanged?.Invoke(this, state);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await DisconnectAsync();
        _connectionLock.Dispose();

        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// DoQ connection states.
/// </summary>
public enum DoqConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Error
}
