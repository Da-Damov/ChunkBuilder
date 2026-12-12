using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>Модальный выбор мира из недавних или через системный пикер.</summary>
public sealed class WorldPickerDialogViewModel : ViewModelBase
{
    private bool isImporting;

    public WorldPickerDialogViewModel(IEnumerable<RecentWorldRow> recents, string? title = null,
        bool showFolderPicker = true)
    {
        Title = title ?? "Выбор папки мира";
        ShowFolderPicker = showFolderPicker;
        foreach (RecentWorldRow world in recents) RecentWorlds.Add(world);
        SelectCommand = new RelayCommand<RecentWorldRow?>(world =>
        {
            if (world is not null) Selected?.Invoke(world);
        }, world => world is not null);
        PickFolderCommand = new RelayCommand(() => FolderPickRequested?.Invoke());
        CancelCommand = new RelayCommand(() => Cancelled?.Invoke());
    }

    public event Action<RecentWorldRow>? Selected;
    public event Action? Cancelled;
    public event Action? FolderPickRequested;

    public string Title { get; }
    public bool ShowFolderPicker { get; }
    public bool IsAndroid => OperatingSystem.IsAndroid();
    public string FolderHint => IsAndroid
        ? "На Android выбранная папка копируется во внутреннее хранилище приложения: системный диалог не отдаёт прямой путь."
        : string.Empty;

    /// <summary>Идёт SAF-копирование папки: повторный запуск пикера запрещён.</summary>
    public bool IsImporting
    {
        get => isImporting;
        set
        {
            if (SetProperty(ref isImporting, value))
                OnPropertyChanged(nameof(CanPickFolder));
        }
    }

    public bool CanPickFolder => !isImporting;
    public ObservableCollection<RecentWorldRow> RecentWorlds { get; } = new();
    public ICommand SelectCommand { get; }
    public ICommand PickFolderCommand { get; }
    public ICommand CancelCommand { get; }
}
