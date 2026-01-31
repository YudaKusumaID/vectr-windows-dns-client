using System.Windows;
using Vectr.Configuration;
using Vectr.ViewModels;

namespace Vectr.Views;

public partial class ServersPage : System.Windows.Controls.UserControl
{
    public ServersPage()
    {
        InitializeComponent();
    }

    private void AddCustomServer_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddCustomServerDialog
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() == true)
        {
            // Get ViewModel from DataContext and use its command to add server
            if (DataContext is MainViewModel viewModel)
            {
                // Set the ViewModel's properties and invoke the command
                viewModel.NewCustomServerHost = dialog.ServerHost;
                viewModel.NewCustomServerPort = dialog.ServerPort;
                viewModel.NewCustomServerProtocol = dialog.ServerProtocol;
                
                // Execute the existing AddCustomServer command
                if (viewModel.AddCustomServerCommand.CanExecute(null))
                {
                    viewModel.AddCustomServerCommand.Execute(null);
                }
            }
        }
    }
}
