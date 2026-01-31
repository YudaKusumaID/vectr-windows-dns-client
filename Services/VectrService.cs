using Vectr.Configuration;
using Vectr.Dns;
using Vectr.Platform;

namespace Vectr.Services;

/// <summary>
/// Core orchestration service for Vectr DNS protection.
/// Manages the lifecycle of DNS proxy, DoQ connection, and system DNS.
/// </summary>
public class VectrService : IAsyncDisposable
{
    private readonly ConfigManager _configManager;
    private readonly TrayIconManager _trayIconManager;
    private readonly SystemDnsManager _systemDnsManager;
    private readonly LoggingService _logger;
    
    private DnsProxyServer? _dnsProxy;
    private DomainFilterService? _domainFilter;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    /// <summary>
    /// Event raised when protection state changes.
    /// </summary>
    public event EventHandler<ProtectionState>? ProtectionStateChanged;

    /// <summary>
    /// Current protection state.
    /// </summary>
    public ProtectionState State { get; private set; } = ProtectionState.Disabled;

    /// <summary>
    /// Last error message if any.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// DNS proxy statistics.
    /// </summary>
    public DnsProxyStats? Stats => _dnsProxy?.Stats;

    public VectrService(
        ConfigManager configManager,
        TrayIconManager trayIconManager,
        SystemDnsManager systemDnsManager,
        LoggingService logger)
    {
        _configManager = configManager;
        _trayIconManager = trayIconManager;
        _systemDnsManager = systemDnsManager;
        _logger = logger;
    }

    /// <summary>
    /// Set the domain filter service for blocklist/whitelist functionality.
    /// </summary>
    public void SetDomainFilter(DomainFilterService filterService)
    {
        _domainFilter = filterService;
    }

    /// <summary>
    /// Enable DNS protection.
    /// </summary>
    public async Task<bool> EnableProtectionAsync()
    {
        if (State == ProtectionState.Enabled || State == ProtectionState.Enabling)
            return true;

        SetState(ProtectionState.Enabling);
        _trayIconManager.SetStatus(ConnectionStatus.Connecting);
        LastError = null;

        try
        {
            // Ensure no leftover 127.0.0.1 from previous crash to avoid resolution loop
            await _systemDnsManager.EnsureCleanDnsStateAsync();
            
            _cts = new CancellationTokenSource();

            // Get DNS server URL
            var serverUrl = _configManager.GetActiveServerUrl();
            _logger.LogConnection($"Connecting to {serverUrl}...");

            // Start DNS proxy
            _dnsProxy = new DnsProxyServer(53);
            _dnsProxy.Filter = _domainFilter; // Wire up domain filter
            _dnsProxy.StateChanged += OnProxyStateChanged;
            _dnsProxy.QueryProcessed += OnQueryProcessed;
            _dnsProxy.QueryFailed += OnQueryFailed;
            _dnsProxy.QueryBlocked += OnQueryBlocked;

            await _dnsProxy.StartAsync(serverUrl, _cts.Token);
            _logger.LogConnection("DNS proxy started on 127.0.0.1:53");

            // Set system DNS to localhost
            var dnsSet = await _systemDnsManager.EnableLocalDnsAsync();
            if (!dnsSet)
            {
                throw new InvalidOperationException("Failed to set system DNS. Run as Administrator.");
            }
            _logger.LogConnection("System DNS set to 127.0.0.1");

            // Update config
            _configManager.Config.State.Enabled = true;
            _configManager.Save();

            SetState(ProtectionState.Enabled);
            _trayIconManager.SetStatus(ConnectionStatus.Connected);
            _logger.LogConnection("Protection enabled successfully");

            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _logger.LogError("Failed to enable protection", ex);
            SetState(ProtectionState.Error);
            _trayIconManager.SetStatus(ConnectionStatus.Error);

            // Cleanup on failure
            await DisableProtectionAsync();

            return false;
        }
    }

    /// <summary>
    /// Disable DNS protection.
    /// </summary>
    public async Task<bool> DisableProtectionAsync()
    {
        if (State == ProtectionState.Disabled)
            return true;

        SetState(ProtectionState.Disabling);
        _logger.LogConnection("Disabling protection...");

        try
        {
            // Cancel operations
            _cts?.Cancel();

            // Stop DNS proxy
            if (_dnsProxy != null)
            {
                _dnsProxy.StateChanged -= OnProxyStateChanged;
                _dnsProxy.QueryProcessed -= OnQueryProcessed;
                _dnsProxy.QueryFailed -= OnQueryFailed;
                await _dnsProxy.DisposeAsync();
                _dnsProxy = null;
                _logger.LogConnection("DNS proxy stopped");
            }

            // Restore original DNS
            await _systemDnsManager.RestoreOriginalDnsAsync();
            _logger.LogConnection("System DNS restored");

            // Update config
            _configManager.Config.State.Enabled = false;
            _configManager.Save();

            _cts?.Dispose();
            _cts = null;

            SetState(ProtectionState.Disabled);
            _trayIconManager.SetStatus(ConnectionStatus.Disconnected);
            _logger.LogConnection("Protection disabled");

            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _logger.LogError("Failed to disable protection", ex);
            SetState(ProtectionState.Error);
            return false;
        }
    }

    /// <summary>
    /// Toggle protection on/off.
    /// </summary>
    public async Task<bool> ToggleProtectionAsync()
    {
        if (State == ProtectionState.Enabled)
        {
            return await DisableProtectionAsync();
        }
        else
        {
            return await EnableProtectionAsync();
        }
    }

    /// <summary>
    /// Reconnect to DoQ server (e.g., after network change).
    /// </summary>
    public async Task ReconnectAsync()
    {
        if (State != ProtectionState.Enabled)
            return;

        _logger.LogConnection("Reconnecting...");
        // Simple reconnect: disable then enable
        await DisableProtectionAsync();
        await Task.Delay(500);
        await EnableProtectionAsync();
    }

    private void OnProxyStateChanged(object? sender, DnsProxyState state)
    {
        if (state == DnsProxyState.Error && State == ProtectionState.Enabled)
        {
            _logger.LogWarning("Connection lost, attempting reconnect...");
            // Connection lost - try to reconnect
            _ = ReconnectAsync();
        }
    }

    private void OnQueryProcessed(object? sender, DnsQueryEventArgs e)
    {
        // Log DNS query
        _logger.LogQuery(e.QueryName, e.LatencyMs);
    }

    private void OnQueryFailed(object? sender, DnsQueryErrorEventArgs e)
    {
        // Log DNS query error
        _logger.LogError($"Query failed: {e.ErrorMessage}");
    }

    private void OnQueryBlocked(object? sender, DnsQueryBlockedEventArgs e)
    {
        // Log blocked domain
        _logger.LogBlocked(e.DomainName);
    }

    private void SetState(ProtectionState state)
    {
        State = state;
        ProtectionStateChanged?.Invoke(this, state);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await DisableProtectionAsync();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Protection states.
/// </summary>
public enum ProtectionState
{
    Disabled,
    Enabling,
    Enabled,
    Disabling,
    Error
}
