using System.Globalization;
using System.Windows.Input;

namespace ChunkBuilder.ViewModels.Dialogs;

public enum BackupScopeChoice
{
    CurrentRange,
    WholeWorld
}

/// <summary>Выбор объёма ручного бэкапа перед созданием снимка.</summary>
public sealed class BackupScopeDialogViewModel : ViewModelBase
{
    private BackupScopeChoice selectedScope = BackupScopeChoice.CurrentRange;

    public BackupScopeDialogViewModel(string worldName, string rangeText, int rangeChunks)
    {
        WorldName = worldName;
        RangeText = rangeText;
        RangeChunksText = rangeChunks.ToString(CultureInfo.InvariantCulture) + " чанков";
        ConfirmCommand = new RelayCommand(() => RequestClose?.Invoke(true));
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));
    }

    public event Action<bool>? RequestClose;

    public ICommand ConfirmCommand { get; }
    public ICommand CancelCommand { get; }

    public string WorldName { get; }
    public string RangeText { get; }
    public string RangeChunksText { get; }

    public BackupScopeChoice SelectedScope
    {
        get => selectedScope;
        set => SetProperty(ref selectedScope, value);
    }


}
