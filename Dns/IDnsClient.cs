namespace Vectr.Dns;

/// <summary>
/// Common interface for DNS clients (DoQ, DoT, DoH).
/// </summary>
public interface IDnsClient : IAsyncDisposable
{
    /// <summary>
    /// Connect to the DNS server.
    /// </summary>
    Task ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Send a DNS query using raw bytes and return raw response bytes.
    /// </summary>
    Task<byte[]> QueryRawAsync(byte[] queryBytes, CancellationToken cancellationToken = default);

    /// <summary>
    /// Connection state.
    /// </summary>
    DnsClientState State { get; }
}

/// <summary>
/// DNS client connection states.
/// </summary>
public enum DnsClientState
{
    Disconnected,
    Connecting,
    Connected,
    Error
}
