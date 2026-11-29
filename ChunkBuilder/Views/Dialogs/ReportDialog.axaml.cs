using Avalonia.Controls;
using ChunkBuilder.ViewModels.Dialogs;

namespace ChunkBuilder.Views.Dialogs;

public partial class ReportDialog : Window
{
    public ReportDialog()
    {
        InitializeComponent();
    }

    public ReportDialog(ReportDialogViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.Closed += () => Close(true);
    }
}
