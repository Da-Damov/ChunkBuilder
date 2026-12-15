using Avalonia.Controls;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Views;

/// <summary>Свой модальный Window для диалогов, когда оверлей оболочки недоступен.</summary>
public partial class DialogWindow : Window
{
    public DialogWindow()
    {
        InitializeComponent();
    }

    public DialogWindow(ViewModelBase viewModel) : this()
    {
        DataContext = viewModel;
        Title = viewModel switch
        {
            ViewModels.Dialogs.ConfirmationDialogViewModel confirm => confirm.Title,
            ViewModels.Dialogs.ReportDialogViewModel => "Отчёт по файлам",
            ViewModels.Dialogs.WorldPickerDialogViewModel pick => pick.Title,
            _ => "ChunkBuilder"
        };
    }
}
