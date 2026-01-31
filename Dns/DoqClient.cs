using System.Buffers.Binary;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Threading;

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
    private readonly ReaderWriterLockSlim _queryLock = new(LockRecursionPolicy.SupportsRecursion);
    private bool _disposed;
    private int _reconnectingState = 0; // 0 = not reconnecting, 1 = reconnecting
    private DateTime _lastActivity = DateTime.UtcNow;
    private System.Threading.Timer? _keepaliveTimer;
    private string? _lastError;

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

    /// <summary>
    /// Last error message for debugging.
    /// </summary>
    public string? LastError => _lastError;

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
            if (IsConnectionHealthy())
                return; // Already connected and healthy

            // Clean up any existing connection first
            if (_connection != null)
            {
                await CleanupConnectionAsync();
            }

            SetState(DoqConnectionState.Connecting);
            _lastError = null;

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
                    _lastError = $"Failed to resolve DoQ host '{_serverHost}': {ex.Message}";
                    throw new Exception(_lastError, ex);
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
                    TargetHost = _serverHost,
                    RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                    {
                        // Accept all certificates - DoQ servers may use self-signed certs
                        // In production, you may want to validate properly
                        return true;
                    }
                }
            };

            _connection = await QuicConnection.ConnectAsync(options, cancellationToken);
            _lastActivity = DateTime.UtcNow;
            
            // Start keepalive timer
            StartKeepaliveTimer();
            
            SetState(DoqConnectionState.Connected);
            System.Diagnostics.Debug.WriteLine($"DoQ: Connected to {_serverHost}:{_serverPort}");
        }
        catch (Exception ex)
        {
            _lastError = $"{ex.GetType().Name}: {ex.Message}";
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
        // Validate connection is healthy before proceeding
        if (!IsConnectionHealthy())
        {
            throw new InvalidOperationException("DoQ connection is not healthy. Call ConnectAsync first.");
        }

        // Encode the query
        var queryBytes = query.ToBytes();

        // DoQ uses length-prefixed messages (2 bytes, big-endian)
        var prefixedQuery = new byte[2 + queryBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(prefixedQuery.AsSpan(0, 2), (ushort)queryBytes.Length);
        queryBytes.CopyTo(prefixedQuery, 2);

        // Open a bidirectional stream for this query with proper locking
        QuicStream? stream = null;
        try
        {
            _queryLock.EnterReadLock();
            try
            {
                if (!IsConnectionHealthy())
                {
                    throw new InvalidOperationException("DoQ connection lost during query preparation");
                }
                
                stream = await _connection!.OpenOutboundStreamAsync(
                    QuicStreamType.Bidirectional,
                    cancellationToken);
            }
            finally
            {
                _queryLock.ExitReadLock();
            }

            // Send query
            await stream.WriteAsync(prefixedQuery, cancellationToken);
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

            _lastActivity = DateTime.UtcNow;
            return DnsMessage.Parse(responseBuffer);
        }
        finally
        {
            // Ensure stream is properly disposed
            if (stream != null)
            {
                try
                {
                    await stream.DisposeAsync();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"DoQ: Stream dispose error: {ex.Message}");
                }
            }
        }
    }

    /// <summary>
    /// Send a DNS query using raw bytes and return raw response bytes.
    /// Fail-fast mode: no retry, background reconnect on failure.
    /// </summary>
    public async Task<byte[]> QueryRawAsync(byte[] queryBytes, CancellationToken cancellationToken = default)
    {
        // Fail-fast: If we're reconnecting, throw immediately
        if (Interlocked.CompareExchange(ref _reconnectingState, 0, 0) == 1)
        {
            throw new InvalidOperationException("DoQ client is reconnecting, try again later");
        }

        using var timeoutCts = new CancellationTokenSource(DnsClientConfig.QueryTimeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        QuicStream? stream = null;
        try
        {
            // Check connection health with proper synchronization
            _queryLock.EnterReadLock();
            try
            {
                if (!IsConnectionHealthy())
                {
                    TriggerBackgroundReconnect(cancellationToken);
                    throw new InvalidOperationException("DoQ not connected or unhealthy, reconnecting in background");
                }
                
                stream = await _connection!.OpenOutboundStreamAsync(
                    QuicStreamType.Bidirectional,
                    linkedCts.Token);
            }
            finally
            {
                _queryLock.ExitReadLock();
            }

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

            _lastActivity = DateTime.UtcNow;
            return responseBuffer;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"DoQ query timed out after {DnsClientConfig.QueryTimeoutMs}ms");
        }
        catch (Exception ex) when (ex is QuicException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            _lastError = $"{ex.GetType().Name}: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"DoQ connection error: {_lastError}");
            await HandleConnectionFailureAsync(cancellationToken);
            throw;
        }
        finally
        {
            // Ensure stream is properly disposed
            if (stream != null)
            {
                try
                {
                    await stream.DisposeAsync();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"DoQ: Stream dispose error: {ex.Message}");
                }
            }
        }
    }

    /// <summary>
    /// Check if the connection is healthy and usable.
    /// </summary>
    private bool IsConnectionHealthy()
    {
        if (_connection == null)
            return false;

        try
        {
            // Check if connection is still open
            // Note: QuicConnection doesn't expose ClosedByPeer directly in all versions
            // We rely on exception handling during stream operations as the primary detection method
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task HandleConnectionFailureAsync(CancellationToken cancellationToken)
    {
        await DisconnectAsync();
        TriggerBackgroundReconnect(cancellationToken);
    }

    private void TriggerBackgroundReconnect(CancellationToken cancellationToken)
    {
        // Use Interlocked to ensure only one reconnect happens at a time
        if (Interlocked.CompareExchange(ref _reconnectingState, 1, 0) != 0)
            return; // Already reconnecting

        _ = Task.Run(async () =>
        {
            try
            {
                // Wait a bit before reconnecting to avoid rapid reconnection loops
                await Task.Delay(1000, cancellationToken);
                
                using var timeoutCts = new CancellationTokenSource(DnsClientConfig.ConnectionTimeoutMs);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
                await ConnectAsync(linkedCts.Token);
                System.Diagnostics.Debug.WriteLine("DoQ: Background reconnect successful");
            }
            catch (Exception ex)
            {
                _lastError = $"Background reconnect failed: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"DoQ: {_lastError}");
            }
            finally
            {
                Interlocked.Exchange(ref _reconnectingState, 0);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Start the keepalive timer to maintain connection health.
    /// </summary>
    private void StartKeepaliveTimer()
    {
        StopKeepaliveTimer();
        _keepaliveTimer = new System.Threading.Timer(
            _ => _ = SendKeepaliveAsync(),
            null,
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// Stop the keepalive timer.
    /// </summary>
    private void StopKeepaliveTimer()
    {
        _keepaliveTimer?.Dispose();
        _keepaliveTimer = null;
    }

    /// <summary>
    /// Send a keepalive query to keep the connection alive.
    /// </summary>
    private async Task SendKeepaliveAsync()
    {
        // Only send keepalive if connection has been idle for more than 2 minutes
        if (DateTime.UtcNow - _lastActivity < TimeSpan.FromMinutes(2))
            return;

        if (!IsConnectionHealthy())
            return;

        try
        {
            // Send a DNS query for root servers (.") - lightweight keepalive
            var keepaliveQuery = new byte[] { 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 1 };
            _ = await QueryRawAsync(keepaliveQuery, CancellationToken.None);
            System.Diagnostics.Debug.WriteLine("DoQ: Keepalive successful");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"DoQ: Keepalive failed: {ex.Message}");
            // Connection is likely dead, trigger reconnect
            await HandleConnectionFailureAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// Disconnect from the server.
    /// </summary>
    public async Task DisconnectAsync()
    {
        await _connectionLock.WaitAsync();
        try
        {
            StopKeepaliveTimer();
            await CleanupConnectionAsync();
            SetState(DoqConnectionState.Disconnected);
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    /// <summary>
    /// Clean up the connection without changing state.
    /// </summary>
    private async Task CleanupConnectionAsync()
    {
        if (_connection != null)
        {
            try
            {
                await _connection.CloseAsync(0);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DoQ: Error closing connection: {ex.Message}");
            }
            
            try
            {
                await _connection.DisposeAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DoQ: Error disposing connection: {ex.Message}");
            }
            
            _connection = null;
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

        StopKeepaliveTimer();
        await DisconnectAsync();
        _connectionLock.Dispose();
        _queryLock.Dispose();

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
