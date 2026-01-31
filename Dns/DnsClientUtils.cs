using System.IO;

namespace Vectr.Dns;

/// <summary>
/// Shared utility methods for DNS clients.
/// </summary>
public static class DnsClientUtils
{
    /// <summary>
    /// Parse a DNS server URL into host and port.
    /// </summary>
    /// <param name="url">The URL to parse (e.g., quic://dns.example.com:853)</param>
    /// <param name="protocol">The protocol prefix (e.g., "quic://", "tls://", "https://")</param>
    /// <param name="defaultPort">Default port if not specified in URL</param>
    public static (string host, int port) ParseUrl(string url, string protocol, int defaultPort)
    {
        var cleanUrl = url;
        
        // Remove protocol prefix if present
        if (cleanUrl.StartsWith(protocol, StringComparison.OrdinalIgnoreCase))
        {
            cleanUrl = cleanUrl[protocol.Length..];
        }
        
        // Handle host:port format
        var colonIndex = cleanUrl.LastIndexOf(':');
        if (colonIndex > 0 && int.TryParse(cleanUrl[(colonIndex + 1)..], out var port))
        {
            return (cleanUrl[..colonIndex], port);
        }
        
        return (cleanUrl, defaultPort);
    }
    
    /// <summary>
    /// Read exactly the specified number of bytes from a stream.
    /// </summary>
    public static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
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
}
