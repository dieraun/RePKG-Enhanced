using Avalonia.Controls;
using RePKG.Gui.ViewModels;

namespace RePKG.Gui.Views
{
    public partial class PreviewBrowserView : UserControl
    {
        public PreviewBrowserView()
        {
            InitializeComponent();
        }

        private void OnTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (DataContext is PreviewModeViewModel viewModel && sender is TreeView tree)
                viewModel.SelectedNode = tree.SelectedItem as PreviewTreeNode;
        }
    }
}
