using Microsoft.Extensions.DependencyInjection;
using Vectr.Services;
using Vectr.Configuration;
using Vectr.Platform;

namespace Vectr;

/// <summary>
/// Application entry point with DI container setup.
/// </summary>
public partial class App : System.Windows.Application
{
    private readonly ServiceProvider _serviceProvider;
    private TrayIconManager? _trayIconManager;
    private VectrService? _vectrService;
    private NotificationService? _notificationService;

    public App()
    {
        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();
    }

    private void ConfigureServices(IServiceCollection services)
    {
        // Configuration
        services.AddSingleton<ConfigManager>();
        
        // Platform
        services.AddSingleton<SystemDnsManager>();
        
        // Services  
        services.AddSingleton<LoggingService>();
        services.AddSingleton<TrayIconManager>();
        services.AddSingleton<DnsConnectionTester>();
        services.AddSingleton<DomainFilterService>();
        services.AddSingleton<VectrService>();
        services.AddSingleton<NotificationService>();
        
        // ViewModels
        services.AddTransient<ViewModels.MainViewModel>();
        
        // Views
        services.AddTransient<Views.MainWindow>();
        services.AddTransient<Views.FirstRunWindow>();
    }

    protected override async void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

        // Initialize configuration
        var configManager = _serviceProvider.GetRequiredService<ConfigManager>();
        configManager.Load();

        // Initialize domain filter service
        var filterService = _serviceProvider.GetRequiredService<DomainFilterService>();
        await filterService.LoadFiltersAsync();

        // Initialize services
        _trayIconManager = _serviceProvider.GetRequiredService<TrayIconManager>();
        _trayIconManager.Initialize();

        _vectrService = _serviceProvider.GetRequiredService<VectrService>();
        _notificationService = _serviceProvider.GetRequiredService<NotificationService>();

        // Connect filter service to VectrService's DNS proxy
        _vectrService.SetDomainFilter(filterService);

        // Subscribe to protection state changes for notifications
        _vectrService.ProtectionStateChanged += (_, state) =>
        {
            if (state == ProtectionState.Enabled)
                _notificationService?.ShowProtectionEnabled();
            else if (state == ProtectionState.Disabled)
                _notificationService?.ShowProtectionDisabled();
            else if (state == ProtectionState.Error && _vectrService.LastError != null)
                _notificationService?.ShowConnectionError(_vectrService.LastError);
        };
        
        // Force garbage collection to reclaim startup allocations
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Check if first run
        if (!configManager.Config.State.FirstRunComplete)
        {
            ShowFirstRunWizard(configManager);
        }
        else
        {
            ShowMainWindow(configManager);
        }
    }

    private void ShowFirstRunWizard(ConfigManager configManager)
    {
        var connectionTester = _serviceProvider.GetRequiredService<DnsConnectionTester>();
        
        var viewModel = new ViewModels.FirstRunViewModel(
            configManager,
            connectionTester,
            _vectrService!,
            onComplete: () =>
            {
                // Close wizard and show main window
                foreach (System.Windows.Window window in Current.Windows)
                {
                    if (window is Views.FirstRunWindow)
                    {
                        window.Close();
                        break;
                    }
                }
                ShowMainWindow(configManager);
            });

        var wizard = new Views.FirstRunWindow(viewModel);
        wizard.Show();
    }

    private async void ShowMainWindow(ConfigManager configManager)
    {
        var mainWindow = _serviceProvider.GetRequiredService<Views.MainWindow>();
        
        // Minimize to tray on startup if configured
        if (configManager.Config.Options.MinimizeOnStartup)
        {
            mainWindow.WindowState = System.Windows.WindowState.Minimized;
            mainWindow.Hide();
        }
        else
        {
            mainWindow.Show();
        }
        
        // Auto-enable protection if preference was set during first run
        if (configManager.Config.State.Enabled && _vectrService?.State == ProtectionState.Disabled)
        {
            await _vectrService.EnableProtectionAsync();
        }
    }

    protected override async void OnExit(System.Windows.ExitEventArgs e)
    {
        // Disable protection and restore DNS on exit
        if (_vectrService != null)
        {
            await _vectrService.DisableProtectionAsync();
            await _vectrService.DisposeAsync();
        }

        _trayIconManager?.Dispose();
        _serviceProvider.Dispose();
        base.OnExit(e);
    }

    public static void ExitApplication()
    {
        System.Windows.Application.Current.Shutdown();
    }
}
