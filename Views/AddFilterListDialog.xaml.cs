using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Vectr.Views;

/// <summary>
/// Dialog for adding a new filter list (blocklist or whitelist).
/// </summary>
public partial class AddFilterListDialog : Window
{
    public string ListName { get; private set; } = "";
    public string ListType { get; private set; } = "manual";
    public string ListSource { get; private set; } = "";
    public List<string>? ManualDomains { get; private set; }

    public AddFilterListDialog()
    {
        InitializeComponent();
    }

    private void SourceType_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ManualPanel == null) return;
        
        ManualPanel.Visibility = Visibility.Collapsed;
        UrlPanel.Visibility = Visibility.Collapsed;
        FilePanel.Visibility = Visibility.Collapsed;

        switch (SourceTypeCombo.SelectedIndex)
        {
            case 0: ManualPanel.Visibility = Visibility.Visible; break;
            case 1: UrlPanel.Visibility = Visibility.Visible; break;
            case 2: FilePanel.Visibility = Visibility.Visible; break;
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void BrowseFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            Title = "Select Domain List File"
        };

        if (dialog.ShowDialog() == true)
        {
            FilePathText.Text = dialog.FileName;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        switch (SourceTypeCombo.SelectedIndex)
        {
            case 0: // Manual
                ListType = "manual";
                var text = ManualDomainsText.Text;
                ManualDomains = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(d => d.Trim().ToLowerInvariant())
                    .Where(d => !string.IsNullOrEmpty(d))
                    .ToList();
                ListName = $"Manual ({ManualDomains.Count} domains)";
                break;
                
            case 1: // URL
                ListType = "url";
                ListSource = UrlText.Text.Trim();
                ListName = string.IsNullOrEmpty(UrlNameText.Text) ? ListSource : UrlNameText.Text.Trim();
                if (string.IsNullOrEmpty(ListSource))
                {
                    System.Windows.MessageBox.Show("Please enter a URL.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                break;
                
            case 2: // File
                ListType = "file";
                ListSource = FilePathText.Text.Trim();
                ListName = System.IO.Path.GetFileName(ListSource);
                if (string.IsNullOrEmpty(ListSource))
                {
                    System.Windows.MessageBox.Show("Please select a file.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                break;
        }

        DialogResult = true;
        Close();
    }
}
