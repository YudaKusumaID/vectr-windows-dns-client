using System.Windows;
using Vectr.Configuration;
using Vectr.Services;
using Vectr.ViewModels;

namespace Vectr.Views;

/// <summary>
/// Main window with navigation.
/// </summary>
public partial class MainWindow : Window
{
    private readonly ConfigManager _configManager;
    private readonly DomainFilterService _filterService;
    private readonly VectrService _vectrService;
    private FilterPage? _filterPage;

    public MainWindow(MainViewModel viewModel, ConfigManager configManager, DomainFilterService filterService, VectrService vectrService)
    {
        InitializeComponent();
        DataContext = viewModel;
        _configManager = configManager;
        _filterService = filterService;
        _vectrService = vectrService;
    }

    private void NavHome_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(homeVisible: true);
    }

    private void NavServers_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(serversVisible: true);
    }

    private void NavFilters_Checked(object sender, RoutedEventArgs e)
    {
        // Lazy initialize FilterPage
        if (_filterPage == null)
        {
            _filterPage = new FilterPage(_configManager, _filterService, _vectrService);
            FilterPageContainer.Content = _filterPage;
        }
        _filterPage.UpdateProtectionState();
        ShowPage(filtersVisible: true);
    }

    private void NavLogs_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(logsVisible: true);
    }

    private void NavSettings_Checked(object sender, RoutedEventArgs e)
    {
        ShowPage(settingsVisible: true);
    }

    private void ShowPage(bool homeVisible = false, bool serversVisible = false, bool filtersVisible = false, bool logsVisible = false, bool settingsVisible = false)
    {
        if (HomePageControl != null)
            HomePageControl.Visibility = homeVisible ? Visibility.Visible : Visibility.Collapsed;
        
        if (ServersPageControl != null)
            ServersPageControl.Visibility = serversVisible ? Visibility.Visible : Visibility.Collapsed;
        
        if (FilterPageContainer != null)
            FilterPageContainer.Visibility = filtersVisible ? Visibility.Visible : Visibility.Collapsed;
        
        if (LogsPageControl != null)
            LogsPageControl.Visibility = logsVisible ? Visibility.Visible : Visibility.Collapsed;
        
        if (SettingsPageControl != null)
            SettingsPageControl.Visibility = settingsVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Minimize to tray instead of closing
        e.Cancel = true;
        Hide();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
            MaximizeButton.Content = "□";
        }
        else
        {
            WindowState = WindowState.Maximized;
            MaximizeButton.Content = "❐";
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        // Minimize to tray instead of closing
        Hide();
    }
}
