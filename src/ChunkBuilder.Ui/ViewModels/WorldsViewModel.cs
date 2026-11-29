using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Вкладка «Миры» → «Сундуки / Таблички». Списки идут через Core ChestService / SignService;
/// правка сундуков — через Core ChestService, правка табличек — через Core SignFile.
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
    private string signLine1 = string.Empty;
    private string signLine2 = string.Empty;
    private string signLine3 = string.Empty;
    private string signLine4 = string.Empty;
    private int signNewX, signNewY = 64, signNewZ;
    private string status = string.Empty;
    private bool isBusy;
    private readonly Dictionary<HudPoint, ChestDraft> chestDrafts = new();
    private readonly Dictionary<HudPoint, SignDraft> signDrafts = new();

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
        OpenChestCommand = new RelayCommand<ContainerEntry?>(entry =>
        {
            if (entry is null) return;
            SelectedChest = entry;
            SelectedTab = "chest";
            var detail = ChestService.ShowChest(worldPath, entry.Point);
            ItemName = detail.Items.FirstOrDefault()?.Name ?? ItemName;
        }, entry => entry is not null);
        SelectSignCommand = new RelayCommand<ContainerEntry?>(entry =>
        {
            if (entry is null) return;
            SelectedSign = entry;
            SelectedTab = "sign";
            SignLine1 = entry.Lines.ElementAtOrDefault(0) ?? string.Empty;
            SignLine2 = entry.Lines.ElementAtOrDefault(1) ?? string.Empty;
            SignLine3 = entry.Lines.ElementAtOrDefault(2) ?? string.Empty;
            SignLine4 = entry.Lines.ElementAtOrDefault(3) ?? string.Empty;
        }, entry => entry is not null);
        EditSignCommand = new AsyncRelayCommand<SignEditKind?>(kind =>
            EditSignAsync(kind ?? SignEditKind.Set));
        BackCommand = new RelayCommand(Back);
    }

    /// <summary>Возврат на «Миры» тем же Navigate, которым подменю было открыто.</summary>
    public event Action? BackRequested;

    public ObservableCollection<ContainerEntry> Chests { get; } = new();
    public ObservableCollection<ContainerEntry> Signs { get; } = new();

    public IReadOnlyList<BlockEntry> AvailableItems { get; }
    public IReadOnlyList<WorldMode> Modes { get; } = Enum.GetValues<WorldMode>().ToList();

    public ICommand RefreshCommand { get; }
    public ICommand SelectTabCommand { get; }
    public ICommand SelectItemCommand { get; }
    public ICommand EditChestCommand { get; }
    public ICommand OpenChestCommand { get; }
    public ICommand SelectSignCommand { get; }
    public ICommand EditSignCommand { get; }
    public ICommand BackCommand { get; }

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
        set
        {
            if (SetProperty(ref selectedSign, value))
                OnPropertyChanged(nameof(CanEditSelectedSign));
        }
    }

    public bool CanEditSelectedSign => selectedSign is not null;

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

    public string SignLine1 { get => signLine1; set => SetProperty(ref signLine1, value); }
    public string SignLine2 { get => signLine2; set => SetProperty(ref signLine2, value); }
    public string SignLine3 { get => signLine3; set => SetProperty(ref signLine3, value); }
    public string SignLine4 { get => signLine4; set => SetProperty(ref signLine4, value); }

    public int SignNewX { get => signNewX; set => SetProperty(ref signNewX, value); }
    public int SignNewY { get => signNewY; set => SetProperty(ref signNewY, value); }
    public int SignNewZ { get => signNewZ; set => SetProperty(ref signNewZ, value); }

    public string SignNewText => $"HUD ({SignNewX}, {SignNewY}, {SignNewZ}) → мир ({SignNewX}, {SignNewZ}, {SignNewY})";

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set => SetProperty(ref isBusy, value);
    }

    public bool HasChests => Chests.Count > 0;
    public bool HasSigns => Signs.Count > 0;

    public IReadOnlyDictionary<HudPoint, ChestDraft> ChestDrafts => chestDrafts;
    public IReadOnlyDictionary<HudPoint, SignDraft> SignDrafts => signDrafts;
    public int DraftCount => chestDrafts.Count + signDrafts.Count;

    public void Refresh()
    {
        Chests.Clear();
        Signs.Clear();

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

    /// <summary>Валидация → коммит в память → возврат на родительский экран. Диска не трогаем.</summary>
    private void Back()
    {
        if (!ValidateDraft())
            return;
        CommitDraft();
        BackRequested?.Invoke();
    }

    private bool ValidateDraft()
    {
        const int max = 65536;
        var checks = new (string Name, int Value)[]
        {
            ("Слот", slot), ("Data предмета", itemData), ("Кол-во предмета", itemCount),
            ("HUD X сундука", newX), ("HUD Y сундука", newY), ("HUD Z сундука", newZ),
            ("HUD X таблички", signNewX), ("HUD Y таблички", signNewY), ("HUD Z таблички", signNewZ)
        };
        foreach ((string name, int value) in checks)
        {
            if (value < 0 || value > max)
            {
                Status = "Правки не запомнены: " + name + " = " + value.ToString(CultureInfo.InvariantCulture)
                         + " вне диапазона 0–" + max.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }
        }
        return true;
    }

    private void CommitDraft()
    {
        bool chestTouched = !string.IsNullOrWhiteSpace(ItemName) || itemData != 0 || itemCount != 1
                            || slot != 0 || newX != 0 || newY != 64 || newZ != 0;
        if (SelectedChest is not null && chestTouched)
        {
            chestDrafts[SelectedChest.Point] = new ChestDraft(
                SelectedChest.Point, slot, ItemName.Trim(), (byte)Math.Clamp(itemData, 0, 255), (uint)itemCount);
        }

        bool signTouched = new[] { signLine1, signLine2, signLine3, signLine4 }
                               .Any(line => !string.IsNullOrWhiteSpace(line))
                           || signNewX != 0 || signNewY != 64 || signNewZ != 0;
        if (SelectedSign is not null && signTouched)
        {
            string text = string.Join("\n", new[] { signLine1, signLine2, signLine3, signLine4 }
                .Select(line => line.TrimEnd())
                .Where(line => line.Length > 0));
            signDrafts[SelectedSign.Point] = new SignDraft(SelectedSign.Point, text);
        }

        OnPropertyChanged(nameof(DraftCount));
        Status = "Правки запомнены: сундуков " + chestDrafts.Count.ToString(CultureInfo.InvariantCulture)
                 + ", табличек " + signDrafts.Count.ToString(CultureInfo.InvariantCulture) + ".";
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

    /// <summary>
    /// Правка Sign целиком через Core SignFile: формат и координаты не дублируются,
    /// запись — отдельная опасная операция с подтверждением.
    /// </summary>
    private async Task EditSignAsync(SignEditKind kind)
    {
        if (worldPath.Length == 0 || isBusy)
        {
            Status = "Мир не выбран.";
            return;
        }

        HudPoint point = kind == SignEditKind.Create
            ? new HudPoint(signNewX, signNewY, signNewZ)
            : SelectedSign?.Point ?? default;
        if (kind != SignEditKind.Create && SelectedSign is null)
        {
            Status = "Выберите табличку в списке.";
            return;
        }

        string text = string.Join("\n", new[] { signLine1, signLine2, signLine3, signLine4 }
            .Select(line => line.TrimEnd())
            .Where(line => line.Length > 0));
        if (kind != SignEditKind.Remove && text.Length == 0)
        {
            Status = "Введите текст таблички.";
            return;
        }

        string signPath = SignFile.SignPath(worldPath);
        SignReadResult read = File.Exists(signPath)
            ? SignFile.ReadFile(signPath)
            : new SignReadResult(new List<SignEntry>(), true, null, null);
        if (!read.CanRewrite)
        {
            Status = "Sign round-trip gate не пройден, файл не изменён: "
                     + (read.FirstDiff is null
                         ? read.Error ?? "ошибка"
                         : "offset=" + read.FirstDiff.Offset.ToString(CultureInfo.InvariantCulture)
                           + " expected=" + read.FirstDiff.Expected.ToString(CultureInfo.InvariantCulture)
                           + " actual=" + read.FirstDiff.Actual.ToString(CultureInfo.InvariantCulture)
                           + " windowHex=" + read.FirstDiff.WindowHex);
            return;
        }

        List<SignEntry> signs = read.Signs.ToList();
        int x = point.WorldX, y = point.WorldY, z = point.WorldZ;
        string coords = x.ToString(CultureInfo.InvariantCulture) + "," +
                        y.ToString(CultureInfo.InvariantCulture) + "," +
                        z.ToString(CultureInfo.InvariantCulture);
        if (kind == SignEditKind.Create)
        {
            if (signs.Any(s => s.X == x && s.Y == y && s.Z == z))
            {
                Status = "Табличка уже существует: " + coords;
                return;
            }
            signs.Add(new SignEntry(x, y, z, text));
        }
        else
        {
            int index = signs.FindIndex(s => s.X == x && s.Y == y && s.Z == z);
            if (index < 0)
            {
                Status = "Табличка не найдена: " + coords;
                return;
            }
            if (kind == SignEditKind.Set)
                signs[index] = new SignEntry(x, y, z, text);
            else
                signs.RemoveAt(index);
        }

        bool confirmed = await dialogs.ConfirmAsync(
            "Табличка",
            kind + ": " + signPath + "\n" + point + "\nЗаписей: "
            + signs.Count.ToString(CultureInfo.InvariantCulture) + "\n\nПродолжить?",
            CancellationToken.None,
            kind.ToString(),
            danger: kind == SignEditKind.Remove);
        if (!confirmed)
        {
            Status = "Правка отменена.";
            return;
        }

        IsBusy = true;
        try
        {
            byte[] built = SignFile.Build(signs
                .OrderBy(s => s.X).ThenBy(s => s.Y).ThenBy(s => s.Z)
                .ThenBy(s => s.Text, StringComparer.Ordinal)
                .ToList());
            await Task.Run(() =>
            {
                string tmp = signPath + ".tmpwrite";
                File.WriteAllBytes(tmp, built);
                File.Move(tmp, signPath, overwrite: true);
            });
            Status = "Табличка записана: " + signPath + ", записей "
                     + signs.Count.ToString(CultureInfo.InvariantCulture) + ".";
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка правки таблички: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
