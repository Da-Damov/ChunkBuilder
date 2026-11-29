using Avalonia.Controls;
using ChunkBuilder.ViewModels.Dialogs;

namespace ChunkBuilder.Views.Dialogs;

public partial class ConfirmationDialog : Window
{
    public ConfirmationDialog()
    {
        InitializeComponent();
    }

    public ConfirmationDialog(ConfirmationDialogViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }
}
