using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Vectr.Services;

namespace Vectr.Dns;

/// <summary>
/// Local DNS proxy server that listens on UDP port 53.
/// Forwards queries to the DNS server (DoQ, DoT, or DoH) and returns responses.
/// </summary>
public class DnsProxyServer : IAsyncDisposable
{
    private readonly int _port;
    private UdpClient? _udpListener;
    private IDnsClient? _dnsClient;
    private CancellationTokenSource? _cts;
    private Task? _listenerTask;
    private bool _disposed;

    /// <summary>
    /// Event raised when the proxy state changes.
    /// </summary>
    public event EventHandler<DnsProxyState>? StateChanged;

    /// <summary>
    /// Event raised when a query is processed successfully.
    /// </summary>
    public event EventHandler<DnsQueryEventArgs>? QueryProcessed;

    /// <summary>
    /// Event raised when a query fails.
    /// </summary>
    public event EventHandler<DnsQueryErrorEventArgs>? QueryFailed;

    /// <summary>
    /// Event raised when a domain is blocked by filter.
    /// </summary>
    public event EventHandler<DnsQueryBlockedEventArgs>? QueryBlocked;

    /// <summary>
    /// Current proxy state.
    /// </summary>
    public DnsProxyState State { get; private set; } = DnsProxyState.Stopped;

    /// <summary>
    /// Statistics.
    /// </summary>
    public DnsProxyStats Stats { get; } = new();

    /// <summary>
    /// Domain filter service for blocklist/whitelist.
    /// </summary>
    public DomainFilterService? Filter { get; set; }

    public DnsProxyServer(int port = 53)
    {
        _port = port;
    }

    /// <summary>
    /// Start the DNS proxy server.
    /// </summary>
    /// <param name="serverUrl">DNS server URL (quic://, tls://, or https://)</param>
    public async Task StartAsync(string serverUrl, CancellationToken cancellationToken = default)
    {
        if (State == DnsProxyState.Running)
            return;

        SetState(DnsProxyState.Starting);

        try
        {
            // Create appropriate DNS client based on protocol
            _dnsClient = CreateDnsClient(serverUrl);
            await _dnsClient.ConnectAsync(cancellationToken);

            // Create UDP listener with larger buffer for DoH/DoT responses
            _udpListener = new UdpClient(new IPEndPoint(IPAddress.Loopback, _port));
            
            // Set larger buffer sizes - DNS over HTTPS can return large responses
            _udpListener.Client.SendBufferSize = 65535;
            _udpListener.Client.ReceiveBufferSize = 65535;

            // Start listener loop
            _cts = new CancellationTokenSource();
            _listenerTask = ListenerLoopAsync(_cts.Token);

            SetState(DnsProxyState.Running);
        }
        catch
        {
            SetState(DnsProxyState.Error);
            throw;
        }
    }

    /// <summary>
    /// Create the appropriate DNS client based on URL protocol.
    /// </summary>
    private static IDnsClient CreateDnsClient(string serverUrl)
    {
        var url = serverUrl.ToLowerInvariant();

        if (url.StartsWith("quic://"))
        {
            return DoqClient.FromUrl(serverUrl);
        }
        else if (url.StartsWith("tls://"))
        {
            return DotClient.FromUrl(serverUrl);
        }
        else if (url.StartsWith("https://"))
        {
            return DohClient.FromUrl(serverUrl);
        }
        else
        {
            // Default to DoQ if no protocol specified
            return DoqClient.FromUrl($"quic://{serverUrl}");
        }
    }

    /// <summary>
    /// Stop the DNS proxy server.
    /// </summary>
    public async Task StopAsync()
    {
        if (State == DnsProxyState.Stopped)
            return;

        SetState(DnsProxyState.Stopping);

        // Cancel listener
        _cts?.Cancel();

        // Wait for listener to complete
        if (_listenerTask != null)
        {
            try
            {
                await _listenerTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (OperationCanceledException) { }
            catch (TimeoutException) { }
        }

        // Cleanup
        _udpListener?.Close();
        _udpListener?.Dispose();
        _udpListener = null;

        if (_dnsClient != null)
        {
            await _dnsClient.DisposeAsync();
            _dnsClient = null;
        }

        _cts?.Dispose();
        _cts = null;

        SetState(DnsProxyState.Stopped);
    }

    private async Task ListenerLoopAsync(CancellationToken cancellationToken)
    {
        if (_udpListener == null || _dnsClient == null)
            return;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // Receive DNS query
                var result = await _udpListener.ReceiveAsync(cancellationToken);
                var queryBytes = result.Buffer;
                var clientEndpoint = result.RemoteEndPoint;

                Stats.QueriesReceived++;

                // Process in background (don't await)
                _ = ProcessQueryAsync(queryBytes, clientEndpoint, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.Interrupted)
            {
                break;
            }
            catch (Exception ex)
            {
                Stats.Errors++;
                // Log error but continue
                System.Diagnostics.Debug.WriteLine($"DNS Proxy error: {ex.Message}");
            }
        }
    }

