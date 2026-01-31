using System.Windows;
using System.Windows.Controls;

namespace Vectr.Views;

/// <summary>
/// Dialog for adding a new custom DNS server.
/// </summary>
public partial class AddCustomServerDialog : Window
{
    public string ServerHost { get; private set; } = "";
    public int ServerPort { get; private set; } = 853;
    public string ServerProtocol { get; private set; } = "quic";

    public AddCustomServerDialog()
    {
        InitializeComponent();
    }

    private void Protocol_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PortText == null) return;
        
        // Auto-update port based on protocol
        PortText.Text = ProtocolCombo.SelectedIndex switch
        {
            0 => "853",  // quic
            1 => "443",  // https
            2 => "853",  // tls
            _ => "853"
        };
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

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var host = HostText.Text.Trim();
        if (string.IsNullOrEmpty(host))
        {
            System.Windows.MessageBox.Show("Please enter a hostname.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(PortText.Text, out var port) || port < 1 || port > 65535)
        {
            System.Windows.MessageBox.Show("Please enter a valid port (1-65535).", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ServerHost = host;
        ServerPort = port;
        ServerProtocol = ProtocolCombo.SelectedIndex switch
        {
            0 => "quic",
            1 => "https",
            2 => "tls",
            _ => "quic"
        };

        DialogResult = true;
        Close();
    }
}
