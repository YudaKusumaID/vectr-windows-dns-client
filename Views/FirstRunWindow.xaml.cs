using System.Windows;
using Vectr.ViewModels;

namespace Vectr.Views;

/// <summary>
/// First-run wizard window.
/// </summary>
public partial class FirstRunWindow : Window
{
    public FirstRunWindow(FirstRunViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        // Make window draggable
        MouseLeftButtonDown += (_, _) => DragMove();
    }
}
