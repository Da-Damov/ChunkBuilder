using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>Модальный выбор мира из недавних или через системный пикер.</summary>
public sealed class WorldPickerDialogViewModel : ViewModelBase
{
    public WorldPickerDialogViewModel(IEnumerable<RecentWorld> recents, string? title = null,
        bool showFolderPicker = true)
    {
        Title = title ?? "Выбор папки мира";
        ShowFolderPicker = showFolderPicker;
        foreach (var world in recents) RecentWorlds.Add(world);
        SelectCommand = new AsyncRelayCommand<RecentWorld?>(SelectAsync, w => w is not null);
        PickFolderCommand = new RelayCommand(() => FolderPickRequested?.Invoke());
        CancelCommand = new RelayCommand(() => Cancelled?.Invoke());
    }

    public event Action<RecentWorld>? Selected;
    public event Action? Cancelled;
    public event Action? FolderPickRequested;

    public string Title { get; }
    public bool ShowFolderPicker { get; }
    public ObservableCollection<RecentWorld> RecentWorlds { get; } = new();
    public ICommand SelectCommand { get; }
    public ICommand PickFolderCommand { get; }
    public ICommand CancelCommand { get; }

    private Task SelectAsync(RecentWorld? world)
    {
        if (world is null) return Task.CompletedTask;
        Selected?.Invoke(world);
        return Task.CompletedTask;
    }
}
