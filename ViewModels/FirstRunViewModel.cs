using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vectr.Configuration;
using Vectr.Services;

namespace Vectr.ViewModels;

/// <summary>
/// ViewModel for the first-run wizard.
/// </summary>
public partial class FirstRunViewModel : ObservableObject
{
    private readonly ConfigManager _configManager;
    private readonly DnsConnectionTester _connectionTester;
    private readonly VectrService _vectrService;
    private readonly Action _onComplete;

    public FirstRunViewModel(
        ConfigManager configManager,
        DnsConnectionTester connectionTester,
        VectrService vectrService,
        Action onComplete)
    {
        _configManager = configManager;
        _connectionTester = connectionTester;
        _vectrService = vectrService;
        _onComplete = onComplete;

        // Check QUIC support
        IsQuicSupported = _connectionTester.IsQuicSupported;
    }

    [ObservableProperty]
    private int _currentStep = 1;

    [ObservableProperty]
    private bool _isQuicSupported;

    [ObservableProperty]
    private string _selectedServerName = "AdGuard DNS";

    [ObservableProperty]
    private string _selectedServerId = "adguard";

    [ObservableProperty]
    private bool _enableOnComplete = true;

    [ObservableProperty]
    private bool _startWithWindows = true;

    [ObservableProperty]
    private bool _isEnabling;

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>
    /// Available preset servers.
    /// </summary>
    public IReadOnlyList<PresetServer> PresetServers => Configuration.PresetServers.All;

    [RelayCommand]
    private void NextStep()
    {
        if (CurrentStep < 3)
        {
            CurrentStep++;
        }
    }

    [RelayCommand]
    private void PreviousStep()
    {
        if (CurrentStep > 1)
        {
            CurrentStep--;
        }
    }

    [RelayCommand]
    private void SelectServer(PresetServer server)
    {
        SelectedServerName = server.Name;
        SelectedServerId = server.Id;
    }

    [RelayCommand]
    private void CompleteSetup()
    {
        IsEnabling = true;
        ErrorMessage = null;

        try
        {
            // Save server selection
            _configManager.SetPresetServer(SelectedServerId);

            // Save startup preference
            _configManager.Config.Options.StartWithWindows = StartWithWindows;
            
            // Save protection preference (will be applied when main window opens)
            _configManager.Config.State.Enabled = EnableOnComplete;
            
            // Mark first run as complete
            _configManager.Config.State.FirstRunComplete = true;
            _configManager.Save();

            // Set startup with Windows if enabled
            if (StartWithWindows)
            {
                SetStartupWithWindows(true);
            }

            // Complete wizard - protection will be enabled in main window
            _onComplete?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsEnabling = false;
        }
    }

    private static void SetStartupWithWindows(bool enable)
    {
        try
        {
            var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
            
            if (key == null) return;

            if (enable)
            {
                var exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue("Vectr", $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue("Vectr", false);
            }
        }
        catch
        {
            // Ignore registry errors
        }
    }
}
