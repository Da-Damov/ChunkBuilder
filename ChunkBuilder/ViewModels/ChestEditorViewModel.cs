using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

public sealed class ChestEditorViewModel : ViewModelBase
{
    private readonly IContainerService containers;
    private string worldPath = string.Empty;
    private string selectedChest = string.Empty;
    private string itemName = "stone";
    private int itemCount = 1;
    private int itemData;
    private int newX, newY = 64, newZ;
    private bool chunkExists;
    private string status = string.Empty;

    public ChestEditorViewModel(IContainerService containers)
    {
        this.containers = containers;
        LoadCommand = new AsyncRelayCommand(LoadAsync, () => worldPath.Length > 0);
        AddItemCommand = new RelayCommand(AddItem);
        RemoveItemCommand = new RelayCommand<ChestItem?>(RemoveItem);
        CreateChestCommand = new AsyncRelayCommand(CreateChestAsync, () => worldPath.Length > 0);
        CheckChunkCommand = new AsyncRelayCommand(CheckChunkAsync);
    }

    public ObservableCollection<string> ChestFiles { get; } = new();
    public ObservableCollection<ChestItem> Items { get; } = new();

    public ICommand LoadCommand { get; }
    public ICommand AddItemCommand { get; }
    public ICommand RemoveItemCommand { get; }
    public ICommand CreateChestCommand { get; }
    public ICommand CheckChunkCommand { get; }

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (SetProperty(ref worldPath, value.Trim().Trim('"')))
            {
                ((AsyncRelayCommand)LoadCommand).NotifyCanExecuteChanged();
                ((AsyncRelayCommand)CreateChestCommand).NotifyCanExecuteChanged();
            }
        }
    }

    public string SelectedChest { get => selectedChest; set => SetProperty(ref selectedChest, value); }
    public string ItemName { get => itemName; set => SetProperty(ref itemName, value); }
    public int ItemCount { get => itemCount; set => SetProperty(ref itemCount, Math.Clamp(value, 1, 99)); }
    public int ItemData { get => itemData; set => SetProperty(ref itemData, Math.Clamp(value, 0, 255)); }
    public int NewX { get => newX; set => SetProperty(ref newX, value); }
    public int NewY { get => newY; set => SetProperty(ref newY, value); }
    public int NewZ { get => newZ; set => SetProperty(ref newZ, value); }
    public bool ChunkExists { get => chunkExists; private set => SetProperty(ref chunkExists, value); }
    public string Status { get => status; private set => SetProperty(ref status, value); }

    private async Task LoadAsync()
    {
        var files = await containers.ListChestFilesAsync(worldPath, null, CancellationToken.None);
        ChestFiles.Clear();
        foreach (var file in files) ChestFiles.Add(file);
        Status = $"Найдено .chest: {ChestFiles.Count}.";
    }

    private void AddItem() =>
        Items.Add(new ChestItem { BlockName = itemName.Trim(), Count = itemCount, Data = itemData });

    private void RemoveItem(ChestItem? item)
    {
        if (item is not null) Items.Remove(item);
    }

    private async Task CheckChunkAsync()
    {
        ChunkExists = await containers.ChunkFileExistsAsync(worldPath, new ChunkPoint(newX, newY, newZ), CancellationToken.None);
        Status = ChunkExists ? "Файл чанка найден." : "Файл чанка не найден (проверка только наличия).";
    }

    private async Task CreateChestAsync()
    {
        await containers.SaveAsync(worldPath, "chest", $"{newX},{newY},{newZ}", CancellationToken.None);
        Status = "Заглушка Core: новый сундук не записан.";
    }
}
