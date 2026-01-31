using System.Windows.Controls;

namespace Vectr.Views;

/// <summary>
/// Code-behind for LogsPage.xaml
/// </summary>
public partial class LogsPage : System.Windows.Controls.UserControl
{
    public LogsPage()
    {
        InitializeComponent();
        
        // Auto-scroll to latest log entry when items change
        if (LogListBox != null)
        {
            ((System.Collections.Specialized.INotifyCollectionChanged)LogListBox.Items)
                .CollectionChanged += (_, _) =>
            {
                if (LogListBox.Items.Count > 0)
                {
                    LogListBox.ScrollIntoView(LogListBox.Items[^1]);
                }
            };
        }
    }
}