    private async Task ProcessQueryAsync(byte[] queryBytes, IPEndPoint clientEndpoint, CancellationToken cancellationToken)
    {
        if (_udpListener == null || _dnsClient == null)
            return;

        try
        {
            var startTime = DateTime.UtcNow;

            // Parse query to get domain name
            string queryName = "unknown";
            ushort queryType = 1; // Default A record
            try
            {
                var query = DnsMessage.Parse(queryBytes);
                queryName = query.Questions.FirstOrDefault()?.Name ?? "unknown";
                queryType = (ushort)(query.Questions.FirstOrDefault()?.Type ?? DnsRecordType.A);
            }
            catch { }

            // Check domain filter
            if (Filter != null)
            {
                var filterResult = Filter.Check(queryName);
                if (filterResult == FilterResult.Blocked)
                {
                    // Return 0.0.0.0 response
                    var blockedResponse = CreateBlockedResponse(queryBytes, queryType);
                    await _udpListener.SendAsync(blockedResponse, clientEndpoint, cancellationToken);
                    Stats.QueriesBlocked++;
                    QueryBlocked?.Invoke(this, new DnsQueryBlockedEventArgs(queryName));
                    return;
                }
            }

            // Forward to DNS server (DoQ, DoT, or DoH)
            var responseBytes = await _dnsClient.QueryRawAsync(queryBytes, cancellationToken);

            // Truncate response if too large for UDP (max 512 bytes without EDNS)
            // Check for EDNS support in query to allow larger responses
            int maxSize = HasEdns(queryBytes) ? 4096 : 512;
            if (responseBytes.Length > maxSize)
            {
                responseBytes = TruncateResponse(responseBytes, maxSize);
            }

            // Send response back to client
            await _udpListener.SendAsync(responseBytes, clientEndpoint, cancellationToken);

            var latency = (DateTime.UtcNow - startTime).TotalMilliseconds;
            Stats.QueriesForwarded++;
            Stats.LastLatencyMs = latency;
            
            // Fire event
            QueryProcessed?.Invoke(this, new DnsQueryEventArgs(queryName, latency));
        }
        catch (Exception ex)
        {
            // Ignore errors if shutting down
            if (cancellationToken.IsCancellationRequested || State != DnsProxyState.Running)
                return;

            Stats.Errors++;
            System.Diagnostics.Debug.WriteLine($"Query processing error: {ex.Message}");

            // Fire error event for logging
            QueryFailed?.Invoke(this, new DnsQueryErrorEventArgs(ex.Message, ex));

            // Try to send SERVFAIL response (if listener still active)
            try
            {
                if (_udpListener != null)
                {
                    var servfail = CreateServFailResponse(queryBytes);
                    await _udpListener.SendAsync(servfail, clientEndpoint, cancellationToken);
                }
            }
            catch { }
        }
    }

    private static byte[] CreateServFailResponse(byte[] query)
    {
        // Minimal SERVFAIL response
        if (query.Length < 12)
            return query;

        var response = new byte[query.Length];
        query.CopyTo(response, 0);

        // Set QR bit (response) and RCODE = 2 (SERVFAIL)
        response[2] = (byte)(query[2] | 0x80); // QR = 1
        response[3] = (byte)((query[3] & 0xF0) | 0x02); // RCODE = 2

        return response;
    }

    /// <summary>
    /// Check if query has EDNS0 (larger UDP payload support).
    /// </summary>
    private static bool HasEdns(byte[] query)
    {
        // EDNS is indicated by an OPT record in the additional section
        // Simple heuristic: check ARCOUNT (bytes 10-11) > 0 and query > 512 bytes
        if (query.Length < 12) return false;
        var arCount = (query[10] << 8) | query[11];
        return arCount > 0;
    }

