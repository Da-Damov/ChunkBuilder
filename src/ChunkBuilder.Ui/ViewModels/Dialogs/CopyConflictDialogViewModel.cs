using System.Collections.ObjectModel;
using System.Windows.Input;

namespace ChunkBuilder.ViewModels.Dialogs;

public sealed class CopyConflictDialogViewModel : ViewModelBase
{
    private bool replaceChunks = true;
    private bool replaceChests;

    public CopyConflictDialogViewModel(CopyConflictReport report, BsBuildConflictOptions current)
    {
        Report = report;
        replaceChunks = !string.Equals(current.ChunkConflict, "skip", StringComparison.OrdinalIgnoreCase);
        replaceChests = string.Equals(current.ChestConflict, "replace", StringComparison.OrdinalIgnoreCase);

        foreach (string path in report.Chunk) ChunkConflicts.Add(path);
        foreach (string path in report.Chest) ChestConflicts.Add(path);

        ConfirmCommand = new RelayCommand(() => Confirmed?.Invoke(BuildOptions()));
        CancelCommand = new RelayCommand(() => Cancelled?.Invoke());
    }

    public event Action<BsBuildConflictOptions>? Confirmed;
    public event Action? Cancelled;

    public CopyConflictReport Report { get; }
    public ObservableCollection<string> ChunkConflicts { get; } = new();
    public ObservableCollection<string> ChestConflicts { get; } = new();
    public bool HasChunkConflicts => ChunkConflicts.Count > 0;
    public bool HasChestConflicts => ChestConflicts.Count > 0;

    public bool ReplaceChunks
    {
        get => replaceChunks;
        set => SetProperty(ref replaceChunks, value);
    }

    public bool ReplaceChests
    {
        get => replaceChests;
        set => SetProperty(ref replaceChests, value);
    }

    public ICommand ConfirmCommand { get; }
    public ICommand CancelCommand { get; }

    private BsBuildConflictOptions BuildOptions() => new()
    {
        ChunkConflict = replaceChunks ? "replace" : "skip",
        ChestConflict = replaceChests ? "replace" : "skip"
    };
}
