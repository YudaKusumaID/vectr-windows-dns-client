using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace Vectr.Services;

/// <summary>
/// Tests DNS connectivity to DoQ, DoT, and DoH servers.
/// </summary>
public class DnsConnectionTester
{
    private static readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    /// <summary>
    /// Check if QUIC is supported on this system.
    /// </summary>
    public bool IsQuicSupported => QuicConnection.IsSupported;

    /// <summary>
    /// Test connection to a DNS server and measure latency.
    /// Supports DoQ (quic://), DoT (tls://), and DoH (https://).
    /// </summary>
    public async Task<ConnectionTestResult> TestConnectionAsync(string serverUrl)
    {
        try
        {
            // Determine protocol from URL scheme
            if (serverUrl.StartsWith("quic://", StringComparison.OrdinalIgnoreCase))
            {
                return await TestDoQAsync(serverUrl);
            }
            else if (serverUrl.StartsWith("tls://", StringComparison.OrdinalIgnoreCase))
            {
                return await TestDoTAsync(serverUrl);
            }
            else if (serverUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return await TestDoHAsync(serverUrl);
            }
            else
            {
                // Default to QUIC if no scheme
                return await TestDoQAsync($"quic://{serverUrl}");
            }
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult(
                Success: false,
                LatencyMs: null,
                ErrorMessage: $"Connection failed: {ex.Message}"
            );
        }
    }

    /// <summary>
    /// Test DNS over QUIC (DoQ) connection.
    /// </summary>
    private async Task<ConnectionTestResult> TestDoQAsync(string serverUrl)
    {
        if (!IsQuicSupported)
        {
            return new ConnectionTestResult(
                Success: false,
                LatencyMs: null,
                ErrorMessage: "QUIC is not supported on this system. Windows 11 or msquic with OpenSSL required."
            );
        }

        var (host, port) = ParseUrl(serverUrl, "quic://", 853);
        var stopwatch = Stopwatch.StartNew();

        var options = new QuicClientConnectionOptions
        {
            RemoteEndPoint = new DnsEndPoint(host, port),
            DefaultCloseErrorCode = 0,
            DefaultStreamErrorCode = 0,
            MaxInboundUnidirectionalStreams = 0,
            MaxInboundBidirectionalStreams = 1,
            ClientAuthenticationOptions = new SslClientAuthenticationOptions
            {
                ApplicationProtocols = new List<SslApplicationProtocol>
                {
                    new SslApplicationProtocol("doq") // DNS over QUIC ALPN
                },
                TargetHost = host
            }
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var connection = await QuicConnection.ConnectAsync(options, cts.Token);

        stopwatch.Stop();
        await connection.CloseAsync(0);

        return new ConnectionTestResult(
            Success: true,
            LatencyMs: (int)stopwatch.ElapsedMilliseconds,
            ErrorMessage: null
        );
    }

    /// <summary>
    /// Test DNS over TLS (DoT) connection.
    /// </summary>
    private async Task<ConnectionTestResult> TestDoTAsync(string serverUrl)
    {
        var (host, port) = ParseUrl(serverUrl, "tls://", 853);
        var stopwatch = Stopwatch.StartNew();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var tcpClient = new TcpClient();

        await tcpClient.ConnectAsync(host, port, cts.Token);

        await using var sslStream = new SslStream(
            tcpClient.GetStream(),
            false,
            (sender, certificate, chain, errors) => true // Accept all certs for testing
        );

        var sslOptions = new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 |
                                  System.Security.Authentication.SslProtocols.Tls13
        };

        await sslStream.AuthenticateAsClientAsync(sslOptions, cts.Token);

        stopwatch.Stop();

        return new ConnectionTestResult(
            Success: true,
            LatencyMs: (int)stopwatch.ElapsedMilliseconds,
            ErrorMessage: null
        );
    }

    /// <summary>
    /// Test DNS over HTTPS (DoH) connection.
    /// </summary>
    private async Task<ConnectionTestResult> TestDoHAsync(string serverUrl)
    {
        var stopwatch = Stopwatch.StartNew();

        // Ensure path ends with /dns-query if not present
        var url = serverUrl;
        if (!url.Contains("/dns-query"))
        {
            url = url.TrimEnd('/') + "/dns-query";
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var dnsQueryBase64 = "AAABAAABAAAAAAAAB2dvb2dsZQNjb20AAAEAAQ";
        var requestUrl = $"{url}?dns={dnsQueryBase64}";

        using var request = new HttpRequestMessage(HttpMethod.Get, requestUrl);
        request.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/dns-message"));

        var response = await _httpClient.SendAsync(request, cts.Token);

        stopwatch.Stop();

        if (response.IsSuccessStatusCode)
        {
            return new ConnectionTestResult(
                Success: true,
                LatencyMs: (int)stopwatch.ElapsedMilliseconds,
                ErrorMessage: null
            );
        }
        else
        {
            return new ConnectionTestResult(
                Success: false,
                LatencyMs: null,
                ErrorMessage: $"DoH server returned {(int)response.StatusCode} {response.ReasonPhrase}"
            );
        }
    }

    private static (string host, int port) ParseUrl(string url, string scheme, int defaultPort)
    {
        var parseableUri = url.Replace(scheme, "https://", StringComparison.OrdinalIgnoreCase);
        var parsed = new Uri(parseableUri);

        var host = parsed.Host;
        var port = parsed.Port == 443 ? defaultPort : parsed.Port;
        var path = parsed.PathAndQuery;

        return (host, port);
    }
}

/// <summary>
/// Result of a connection test.
/// </summary>
public record ConnectionTestResult(
    bool Success,
    int? LatencyMs,
    string? ErrorMessage
);
