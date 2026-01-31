using System.Windows;

namespace Vectr.Views;

/// <summary>
/// Dialog for editing domains in a manual filter list.
/// </summary>
public partial class EditDomainsDialog : Window
{
    public List<string> Domains { get; private set; }

    public EditDomainsDialog(List<string> currentDomains)
    {
        InitializeComponent();
        Domains = currentDomains;
        DomainsText.Text = string.Join("\n", currentDomains);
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

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Domains = DomainsText.Text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(d => !string.IsNullOrEmpty(d))
            .ToList();
            
        DialogResult = true;
        Close();
    }
}
