using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vectr.Configuration;

/// <summary>
/// Manages loading and saving of application configuration.
/// </summary>
public class ConfigManager
{
    private static readonly string ConfigDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Vectr"
    );
    
    private static readonly string ConfigFilePath = Path.Combine(ConfigDirectory, "config.json");
    
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Current configuration instance.
    /// </summary>
    public VectrConfig Config { get; private set; } = new();

    /// <summary>
    /// Load configuration from disk. Creates default if not exists.
    /// </summary>
    public void Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                var json = File.ReadAllText(ConfigFilePath);
                Config = JsonSerializer.Deserialize<VectrConfig>(json, JsonOptions) ?? new VectrConfig();
            }
            else
            {
                // First run - create default config
                Config = CreateDefaultConfig();
                Save();
            }
        }
        catch (Exception)
        {
            // If config is corrupted, reset to defaults
            Config = CreateDefaultConfig();
            Save();
        }
    }

    /// <summary>
    /// Save current configuration to disk.
    /// </summary>
    public void Save()
    {
        try
        {
            // Ensure directory exists
            Directory.CreateDirectory(ConfigDirectory);
            
            var json = JsonSerializer.Serialize(Config, JsonOptions);
            File.WriteAllText(ConfigFilePath, json);
        }
        catch (Exception)
        {
            // Log error (silently fail for now)
        }
    }

    /// <summary>
    /// Get the currently selected DoQ server URL.
    /// </summary>
    public string GetActiveServerUrl()
    {
        if (Config.Server.Type == "custom" && !string.IsNullOrEmpty(Config.Server.CustomId))
        {
            var customServer = Config.Server.CustomServers.FirstOrDefault(s => s.Id == Config.Server.CustomId);
            if (customServer != null)
            {
                return customServer.Url;
            }
        }
        
        return PresetServers.GetUrl(Config.Server.PresetId);
    }

    /// <summary>
    /// Set a preset server as active.
    /// </summary>
    public void SetPresetServer(string presetId)
    {
        Config.Server.Type = "preset";
        Config.Server.PresetId = presetId;
        Config.Server.CustomId = null;
        Save();
    }

    /// <summary>
    /// Set a custom server as active by ID.
    /// </summary>
    public void SetCustomServer(string customId)
    {
        Config.Server.Type = "custom";
        Config.Server.CustomId = customId;
        Save();
    }

    private static VectrConfig CreateDefaultConfig()
    {
        return new VectrConfig
        {
            Version = "1.0",
            Server = new ServerConfig
            {
                Type = "preset",
                PresetId = "adguard"
            },
            Options = new OptionsConfig
            {
                StartWithWindows = true,
                ShowNotifications = true,
                MinimizeOnStartup = false
            },
            State = new StateConfig
            {
                Enabled = true,
                FirstRunComplete = false
            }
        };
    }
}
