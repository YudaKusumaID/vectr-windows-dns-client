namespace Vectr.Configuration;

/// <summary>
/// Root configuration model for Vectr.
/// Persisted to %APPDATA%\Vectr\config.json
/// </summary>
public class VectrConfig
{
    public string Version { get; set; } = "1.0";
    public ServerConfig Server { get; set; } = new();
    public OptionsConfig Options { get; set; } = new();
    public StateConfig State { get; set; } = new();
    public FilterConfig Filter { get; set; } = new();
    public BackupConfig? Backup { get; set; }
}

/// <summary>
/// DoQ server configuration.
/// </summary>
public class ServerConfig
{
    /// <summary>
    /// Server selection type: "preset" or "custom"
    /// </summary>
    public string Type { get; set; } = "preset";

    /// <summary>
    /// Preset server ID (e.g., "adguard", "quad9")
    /// </summary>
    public string PresetId { get; set; } = "adguard";

    /// <summary>
    /// Custom server ID when Type is "custom"
    /// </summary>
    public string? CustomId { get; set; }

    /// <summary>
    /// List of custom servers added by user
    /// </summary>
    public List<CustomServer> CustomServers { get; set; } = new();
}

/// <summary>
/// Custom DNS server model.
/// </summary>
public class CustomServer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 853;
    public string Protocol { get; set; } = "quic"; // quic, https, tls

    /// <summary>
    /// Full URL for DoQ connection
    /// </summary>
    public string Url => $"{Protocol}://{Host}:{Port}";
}

/// <summary>
/// Application options.
/// </summary>
public class OptionsConfig
{
    public bool StartWithWindows { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool MinimizeOnStartup { get; set; } = false;
}

/// <summary>
/// Application state.
/// </summary>
public class StateConfig
{
    public bool Enabled { get; set; } = true;
    public bool FirstRunComplete { get; set; } = false;
}

/// <summary>
/// Backup of original DNS settings for restoration.
/// </summary>
public class BackupConfig
{
    public List<string> OriginalDns { get; set; } = new();
    public string? NetworkAdapter { get; set; }
}

/// <summary>
/// Domain filtering configuration.
/// </summary>
public class FilterConfig
{
    public bool Enabled { get; set; } = true;
    public List<FilterListSource> Blocklists { get; set; } = new();
    public List<FilterListSource> Whitelists { get; set; } = new();
}

/// <summary>
/// Source for a filter list (blocklist or whitelist).
/// </summary>
public class FilterListSource
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Type { get; set; } = "manual"; // "url", "file", "manual"
    public string Source { get; set; } = "";     // URL or file path
    public List<string> Domains { get; set; } = new(); // Cached/loaded domains (manual only)
    public int DomainCount { get; set; } = 0;    // Domain count for URL/file sources
    public DateTime? LastUpdated { get; set; }
}

