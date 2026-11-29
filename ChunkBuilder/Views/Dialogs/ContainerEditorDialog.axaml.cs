using Avalonia.Controls;
using ChunkBuilder.ViewModels.Dialogs;

namespace ChunkBuilder.Views.Dialogs;

public partial class ContainerEditorDialog : Window
{
    public ContainerEditorDialog()
    {
        InitializeComponent();
    }

    public ContainerEditorDialog(ContainerEditorDialogViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.Saved += () => Close(true);
        viewModel.Cancelled += () => Close(false);
    }
}
