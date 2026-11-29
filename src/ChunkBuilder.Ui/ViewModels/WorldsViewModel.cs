using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Вкладка «Миры» → «Сундуки / Таблички». Списки и правка сундуков идут через Core
/// ChestService / SignService; редактирование Sign в Core отсутствует — только просмотр.
/// </summary>
public sealed class WorldsViewModel : ViewModelBase
{
    private readonly AppServices services;
    private readonly IDialogService dialogs;

    private string worldPath = string.Empty;
    private string worldStatus = "Мир не выбран.";
    private string selectedTab = "chest";
    private ContainerEntry? selectedChest;
    private ContainerEntry? selectedSign;
    private BlockEntry? selectedItem;
    private string itemName = string.Empty;
    private int itemData;
    private int itemCount = 1;
    private int slot;
    private int newX, newY = 64, newZ;
    private string status = string.Empty;
    private string verifyText = string.Empty;
    private bool isBusy;

    public WorldsViewModel(AppServices services, IDialogService dialogs)
    {
        this.services = services;
        this.dialogs = dialogs;

        AvailableItems = BlockCatalog.All
            .Where(b => b.Id != 0)
            .OrderBy(b => b.Label, StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true))
            .ThenBy(b => b.Id)
            .ToList();
        selectedItem = AvailableItems.FirstOrDefault(b => string.Equals(b.Name, "Stone", StringComparison.OrdinalIgnoreCase));

