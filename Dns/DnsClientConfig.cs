namespace Vectr.Dns;

/// <summary>
/// Shared configuration constants for DNS clients.
/// </summary>
public static class DnsClientConfig
{
    /// <summary>
    /// Connection timeout in milliseconds.
    /// </summary>
    public const int ConnectionTimeoutMs = 10000; // 10 seconds
    
    /// <summary>
    /// Query timeout in milliseconds.
    /// </summary>
    public const int QueryTimeoutMs = 5000; // 5 seconds per query
    
    /// <summary>
    /// Default port for DNS over QUIC (DoQ).
    /// </summary>
    public const int DefaultDoqPort = 853;
    
    /// <summary>
    /// Default port for DNS over TLS (DoT).
    /// </summary>
    public const int DefaultDotPort = 853;
    
    /// <summary>
    /// Default port for DNS over HTTPS (DoH).
    /// </summary>
    public const int DefaultDohPort = 443;
}
