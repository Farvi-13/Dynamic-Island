using System.Windows.Controls;
using System.Windows.Input;
using DynamicIsland.ViewModels;

namespace DynamicIsland.Views.Pages;

/// <summary>Thin code-behind: forwards the mouse wheel to the view model (WPF gestures cannot tell wheel direction).</summary>
public partial class ExpandedPagesView : UserControl
{
    public ExpandedPagesView() => InitializeComponent();

    private void Root_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DataContext is IslandViewModel viewModel)
        {
            viewModel.ScrollPages(e.Delta);
            e.Handled = true;
        }
    }
}