        RefreshCommand = new RelayCommand(Refresh);
        SelectTabCommand = new RelayCommand<string?>(value =>
        {
            if (!string.IsNullOrWhiteSpace(value)) SelectedTab = value;
        });
        SelectItemCommand = new RelayCommand<BlockEntry?>(value =>
        {
            if (value is BlockEntry block)
            {
                SelectedItem = block;
                ItemName = block.Name;
            }
        });
        EditChestCommand = new AsyncRelayCommand<ChestEditKind?>(kind =>
            EditChestAsync(kind ?? ChestEditKind.Set));
        VerifyChestsCommand = new RelayCommand(VerifyChests);
        OpenChestCommand = new RelayCommand<ContainerEntry?>(entry =>
        {
            if (entry is null) return;
            SelectedChest = entry;
            SelectedTab = "chest";
            var detail = ChestService.ShowChest(worldPath, entry.Point);
            ItemName = detail.Items.FirstOrDefault()?.Name ?? ItemName;
        }, entry => entry is not null);
    }

    public ObservableCollection<ContainerEntry> Chests { get; } = new();
    public ObservableCollection<ContainerEntry> Signs { get; } = new();

    public IReadOnlyList<BlockEntry> AvailableItems { get; }
    public IReadOnlyList<WorldMode> Modes { get; } = Enum.GetValues<WorldMode>().ToList();

    public ICommand RefreshCommand { get; }
    public ICommand SelectTabCommand { get; }
    public ICommand SelectItemCommand { get; }
    public ICommand EditChestCommand { get; }
    public ICommand VerifyChestsCommand { get; }
    public ICommand OpenChestCommand { get; }

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (!SetProperty(ref worldPath, BlockResolver.CleanPath(value)))
                return;
            Refresh();
        }
    }

    public string WorldStatus
    {
        get => worldStatus;
        private set => SetProperty(ref worldStatus, value);
    }

    public string SelectedTab
    {
        get => selectedTab;
        set
        {
            if (SetProperty(ref selectedTab, value))
            {
                OnPropertyChanged(nameof(ShowChests));
                OnPropertyChanged(nameof(ShowSigns));
            }
        }
    }

    public bool ShowChests => selectedTab == "chest";
    public bool ShowSigns => selectedTab == "sign";

    public ContainerEntry? SelectedChest
    {
        get => selectedChest;
        set => SetProperty(ref selectedChest, value);
    }

    public ContainerEntry? SelectedSign
    {
        get => selectedSign;
        set => SetProperty(ref selectedSign, value);
    }

    public BlockEntry? SelectedItem
    {
        get => selectedItem;
        set => SetProperty(ref selectedItem, value);
    }

    public string ItemName
    {
        get => itemName;
        set => SetProperty(ref itemName, value);
    }

    public int ItemData
    {
        get => itemData;
        set => SetProperty(ref itemData, Math.Clamp(value, 0, 255));
    }

    public int ItemCount
    {
        get => itemCount;
        set => SetProperty(ref itemCount, Math.Max(0, value));
    }

    public int Slot
    {
        get => slot;
        set => SetProperty(ref slot, Math.Max(0, value));
    }

    public int NewX { get => newX; set => SetProperty(ref newX, value); }
    public int NewY { get => newY; set => SetProperty(ref newY, value); }
    public int NewZ { get => newZ; set => SetProperty(ref newZ, value); }

    public string NewChestText => $"HUD ({NewX}, {NewY}, {NewZ}) → мир ({NewX}, {NewZ}, {NewY})";

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public string VerifyText
    {
        get => verifyText;
        private set => SetProperty(ref verifyText, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set => SetProperty(ref isBusy, value);
    }

    public bool HasChests => Chests.Count > 0;
    public bool HasSigns => Signs.Count > 0;

    public void Refresh()
    {
        Chests.Clear();
        Signs.Clear();
        VerifyText = string.Empty;

        if (worldPath.Length == 0)
        {
            WorldStatus = "Мир не выбран.";
            Status = "Выберите папку мира на вкладке «Главная».";
            OnPropertyChanged(nameof(HasChests));
            OnPropertyChanged(nameof(HasSigns));
            return;
        }

        if (!Directory.Exists(worldPath))
        {
            WorldStatus = "Папка мира не найдена: " + worldPath;
            Status = WorldStatus;
            return;
        }

        WorldStatus = "Мир: " + worldPath;
        foreach (ChestInfo chest in ChestService.ListChests(worldPath))
        {
            HudPoint point = new(chest.GlobalX, chest.GlobalZ, chest.GlobalY);
            Chests.Add(new ContainerEntry
            {
                Kind = "chest",
                Point = point,
                FilePath = chest.FilePath,
                Valid = chest.Valid,
                Summary = chest.ItemCount.ToString(CultureInfo.InvariantCulture) + " предмет.",
                Items = Array.Empty<ChestItem>()
            });
        }

        foreach (SignInfo sign in SignService.ListSigns(worldPath))
        {
            // SignService возвращает мировые координаты; интерфейс показывает порядок HUD.
            HudPoint point = new(sign.WorldX, sign.WorldZ, sign.WorldY);
            string[] lines = sign.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Signs.Add(new ContainerEntry
            {
                Kind = "sign",
                Point = point,
                FilePath = "Sign",
                Summary = lines.FirstOrDefault() ?? string.Empty,
                Lines = lines.Take(4).ToArray()
            });
        }

        SelectedChest = Chests.FirstOrDefault();
        SelectedSign = Signs.FirstOrDefault();
        Status = $"Сундуков: {Chests.Count}, табличек: {Signs.Count}.";
        OnPropertyChanged(nameof(HasChests));
        OnPropertyChanged(nameof(HasSigns));
    }

    private void VerifyChests()
    {
        if (worldPath.Length == 0)
        {
            VerifyText = "Мир не выбран.";
            return;
        }

        ChestVerifyResult result = ChestService.Verify(worldPath);
        VerifyText = result.Ok
            ? $"Проверено файлов: {result.Files}. Ошибок нет."
            : $"Ошибок: {result.Failed.Count} из {result.Files}. " +
              string.Join("; ", result.Failed.Take(3).Select(f => f.Reason + " (" + f.File + ")"));
    }

    private async Task EditChestAsync(ChestEditKind kind)
    {
        if (worldPath.Length == 0 || isBusy)
        {
            Status = "Мир не выбран.";
            return;
        }

        HudPoint point = kind == ChestEditKind.Create
            ? new HudPoint(NewX, NewY, NewZ)
            : SelectedChest?.Point ?? default;
        if (kind != ChestEditKind.Create && SelectedChest is null)
        {
            Status = "Выберите сундук в списке.";
            return;
        }

        ChestItem? item = string.IsNullOrWhiteSpace(ItemName)
            ? null
            : new ChestItem(ItemName.Trim(), (byte)Math.Clamp(ItemData, 0, 255), (uint)Math.Max(0, ItemCount));

        ChestEditPlan plan = ChestService.BuildEdit(worldPath, point, kind, Slot, item);
        if (!plan.Ok)
        {
            Status = "План правки отклонён: " + (plan.Error ?? "неизвестная ошибка");
            return;
        }

        bool confirmed = await dialogs.ConfirmAsync(
            "Правка сундука",
            $"{kind}: {plan.FilePath}\n{string.Join("\n", plan.Warnings)}\n\nПродолжить?",
            CancellationToken.None,
            kind.ToString(),
            danger: kind is ChestEditKind.Remove);
        if (!confirmed)
        {
            Status = "Правка отменена.";
            return;
        }

        IsBusy = true;
        try
        {
            var options = new OperationOptions { CancellationToken = CancellationToken.None };
            ChestEditResult result = await Task.Run(() => ChestService.RunEdit(plan, services.DataPaths, options));
            Status = result.Ok
                ? $"Сундук записан: {result.FilePath}, статус {result.Status}."
                : "Ошибка записи сундука: " + (result.Error ?? result.Status);
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка правки сундука: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
