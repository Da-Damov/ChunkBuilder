using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>Модель модального подтверждения из прототипа.</summary>
public sealed class ConfirmationDialogViewModel : ViewModelBase
{
    public ConfirmationDialogViewModel(string title, string message, string confirmLabel = "Продолжить",
        bool danger = false)
    {
        Title = title;
        Message = message;
        ConfirmLabel = confirmLabel;
        Danger = danger;
        ConfirmCommand = new RelayCommand(() => Confirmed?.Invoke());
        CancelCommand = new RelayCommand(() => Cancelled?.Invoke());
    }

    public event Action? Confirmed;
    public event Action? Cancelled;

    public string Title { get; }
    public string Message { get; }
    public string ConfirmLabel { get; }
    public bool Danger { get; }
    public ICommand ConfirmCommand { get; }
    public ICommand CancelCommand { get; }
}
