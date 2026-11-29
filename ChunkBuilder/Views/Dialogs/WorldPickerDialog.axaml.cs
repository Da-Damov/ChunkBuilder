using Avalonia.Controls;
using ChunkBuilder.ViewModels.Dialogs;

namespace ChunkBuilder.Views.Dialogs;

public partial class WorldPickerDialog : Window
{
    public WorldPickerDialog()
    {
        InitializeComponent();
    }

    public WorldPickerDialog(WorldPickerDialogViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.Selected += world => Close(world.Path);
        viewModel.Cancelled += () => Close(null);
        viewModel.FolderPickRequested += async () =>
        {
            string? path = await FolderPickerHelper.PickFolderAsync(this, "Выбрать папку мира");
            Close(path);
        };
    }
}