    /// <summary>
    /// Truncate response to max size and set TC (truncation) bit.
    /// </summary>
    private static byte[] TruncateResponse(byte[] response, int maxSize)
    {
        if (response.Length <= maxSize)
            return response;

        // Create truncated response - keep header (12 bytes) + set TC bit
        var truncated = new byte[Math.Min(response.Length, maxSize)];
        Array.Copy(response, truncated, truncated.Length);

        // Set TC (truncation) bit - byte 2, bit 1
        truncated[2] = (byte)(truncated[2] | 0x02);

        // Zero out answer/authority/additional counts to avoid partial records
        // Keep question count
        truncated[6] = 0; truncated[7] = 0; // ANCOUNT = 0
        truncated[8] = 0; truncated[9] = 0; // NSCOUNT = 0  
        truncated[10] = 0; truncated[11] = 0; // ARCOUNT = 0

        // Return just the header + question section (first 12 + question length)
        // For simplicity, return minimal truncated header
        return truncated.Take(Math.Min(truncated.Length, 64)).ToArray();
    }

    private void SetState(DnsProxyState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
    }

    /// <summary>
    /// Create a response for blocked domains (0.0.0.0 for A, :: for AAAA).
    /// </summary>
    private byte[] CreateBlockedResponse(byte[] query, ushort queryType)
    {
        if (query.Length < 12)
            return query;

        var response = new List<byte>();
        
        // Transaction ID (copy from query)
        response.Add(query[0]);
        response.Add(query[1]);
        
        // Flags: QR=1, AA=1, RA=1, RCODE=0 (No Error)
        byte flags1 = query[2];
        flags1 |= 0x84; // Set QR=1, AA=1
        response.Add(flags1);
        response.Add(0x80); // RA=1, RCODE=0
        
        // Counts
        response.Add(0x00); response.Add(0x01); // QDCOUNT = 1
        response.Add(0x00); response.Add(0x01); // ANCOUNT = 1
        response.Add(0x00); response.Add(0x00); // NSCOUNT = 0
        response.Add(0x00); response.Add(0x00); // ARCOUNT = 0
        
        // Question section (copy from query)
        int questionStart = 12;
        int questionEnd = questionStart;
        while (questionEnd < query.Length && query[questionEnd] != 0) questionEnd++;
        questionEnd += 5; // Include null byte + QTYPE (2) + QCLASS (2)
        response.AddRange(query.Skip(questionStart).Take(questionEnd - questionStart));
        
        // Answer section
        response.Add(0xC0); response.Add(0x0C); // Name pointer to question
        
        if (queryType == 28) // AAAA
        {
            response.Add(0x00); response.Add(0x1C); // TYPE = AAAA (28)
            response.Add(0x00); response.Add(0x01); // CLASS = IN
            response.Add(0x00); response.Add(0x00); response.Add(0x00); response.Add(0x3C); // TTL = 60
            response.Add(0x00); response.Add(0x10); // RDLENGTH = 16
            response.AddRange(new byte[16]); // :: (all zeros)
        }
        else // A record (default)
        {
            response.Add(0x00); response.Add(0x01); // TYPE = A
            response.Add(0x00); response.Add(0x01); // CLASS = IN
            response.Add(0x00); response.Add(0x00); response.Add(0x00); response.Add(0x3C); // TTL = 60
            response.Add(0x00); response.Add(0x04); // RDLENGTH = 4
            response.AddRange(new byte[] { 0, 0, 0, 0 }); // 0.0.0.0
        }
        
        return response.ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await StopAsync();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// DNS proxy states.
/// </summary>
public enum DnsProxyState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Error
}

/// <summary>
/// DNS proxy statistics.
/// </summary>
public class DnsProxyStats
{
    public long QueriesReceived { get; set; }
    public long QueriesForwarded { get; set; }
    public long QueriesBlocked { get; set; }
    public long Errors { get; set; }
    public double LastLatencyMs { get; set; }
}

/// <summary>
/// Event args for DNS query events.
/// </summary>
public class DnsQueryEventArgs : EventArgs
{
    public string QueryName { get; }
    public double LatencyMs { get; }

    public DnsQueryEventArgs(string queryName, double latencyMs)
    {
        QueryName = queryName;
        LatencyMs = latencyMs;
    }
}

/// <summary>
/// Event args for DNS query error events.
/// </summary>
public class DnsQueryErrorEventArgs : EventArgs
{
    public string ErrorMessage { get; }
    public Exception? Exception { get; }

    public DnsQueryErrorEventArgs(string errorMessage, Exception? exception = null)
    {
        ErrorMessage = errorMessage;
        Exception = exception;
    }
}

/// <summary>
/// Event args for blocked domain events.
/// </summary>
public class DnsQueryBlockedEventArgs : EventArgs
{
    public string DomainName { get; }

    public DnsQueryBlockedEventArgs(string domainName)
    {
        DomainName = domainName;
    }
}
