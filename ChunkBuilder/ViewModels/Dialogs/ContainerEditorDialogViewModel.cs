using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.ViewModels;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>Редактор сундука или таблички из прототипа.</summary>
public sealed class ContainerEditorDialogViewModel : ViewModelBase
{
    public ContainerEditorDialogViewModel(ContainerEntry entry, IEnumerable<ChestItem> items, IEnumerable<string> lines)
    {
        Entry = entry;
        foreach (var item in items) Items.Add(item);
        foreach (var line in lines.Take(4)) SignLines.Add(line);
        while (SignLines.Count < 4) SignLines.Add(string.Empty);

        AddItemCommand = new RelayCommand(() =>
            Items.Add(new ChestItem { BlockName = "stone", Count = 1, Data = 0 }));
        RemoveItemCommand = new RelayCommand<ChestItem?>(item =>
        {
            if (item is not null) Items.Remove(item);
        });
        BlockNames = new[]
        {
            "stone", "planks", "dirt", "iron", "gold", "diamond", "coal",
            "torch", "bread", "glass", "sand", "cobble", "leaves", "snow"
        };
        SaveCommand = new RelayCommand(() => Saved?.Invoke());
        CancelCommand = new RelayCommand(() => Cancelled?.Invoke());
    }

    public event Action? Saved;
    public event Action? Cancelled;

    public ContainerEntry Entry { get; }
    public bool IsChest => Entry.Kind == "chest";
    public string Title => Entry.Title;
    public ObservableCollection<ChestItem> Items { get; } = new();
    public ObservableCollection<string> SignLines { get; } = new();
    public IReadOnlyList<string> BlockNames { get; }

    public ICommand AddItemCommand { get; }
    public ICommand RemoveItemCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }
}
