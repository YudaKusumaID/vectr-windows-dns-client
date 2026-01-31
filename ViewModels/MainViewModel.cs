using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using Vectr.Configuration;
using Vectr.Services;

namespace Vectr.ViewModels;

/// <summary>
/// ViewModel for the main settings window.
/// Organized into logical regions for maintainability.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    #region Dependencies & Constructor

    private readonly ConfigManager _configManager;
    private readonly DnsConnectionTester _connectionTester;
    private readonly TrayIconManager _trayIconManager;
    private readonly VectrService _vectrService;
    private readonly LoggingService _loggingService;

    /// <summary>
    /// Log entries for UI binding.
    /// </summary>
    public ObservableCollection<LogEntry> LogEntries => _loggingService.Entries;

    public MainViewModel(
        ConfigManager configManager,
        DnsConnectionTester connectionTester,
        TrayIconManager trayIconManager,
        VectrService vectrService,
        LoggingService loggingService)
    {
        _configManager = configManager;
        _connectionTester = connectionTester;
        _trayIconManager = trayIconManager;
        _vectrService = vectrService;
        _loggingService = loggingService;

        // Subscribe to status changes
        _trayIconManager.StatusChanged += (_, status) => 
        {
            ConnectionStatus = status.ToString();
            IsConnected = status == Services.ConnectionStatus.Connected;
        };

        // Subscribe to protection state changes
        _vectrService.ProtectionStateChanged += (_, state) =>
        {
            // Keep current protection state during transitions to avoid button jump
            // Enabled or Disabling = show Disable button
            // Disabled or Enabling = show Enable button
            IsProtectionEnabled = state == ProtectionState.Enabled || state == ProtectionState.Disabling;
            IsEnablingProtection = state == ProtectionState.Enabling || state == ProtectionState.Disabling;
            
            if (state == ProtectionState.Error && _vectrService.LastError != null)
            {
                ErrorMessage = _vectrService.LastError;
            }
        };

        // Initialize values
        LoadCurrentState();
        LoadCustomServers();
    }

    #endregion

    #region Protection & Connection State

    [ObservableProperty]
    private bool _isQuicSupported;

    [ObservableProperty]
    private string _connectionStatus = "Disconnected";

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeServer))]
    private bool _isEnablingProtection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeServer))]
    private bool _isProtectionEnabled;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>
    /// Returns true if server selection is allowed (protection must be disabled).
    /// </summary>
    public bool CanChangeServer => !IsProtectionEnabled && !IsEnablingProtection;

    [RelayCommand]
    private async Task ToggleProtectionAsync()
    {
        if (IsEnablingProtection) return;

        ErrorMessage = null;

        var success = await _vectrService.ToggleProtectionAsync();
        
        if (!success && _vectrService.LastError != null)
        {
            ErrorMessage = _vectrService.LastError;
        }
    }

    #endregion

    #region Server Selection

    [ObservableProperty]
    private string _selectedServerName = "AdGuard DNS";

    [ObservableProperty]
    private string _selectedServerUrl = "quic://dns.adguard-dns.com:853";

    [ObservableProperty]
    private string _selectedServerId = "adguard";

    /// <summary>
    /// Available preset servers for selection.
    /// </summary>
    public IReadOnlyList<PresetServer> PresetServers => Configuration.PresetServers.All;

    [RelayCommand]
    private void SelectServer(PresetServer server)
    {
        // Guard: cannot change server while protection is enabled
        if (IsProtectionEnabled || IsEnablingProtection)
        {
            ErrorMessage = "Disable protection first to change server";
            return;
        }

        ErrorMessage = null;
        SelectedServerName = server.Name;
        SelectedServerUrl = server.Url;
        SelectedServerId = server.Id;
        _configManager.SetPresetServer(server.Id);
    }

    private void LoadPresetServer()
    {
        var preset = Configuration.PresetServers.GetById(_configManager.Config.Server.PresetId);
        if (preset != null)
        {
            SelectedServerName = preset.Name;
            SelectedServerUrl = preset.Url;
            SelectedServerId = preset.Id;
        }
    }

    #endregion

    #region Server Testing (Latency)

    [ObservableProperty]
    private bool _isTesting;

    [ObservableProperty]
    private string? _latencyText;

    [ObservableProperty]
    private string? _testingServerId;

    // Server latency testing state (temporary, not persisted)
    private readonly Dictionary<string, string> _serverLatencies = new();
    
    /// <summary>
    /// Server latencies for UI binding.
    /// </summary>
    public IReadOnlyDictionary<string, string> ServerLatencies => _serverLatencies;

    /// <summary>
    /// Get latency result for a server ID.
    /// </summary>
    public string GetServerLatency(string serverId) => 
        _serverLatencies.TryGetValue(serverId, out var latency) ? latency : "";

    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        if (IsTesting) return;

        IsTesting = true;
        ErrorMessage = null;
        LatencyText = null;
        _trayIconManager.SetStatus(Services.ConnectionStatus.Connecting);

        try
        {
            var result = await _connectionTester.TestConnectionAsync(SelectedServerUrl);

            if (result.Success)
            {
                LatencyText = $"{result.LatencyMs}ms";
                ConnectionStatus = "Connected";
                _trayIconManager.SetStatus(Services.ConnectionStatus.Connected);
            }
            else
            {
                ErrorMessage = result.ErrorMessage;
                ConnectionStatus = "Error";
                _trayIconManager.SetStatus(Services.ConnectionStatus.Error);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _trayIconManager.SetStatus(Services.ConnectionStatus.Error);
        }
        finally
        {
            IsTesting = false;
        }
    }

    [RelayCommand]
    private async Task TestServerAsync(object? serverParam)
    {
        string? serverId = null;
        string? serverUrl = null;

        // Handle preset server
        if (serverParam is PresetServer preset)
        {
            serverId = preset.Id;
            serverUrl = preset.Url;
        }
        // Handle custom server from list
        else if (serverParam is Configuration.CustomServer custom)
        {
            serverId = custom.Id;
            serverUrl = custom.Url;
        }
        // Handle new custom server input (no parameter = use current input values)
        else if (serverParam == null || serverParam is string s && s == NewCustomServerId)
        {
            if (string.IsNullOrWhiteSpace(NewCustomServerHost)) return;
            serverId = NewCustomServerId;
            serverUrl = $"{NewCustomServerProtocol}://{NewCustomServerHost.Trim()}:{NewCustomServerPort}";
        }

        if (serverId == null || serverUrl == null) return;
        if (TestingServerId == serverId) return; // Already testing this server

        TestingServerId = serverId;
        OnPropertyChanged(nameof(ServerLatencies));
        OnPropertyChanged(nameof(CanTestNewCustomServer));

        try
        {
            var result = await _connectionTester.TestConnectionAsync(serverUrl);
            _serverLatencies[serverId] = result.Success ? $"{result.LatencyMs}ms" : "Error";
        }
        catch
        {
            _serverLatencies[serverId] = "Error";
        }
        finally
        {
            TestingServerId = null;
            OnPropertyChanged(nameof(ServerLatencies));
            OnPropertyChanged(nameof(NewCustomServerLatency));
            OnPropertyChanged(nameof(CanTestNewCustomServer));
        }
    }

    #endregion

    #region Custom Servers

    // Special ID for new custom server input testing
    private const string NewCustomServerId = "__new__";

    /// <summary>
    /// Custom servers collection.
    /// </summary>
    public ObservableCollection<Configuration.CustomServer> CustomServers { get; } = new();

    // Popup visibility
    [ObservableProperty]
    private bool _isAddCustomServerPopupOpen;

    // Custom server input properties
    [ObservableProperty]
    private string _newCustomServerHost = "";

    [ObservableProperty]
    private int _newCustomServerPort = 853;

    [ObservableProperty]
    private string _newCustomServerProtocol = "quic";

    /// <summary>
    /// Available protocols for custom servers.
    /// </summary>
    public IReadOnlyList<string> AvailableProtocols { get; } = ["quic", "https", "tls"];

    /// <summary>
    /// Check if new custom server hostname is valid for testing.
    /// </summary>
    public bool CanTestNewCustomServer => !string.IsNullOrWhiteSpace(NewCustomServerHost) && TestingServerId != NewCustomServerId;

    /// <summary>
    /// Get latency for new custom server input.
    /// </summary>
    public string? NewCustomServerLatency => _serverLatencies.TryGetValue(NewCustomServerId, out var latency) ? latency : null;

    /// <summary>
    /// Check if currently testing new custom server.
    /// </summary>
    public bool IsTestingNewCustomServer => TestingServerId == NewCustomServerId;

    partial void OnNewCustomServerHostChanged(string value)
    {
        OnPropertyChanged(nameof(CanTestNewCustomServer));
        _serverLatencies.Remove(NewCustomServerId); // Reset latency when host changes
        OnPropertyChanged(nameof(NewCustomServerLatency));
    }

    /// <summary>
    /// Auto-update port when protocol changes.
    /// </summary>
    partial void OnNewCustomServerProtocolChanged(string value)
    {
        NewCustomServerPort = value switch
        {
            "https" => 443,
            "quic" or "tls" => 853,
            _ => 853
        };
        // Reset latency when protocol changes
        _serverLatencies.Remove(NewCustomServerId);
        OnPropertyChanged(nameof(NewCustomServerLatency));
    }

    [RelayCommand]
    private void OpenAddCustomServerPopup()
    {
        ResetCustomServerFields();
        IsAddCustomServerPopupOpen = true;
    }

    [RelayCommand]
    private void CloseAddCustomServerPopup()
    {
        IsAddCustomServerPopupOpen = false;
        ResetCustomServerFields();
    }

    private void ResetCustomServerFields()
    {
        NewCustomServerHost = "";
        NewCustomServerProtocol = "quic";
        NewCustomServerPort = 853;
        _serverLatencies.Remove(NewCustomServerId);
        OnPropertyChanged(nameof(NewCustomServerLatency));
    }

    private void LoadCustomServers()
    {
        CustomServers.Clear();
        foreach (var server in _configManager.Config.Server.CustomServers)
        {
            CustomServers.Add(server);
        }
    }

    [RelayCommand]
    private void AddCustomServer()
    {
        if (string.IsNullOrWhiteSpace(NewCustomServerHost))
        {
            ErrorMessage = "Please enter a server hostname";
            return;
        }

        ErrorMessage = null;

        var customServer = new Configuration.CustomServer
        {
            Name = NewCustomServerHost,
            Host = NewCustomServerHost.Trim(),
            Port = NewCustomServerPort,
            Protocol = NewCustomServerProtocol
        };

        CustomServers.Add(customServer);
        _configManager.Config.Server.CustomServers.Add(customServer);
        _configManager.Save();

        // Close popup and clear input
        IsAddCustomServerPopupOpen = false;
        ResetCustomServerFields();
    }

    [RelayCommand]
    private void RemoveCustomServer(Configuration.CustomServer server)
    {
        if (server == null) return;

        CustomServers.Remove(server);
        _configManager.Config.Server.CustomServers.Remove(server);
        _configManager.Save();

        // If this was the selected server, switch to default preset
        if (SelectedServerId == server.Id)
        {
            var defaultPreset = PresetServers.FirstOrDefault();
            if (defaultPreset != null)
            {
                SelectServer(defaultPreset);
            }
        }
    }

    [RelayCommand]
    private void SelectCustomServer(Configuration.CustomServer server)
    {
        // Guard: cannot change server while protection is enabled
        if (IsProtectionEnabled || IsEnablingProtection)
        {
            ErrorMessage = "Disable protection first to change server";
            return;
        }

        ErrorMessage = null;
        SelectedServerName = server.Name;
        SelectedServerUrl = server.Url;
        SelectedServerId = server.Id;
        
        _configManager.Config.Server.Type = "custom";
        _configManager.Config.Server.CustomId = server.Id;
        _configManager.Save();
    }

    #endregion

    #region Settings

    [ObservableProperty]
    private bool _showNotifications;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _minimizeOnStartup;

    partial void OnShowNotificationsChanged(bool value)
    {
        _configManager.Config.Options.ShowNotifications = value;
        _configManager.Save();
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        _configManager.Config.Options.StartWithWindows = value;
        _configManager.Save();
        
        // Update Windows startup registry
        UpdateStartupRegistry(value);
    }

    partial void OnMinimizeOnStartupChanged(bool value)
    {
        _configManager.Config.Options.MinimizeOnStartup = value;
        _configManager.Save();
    }

    private void UpdateStartupRegistry(bool enable)
    {
        try
        {
            var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
            
            if (key == null) return;
            
            if (enable)
            {
                var exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (exePath != null)
                {
                    key.SetValue("VectrDNS", $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue("VectrDNS", false);
            }
            
            key.Close();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to update startup registry: {ex.Message}");
        }
    }

    private void LoadCurrentState()
    {
        IsQuicSupported = _connectionTester.IsQuicSupported;
        
        // Sync with actual VectrService state (not just config)
        var protectionState = _vectrService.State;
        IsProtectionEnabled = protectionState == ProtectionState.Enabled;
        IsEnablingProtection = protectionState == ProtectionState.Enabling || protectionState == ProtectionState.Disabling;
        
        // Update UI to match protection state
        if (IsProtectionEnabled)
        {
            ConnectionStatus = "Connected";
            IsConnected = true;
            _trayIconManager.SetStatus(Services.ConnectionStatus.Connected);
        }
        else
        {
            ConnectionStatus = "Disconnected";
            IsConnected = false;
            _trayIconManager.SetStatus(Services.ConnectionStatus.Disconnected);
        }
        
        // Load selected server based on type (preset or custom)
        if (_configManager.Config.Server.Type == "custom" && !string.IsNullOrEmpty(_configManager.Config.Server.CustomId))
        {
            // Load custom server
            var customServer = _configManager.Config.Server.CustomServers
                .FirstOrDefault(s => s.Id == _configManager.Config.Server.CustomId);
            if (customServer != null)
            {
                SelectedServerName = customServer.Name;
                SelectedServerUrl = customServer.Url;
                SelectedServerId = customServer.Id;
            }
            else
            {
                // Custom server not found, fallback to preset
                LoadPresetServer();
            }
        }
        else
        {
            // Load preset server
            LoadPresetServer();
        }

        // Load settings
        ShowNotifications = _configManager.Config.Options.ShowNotifications;
        StartWithWindows = _configManager.Config.Options.StartWithWindows;
        MinimizeOnStartup = _configManager.Config.Options.MinimizeOnStartup;
    }

    #endregion
}
