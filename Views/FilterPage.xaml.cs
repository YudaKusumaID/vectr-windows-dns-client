using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Vectr.Configuration;
using Vectr.Services;

namespace Vectr.Views;

/// <summary>
/// Filter page for managing domain blocklists and whitelists.
/// </summary>
public partial class FilterPage : System.Windows.Controls.UserControl
{
    private readonly ConfigManager _configManager;
    private readonly DomainFilterService _filterService;
    private readonly VectrService _vectrService;

    public FilterPage(ConfigManager configManager, DomainFilterService filterService, VectrService vectrService)
    {
        InitializeComponent();
        _configManager = configManager;
        _filterService = filterService;
        _vectrService = vectrService;
        
        // Subscribe to protection state changes for auto-update
        _vectrService.ProtectionStateChanged += OnProtectionStateChanged;
        
        RefreshLists();
        UpdateProtectionState();
    }

    private void OnProtectionStateChanged(object? sender, ProtectionState state)
    {
        // Update UI on dispatcher thread
        Dispatcher.Invoke(UpdateProtectionState);
    }

    /// <summary>
    /// Updates the UI state based on whether protection is enabled or being enabled/disabled.
    /// </summary>
    public void UpdateProtectionState()
    {
        // Disable editing when protection is active OR being toggled
        bool isProtected = _vectrService.State == ProtectionState.Enabled || 
                           _vectrService.State == ProtectionState.Enabling;
        
        // Show/hide warning
        ProtectionWarning.Visibility = isProtected ? Visibility.Visible : Visibility.Collapsed;
        
        // Enable/disable buttons
        AddBlocklistBtn.IsEnabled = !isProtected;
        AddWhitelistBtn.IsEnabled = !isProtected;
        
        // Visual feedback for disabled state
        BlocklistItems.Opacity = isProtected ? 0.6 : 1.0;
        WhitelistItems.Opacity = isProtected ? 0.6 : 1.0;
        BlocklistItems.IsHitTestVisible = !isProtected;
        WhitelistItems.IsHitTestVisible = !isProtected;
    }

    private void RefreshLists()
    {
        var filter = _filterService.GetFilterConfig();
        
        // Blocklists
        var blocklistItems = filter.Blocklists.Select(s => new FilterListViewModel(s)).ToList();
        BlocklistItems.ItemsSource = blocklistItems;
        BlocklistEmpty.Visibility = blocklistItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        
        // Whitelists
        var whitelistItems = filter.Whitelists.Select(s => new FilterListViewModel(s)).ToList();
        WhitelistItems.ItemsSource = whitelistItems;
        WhitelistEmpty.Visibility = whitelistItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddBlocklist_Click(object sender, RoutedEventArgs e)
    {
        ShowAddDialog(isBlocklist: true);
    }

    private void AddWhitelist_Click(object sender, RoutedEventArgs e)
    {
        ShowAddDialog(isBlocklist: false);
    }

    private void ShowAddDialog(bool isBlocklist)
    {
        var dialog = new AddFilterListDialog();
        dialog.Owner = Window.GetWindow(this);
        
        if (dialog.ShowDialog() == true)
        {
            var source = new FilterListSource
            {
                Name = dialog.ListName,
                Type = dialog.ListType,
                Source = dialog.ListSource,
                Domains = dialog.ManualDomains ?? new List<string>()
            };
            
            _filterService.AddFilterList(isBlocklist, source);
            _ = _filterService.LoadFiltersAsync();
            RefreshLists();
        }
    }

    private void EditBlocklist_Click(object sender, RoutedEventArgs e)
    {
        var id = (sender as System.Windows.Controls.Button)?.Tag as string;
        if (id == null) return;
        EditManualList(isBlocklist: true, id);
    }

    private void EditWhitelist_Click(object sender, RoutedEventArgs e)
    {
        var id = (sender as System.Windows.Controls.Button)?.Tag as string;
        if (id == null) return;
        EditManualList(isBlocklist: false, id);
    }

    private void EditManualList(bool isBlocklist, string id)
    {
        var filter = _filterService.GetFilterConfig();
        var list = isBlocklist 
            ? filter.Blocklists.FirstOrDefault(s => s.Id == id)
            : filter.Whitelists.FirstOrDefault(s => s.Id == id);
            
        if (list == null) return;

        var dialog = new EditDomainsDialog(list.Domains);
        dialog.Owner = Window.GetWindow(this);
        
        if (dialog.ShowDialog() == true)
        {
            list.Domains = dialog.Domains;
            list.Name = $"Manual ({list.Domains.Count} domains)";
            _configManager.Save();
            _ = _filterService.LoadFiltersAsync();
            RefreshLists();
        }
    }

    private void RemoveBlocklist_Click(object sender, RoutedEventArgs e)
    {
        var id = (sender as System.Windows.Controls.Button)?.Tag as string;
        if (id == null) return;
        
        _filterService.RemoveFilterList(isBlocklist: true, id);
        _ = _filterService.LoadFiltersAsync();
        RefreshLists();
    }

    private void RemoveWhitelist_Click(object sender, RoutedEventArgs e)
    {
        var id = (sender as System.Windows.Controls.Button)?.Tag as string;
        if (id == null) return;
        
        _filterService.RemoveFilterList(isBlocklist: false, id);
        _ = _filterService.LoadFiltersAsync();
        RefreshLists();
    }
}

/// <summary>
/// ViewModel for displaying filter list items.
/// </summary>
public class FilterListViewModel
{
    public string Id { get; }
    public string Name { get; }
    public string TypeIcon { get; }
    public string DomainCount { get; }
    public bool IsManual { get; }

    public FilterListViewModel(FilterListSource source)
    {
        Id = source.Id;
        Name = source.Name;
        IsManual = source.Type == "manual";
        
        // Use DomainCount for URL/file sources (Domains list is cleared to save memory)
        var count = IsManual ? source.Domains.Count : source.DomainCount;
        DomainCount = $"{count} domains";
        
        TypeIcon = source.Type switch
        {
            "url" => "🔗",
            "file" => "📋",
            "manual" => "✏️",
            _ => "📄"
        };
    }
}
