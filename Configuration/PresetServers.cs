namespace Vectr.Configuration;

/// <summary>
/// Preset DoQ server definitions.
/// </summary>
public static class PresetServers
{
    public static readonly IReadOnlyList<PresetServer> All = new List<PresetServer>
    {
        new("adguard", "AdGuard DNS", "quic://dns.adguard-dns.com:853",
            "Fast, reliable, no filtering", true),

        new("adguard-family", "AdGuard Family", "quic://family.adguard-dns.com:853",
            "Family-safe filtering"),

        new("nextdns", "NextDNS", "quic://dns.nextdns.io:853",
            "Customizable filtering (requires config ID)")
    };

    /// <summary>
    /// Get server URL by preset ID.
    /// </summary>
    public static string GetUrl(string presetId)
    {
        var preset = All.FirstOrDefault(p => p.Id == presetId);
        return preset?.Url ?? All[0].Url; // Default to AdGuard
    }

    /// <summary>
    /// Get preset server by ID.
    /// </summary>
    public static PresetServer? GetById(string presetId)
    {
        return All.FirstOrDefault(p => p.Id == presetId);
    }
}

/// <summary>
/// A preset DoQ server configuration.
/// </summary>
public record PresetServer(
    string Id,
    string Name,
    string Url,
    string Description,
    bool IsRecommended = false
);
