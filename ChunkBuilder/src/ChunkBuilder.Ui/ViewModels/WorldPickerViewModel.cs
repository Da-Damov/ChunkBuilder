using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Экран «Миры». Списки контейнеров и их правка идут только через публичные контракты Core;
/// в UI нет поблочной логики, разбора файлов и своей координатной математики.
/// </summary>
public sealed class WorldPickerViewModel : ViewModelBase, IChunkRangeEditor
{
    private const int MaxChestSlots = 16;

    private readonly HomeViewModel home;
    private readonly AppServices services;
    private readonly IDialogService dialogs;
    private readonly ObservableCollection<ContainerEntry> containers = new();
    private readonly ObservableCollection<ContainerEntry> visibleContainers = new();
    private readonly ObservableCollection<ChestSlotDraft> chestSlots = new();

    private string containerTab = "chest";
    private (string Kind, HudPoint Point)? editingKey;
    private ContainerEntry? editingEntry;
    private IReadOnlyList<BlockEntry> availableItems;
    private string signGateMessage = string.Empty;
    private string containerStatus = string.Empty;
    private string[] signLines = new[] { string.Empty, string.Empty, string.Empty, string.Empty };
    private bool isEditorBusy;
    private bool suppressChestSave;
    private readonly Dictionary<int, CancellationTokenSource> chestSaveDebounce = new();
    private readonly HashSet<int> pendingChestSaveIndexes = new();

    public WorldPickerViewModel(HomeViewModel home, AppServices services, IDialogService dialogs)
    {
        this.home = home;
        this.services = services;
        this.dialogs = dialogs;

        availableItems = BuildAvailableItems(Array.Empty<ContainerEntry>());

        SelectOperationCommand = new RelayCommand<OperationKind?>(kind =>
        {
            if (kind is OperationKind value)
                SelectedOperation = value;
        });
        StartOperationCommand = new RelayCommand<OperationKind?>(kind =>
        {
            if (kind is OperationKind value)
                SelectedOperation = value;
            if (home.RunCommand.CanExecute(null))
                home.RunCommand.Execute(null);
        });
        SelectContainerTabCommand = new RelayCommand<string?>(tab =>
        {
            if (!string.IsNullOrWhiteSpace(tab))
                SelectedContainerTab = tab;
        });
        EditContainerCommand = new RelayCommand<ContainerEntry?>(entry =>
        {
            if (entry is not null && !isEditorBusy)
                OpenEditor(entry);
        }, entry => entry is not null);
        CloseEditorCommand = new RelayCommand(() => CloseEditor());
        ClearChestSlotCommand = new AsyncRelayCommand<ChestSlotDraft?>(ClearChestSlotAsync);
        SaveSignCommand = new AsyncRelayCommand(SaveSignAsync);

        home.PropertyChanged += OnHomePropertyChanged;
        RefreshContainers();
    }

    public ICommand SelectOperationCommand { get; }
    public ICommand StartOperationCommand { get; }
    public ICommand SelectContainerTabCommand { get; }
    public ICommand EditContainerCommand { get; }
    public ICommand CloseEditorCommand { get; }
    public ICommand ClearChestSlotCommand { get; }
    public ICommand SaveSignCommand { get; }
    public ICommand OpenWorldPickerCommand => home.OpenWorldPickerCommand;
    public ICommand PickTargetWorldCommand => home.PickTargetWorldCommand;
    public ICommand SelectLightModeCommand => home.SelectLightModeCommand;
    public ICommand ApplyPresetCommand => home.ApplyPresetCommand;
    public ICommand PickExportFileCommand => home.PickExportFileCommand;

    public ObservableCollection<ContainerEntry> VisibleContainers => visibleContainers;
    public ObservableCollection<ChestSlotDraft> ChestSlots => chestSlots;
    public IReadOnlyList<BlockEntry> AvailableItems => availableItems;

    public IReadOnlyList<BlockEntry> DesignBlocks => home.DesignBlocks;
    public IReadOnlyList<AirLight> Lights => home.Lights;
    public IReadOnlyList<CutModeOption> CutModes { get; } = new[]
    {
        new CutModeOption(CutMode.Delete, "Удалить (по умолчанию)"),
        new CutModeOption(CutMode.Copy, "Копировать (мир не менять)"),
        new CutModeOption(CutMode.Air, "Заместить воздухом (legacy)")
    };

    public event Action<string>? WorldPathChangeRequested;

    public string WorldPath
    {
        get => home.WorldPath;
        set
        {
            string next = value?.Trim() ?? string.Empty;
            if (string.Equals(home.WorldPath, next, StringComparison.Ordinal))
                return;
            if (next.Length == 0)
            {
                home.WorldPath = string.Empty;
                return;
            }
            if (!Directory.Exists(next))
                return;
            WorldPathChangeRequested?.Invoke(next);
        }
    }
    public string WorldName => string.IsNullOrWhiteSpace(home.WorldPath)
        ? string.Empty
        : WorldPaths.WorldName(home.WorldPath);
    public string WorldStatus => home.WorldStatus;
    public bool HasWorld => home.HasWorld;
    public string ChunkCountText => home.ChunkCountText;
    public string PlanText => home.PlanText;
    public string Status => home.Status;

    public string FromXText { get => home.FromXText; set => home.FromXText = value; }
    public string FromYText { get => home.FromYText; set => home.FromYText = value; }
    public string FromZText { get => home.FromZText; set => home.FromZText = value; }
    public string ToXText { get => home.ToXText; set => home.ToXText = value; }
    public string ToYText { get => home.ToYText; set => home.ToYText = value; }
    public string ToZText { get => home.ToZText; set => home.ToZText = value; }

    // Экран «Миры» работает только в координатах HUD (X, Z, Y).
    public bool ChunkMode => false;
    public string SecondAxisLabel => "Z";
    public string ThirdAxisLabel => "Y";

    public BlockEntry SelectedBlock { get => home.SelectedBlock; set => home.SelectedBlock = value; }
    public decimal DataValue { get => home.DataValue; set => home.DataValue = value; }
    public AirLight SelectedLight { get => home.SelectedLight; set => home.SelectedLight = value; }
    public bool IsAir => home.IsAir;
    public AirLightMode LightMode => home.LightMode;

    public OperationKind SelectedOperation
    {
        get => ToKind(home.SelectedOperation);
        set
        {
            home.SelectedOperation = ToCore(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsFillOrCut));
            OnPropertyChanged(nameof(IsCut));
            OnPropertyChanged(nameof(IsAirCut));
            OnPropertyChanged(nameof(IsRelight));
            OnPropertyChanged(nameof(ShowSunLevel));
            OnPropertyChanged(nameof(HasContainers));
            OnPropertyChanged(nameof(ShowExportFile));
        }
    }

    public bool IsFillOrCut => SelectedOperation is OperationKind.Fill or OperationKind.Cut;
    public bool IsCut => SelectedOperation == OperationKind.Cut;
    public bool IsRelight => SelectedOperation == OperationKind.Relight;
    public bool ShowSunLevel => IsRelight;
    public bool IsAirCut => home.IsAirCut;
    public bool HasContainers => SelectedOperation is OperationKind.Cut or OperationKind.Export or OperationKind.Copy;
    public bool ShowExportFile => SelectedOperation is OperationKind.Export or OperationKind.Cut;

    public int SunLevel { get => home.SunLevel; set => home.SunLevel = value; }

    public CutMode SelectedCutMode
    {
        get => home.SelectedCutMode;
        set
        {
            home.SelectedCutMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAirCut));
            OnPropertyChanged(nameof(CutModeLabel));
            OnPropertyChanged(nameof(ExportDestinationHint));
        }
    }

    public string CutModeLabel => home.CutModeLabel;
    public string ExportDestinationHint => home.ExportDestinationHint;
    public string ResolvedExportPath => home.ResolvedExportPath;

    public string ExportFileName { get => home.ExportFileName; set => home.ExportFileName = value; }
    public string TargetWorldPath { get => home.TargetWorldPath; set => home.TargetWorldPath = value; }
    public string TargetWorldName => string.IsNullOrWhiteSpace(home.TargetWorldPath)
        ? string.Empty
        : WorldPaths.WorldName(home.TargetWorldPath);

    public string SelectedContainerTab
    {
        get => containerTab;
        set
        {
            if (!SetProperty(ref containerTab, value))
                return;
            CloseEditor(notifyStatus: false);
            ApplyTabFilter();
            OnPropertyChanged(nameof(ShowChestContainers));
            OnPropertyChanged(nameof(ShowSignContainers));
        }
    }

    public bool ShowChestContainers => containerTab == "chest";
    public bool ShowSignContainers => containerTab == "sign";
    public bool HasVisibleContainers => visibleContainers.Count > 0;
    public string ChestTabLabel => "Сундуки (" + CountContainers("chest").ToString(CultureInfo.InvariantCulture) + ")";
    public string SignTabLabel => "Таблички (" + CountContainers("sign").ToString(CultureInfo.InvariantCulture) + ")";

    public bool HasEditor => editingEntry is not null;
    public string EditorTitle => editingEntry?.Title ?? string.Empty;
    public bool IsChestEditor => editingEntry?.IsChest == true;
    public bool IsSignEditor => editingEntry?.IsSign == true;
    public string ContainerStatus
    {
        get => containerStatus;
        private set => SetProperty(ref containerStatus, value);
    }

    public bool IsEditorBusy
    {
        get => isEditorBusy;
        private set => SetProperty(ref isEditorBusy, value);
    }

    public string SignLine1 { get => signLines[0]; set => SetSignLine(0, value); }
    public string SignLine2 { get => signLines[1]; set => SetSignLine(1, value); }
    public string SignLine3 { get => signLines[2]; set => SetSignLine(2, value); }
    public string SignLine4 { get => signLines[3]; set => SetSignLine(3, value); }

    /// <summary>Списки меняются при смене мира, диапазона и после операций Core.</summary>
    public void RefreshContainers()
    {
        (string Kind, HudPoint Point)? previous = editingKey;
        CloseEditor(notifyStatus: false);
        containers.Clear();
        visibleContainers.Clear();
        signGateMessage = string.Empty;

        string path = home.WorldPath;
        if (path.Length == 0 || !Directory.Exists(path))
        {
            availableItems = BuildAvailableItems(containers);
            OnPropertyChanged(nameof(AvailableItems));
            ApplyTabFilter();
            NotifyCounts();
            ContainerStatus = path.Length == 0
                ? "Выберите папку мира на вкладке «Главная»."
                : "Папка мира не найдена: " + path;
            return;
        }

        ChunkSpan span = home.CurrentSpan;
        foreach (ChestInfo info in ChestService.ListChests(path, span))
        {
            HudPoint point = new(info.GlobalX, info.GlobalZ, info.GlobalY);
            ChestDetail detail = ChestService.ShowChest(path, point);
            var warnings = detail.Warnings.ToList();
            string summary = ChestSummary(detail.Items, warnings);
            containers.Add(new ContainerEntry
            {
                Kind = "chest",
                Point = point,
                FilePath = detail.FilePath,
                Valid = detail.Valid,
                Summary = summary,
                Items = detail.Items,
                Warnings = warnings
            });
        }

        SignReadResult signRead = SignService.Verify(path);
        signGateMessage = signRead.CanRewrite
            ? string.Empty
            : "Sign round-trip gate не пройден: " + FormatSignDiff(signRead.FirstDiff, signRead.Error);
        foreach (SignInfo sign in SignService.ListSigns(path, span))
        {
            HudPoint point = new(sign.WorldX, sign.WorldZ, sign.WorldY);
            string[] lines = sign.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            containers.Add(new ContainerEntry
            {
                Kind = "sign",
                Point = point,
                FilePath = "Sign",
                Valid = signRead.CanRewrite,
                Summary = "4 строки",
                Lines = lines.Take(4).ToArray()
            });
        }

        availableItems = BuildAvailableItems(containers);
        OnPropertyChanged(nameof(AvailableItems));
        ApplyTabFilter();
        NotifyCounts();
        ContainerStatus = "Сундуков: " + CountContainers("chest").ToString(CultureInfo.InvariantCulture)
                          + ", табличек: " + CountContainers("sign").ToString(CultureInfo.InvariantCulture) + ".";

        if (previous is { } key)
        {
            ContainerEntry? restored = containers.FirstOrDefault(e => e.Kind == key.Kind && e.Point == key.Point);
            if (restored is not null)
                OpenEditor(restored, suppressStatus: true);
        }
    }

    private void OnHomePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(HomeViewModel.SelectedOperation))
        {
            OnPropertyChanged(nameof(SelectedOperation));
            OnPropertyChanged(nameof(IsFillOrCut));
            OnPropertyChanged(nameof(IsCut));
            OnPropertyChanged(nameof(IsAirCut));
            OnPropertyChanged(nameof(IsRelight));
            OnPropertyChanged(nameof(ShowSunLevel));
            OnPropertyChanged(nameof(HasContainers));
            OnPropertyChanged(nameof(ShowExportFile));
        }
        if (args.PropertyName is nameof(HomeViewModel.SelectedCutMode))
        {
            OnPropertyChanged(nameof(SelectedCutMode));
            OnPropertyChanged(nameof(IsAirCut));
            OnPropertyChanged(nameof(CutModeLabel));
        }
        if (args.PropertyName is nameof(HomeViewModel.ResolvedExportPath) or nameof(HomeViewModel.ExportDestinationHint))
        {
            OnPropertyChanged(nameof(ResolvedExportPath));
            OnPropertyChanged(nameof(ExportDestinationHint));
        }
        if (args.PropertyName is nameof(HomeViewModel.WorldPath))
        {
            OnPropertyChanged(nameof(WorldPath));
            OnPropertyChanged(nameof(WorldName));
            RefreshContainers();
        }
        if (args.PropertyName is nameof(HomeViewModel.FromX) or nameof(HomeViewModel.FromY) or nameof(HomeViewModel.FromZ)
            or nameof(HomeViewModel.ToX) or nameof(HomeViewModel.ToY) or nameof(HomeViewModel.ToZ)
            or nameof(HomeViewModel.ToIsEmpty))
        {
            RefreshContainers();
        }
        if (args.PropertyName is nameof(HomeViewModel.TargetWorldPath))
        {
            OnPropertyChanged(nameof(TargetWorldPath));
            OnPropertyChanged(nameof(TargetWorldName));
        }

        if (args.PropertyName is not null)
            OnPropertyChanged(args.PropertyName);
    }

    private void ApplyTabFilter()
    {
        visibleContainers.Clear();
        foreach (ContainerEntry entry in containers.Where(e => e.Kind == containerTab))
            visibleContainers.Add(entry);
        OnPropertyChanged(nameof(HasVisibleContainers));
    }

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(ChestTabLabel));
        OnPropertyChanged(nameof(SignTabLabel));
    }

    private int CountContainers(string kind) => containers.Count(e => e.Kind == kind);

    private void OpenEditor(ContainerEntry entry, bool suppressStatus = false)
    {
        if (ReferenceEquals(editingEntry, entry) && !suppressStatus)
        {
            CloseEditor();
            return;
        }

        if (editingEntry is not null && !ReferenceEquals(editingEntry, entry))
            editingEntry.IsEditorOpen = false;

        editingEntry = entry;
        editingKey = (entry.Kind, entry.Point);
        entry.IsEditorOpen = true;

        if (entry.IsChest)
        {
            suppressChestSave = true;
            try
            {
                chestSlots.Clear();
                int occupied = Math.Min(entry.Items.Count, MaxChestSlots);
                for (int i = 0; i < MaxChestSlots; i++)
                {
                    ChestItem? item = i < occupied ? entry.Items[i] : null;
                    string name = item?.Name ?? string.Empty;
                    int count = item is null ? 1 : (int)Math.Min(item.Count, int.MaxValue);
                    var draft = new ChestSlotDraft(i, name, item?.Data ?? 0, count, item is not null)
                    {
                        SelectedBlock = FindAvailable(name) ?? availableItems.FirstOrDefault()
                    };
                    WireChestDraft(draft);
                    chestSlots.Add(draft);
                }
            }
            finally
            {
                suppressChestSave = false;
            }
        }
        else
        {
            for (int i = 0; i < signLines.Length; i++)
                signLines[i] = entry.Lines.ElementAtOrDefault(i) ?? string.Empty;
        }

        if (!suppressStatus)
        {
            var messages = new List<string>(entry.Warnings);
            if (entry.IsSign && signGateMessage.Length > 0)
                messages.Add(signGateMessage);
            ContainerStatus = messages.Count > 0
                ? string.Join("\n", messages)
                : "Редактор: " + entry.Title + ".";
        }

        NotifyEditor();
        if (entry.IsSign)
            NotifySignLines();
    }

    private void CloseEditor(bool notifyStatus = true)
    {
        CancelChestSaveDebounce();
        if (editingEntry is not null)
            editingEntry.IsEditorOpen = false;
        editingEntry = null;
        editingKey = null;
        foreach (ChestSlotDraft draft in chestSlots)
            UnwireChestDraft(draft);
        chestSlots.Clear();
        NotifyEditor();
        if (notifyStatus)
            ContainerStatus = string.Empty;
    }

    private void NotifyEditor()
    {
        OnPropertyChanged(nameof(HasEditor));
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(IsChestEditor));
        OnPropertyChanged(nameof(IsSignEditor));
    }

    private void UpdateChestEditorAfterWrite(ChestDetail detail)
    {
        if (editingEntry is null)
            return;

        var warnings = detail.Warnings.ToList();
        editingEntry.Valid = detail.Valid;
        editingEntry.Items = detail.Items;
        editingEntry.Warnings = warnings;
        editingEntry.Summary = ChestSummary(detail.Items, warnings);

        suppressChestSave = true;
        try
        {
            int occupied = Math.Min(detail.Items.Count, MaxChestSlots);
            for (int i = 0; i < chestSlots.Count && i < MaxChestSlots; i++)
            {
                ChestItem? item = i < occupied ? detail.Items[i] : null;
                string name = item?.Name ?? string.Empty;
                int count = item is null ? 1 : (int)Math.Min(item.Count, int.MaxValue);
                ChestSlotDraft draft = chestSlots[i];
                BlockEntry? selected = FindAvailable(name) ?? availableItems.FirstOrDefault();
                if (!Equals(draft.SelectedBlock, selected))
                    draft.SelectedBlock = selected;
                if (!string.Equals(draft.Name, name, StringComparison.Ordinal))
                    draft.Name = name;
                if (draft.Data != (item?.Data ?? 0))
                    draft.Data = item?.Data ?? 0;
                if (draft.Count != count)
                    draft.Count = count;
            }
        }
        finally
        {
            suppressChestSave = false;
        }
    }

    private void NotifySignLines()
    {
        OnPropertyChanged(nameof(SignLine1));
        OnPropertyChanged(nameof(SignLine2));
        OnPropertyChanged(nameof(SignLine3));
        OnPropertyChanged(nameof(SignLine4));
    }

    private void SetSignLine(int index, string value)
        => SetProperty(ref signLines[index], value,
            "SignLine" + (index + 1).ToString(CultureInfo.InvariantCulture));

    private void WireChestDraft(ChestSlotDraft draft)
        => draft.PropertyChanged += OnChestDraftPropertyChanged;

    private void UnwireChestDraft(ChestSlotDraft draft)
        => draft.PropertyChanged -= OnChestDraftPropertyChanged;

    private void OnChestDraftPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (suppressChestSave || isEditorBusy)
            return;
        if (sender is not ChestSlotDraft draft || editingEntry is null || !editingEntry.IsChest)
            return;
        if (args.PropertyName is not (nameof(ChestSlotDraft.SelectedBlock)
            or nameof(ChestSlotDraft.Name)
            or nameof(ChestSlotDraft.Data)
            or nameof(ChestSlotDraft.Count)))
            return;

        int occupied = editingEntry.Items.Count;
        if (draft.Index > occupied)
            return;

        ScheduleChestSave(draft);
    }

    private void CancelChestSaveDebounce()
    {
        foreach (CancellationTokenSource cts in chestSaveDebounce.Values)
            cts.Cancel();
        chestSaveDebounce.Clear();
        pendingChestSaveIndexes.Clear();
    }

    private void ScheduleChestSave(ChestSlotDraft draft)
    {
        if (chestSaveDebounce.TryGetValue(draft.Index, out CancellationTokenSource? existing))
            existing.Cancel();

        var cts = new CancellationTokenSource();
        chestSaveDebounce[draft.Index] = cts;
        _ = DebouncedSaveChestSlotAsync(draft.Index, cts.Token);
    }

    private async Task DebouncedSaveChestSlotAsync(int index, CancellationToken ct)
    {
        try
        {
            await Task.Delay(350, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (chestSaveDebounce.TryGetValue(index, out CancellationTokenSource? current)
                && current.IsCancellationRequested)
            {
                chestSaveDebounce.Remove(index);
            }
        }

        if (ct.IsCancellationRequested)
            return;

        if (pendingChestSaveIndexes.Contains(index))
            return;
        pendingChestSaveIndexes.Add(index);
        try
        {
            ChestSlotDraft? draft = chestSlots.FirstOrDefault(s => s.Index == index);
            if (draft is not null)
                await SaveChestSlotAsync(draft, automatic: true);
        }
        finally
        {
            pendingChestSaveIndexes.Remove(index);
        }
    }

    private async Task SaveChestSlotAsync(ChestSlotDraft? draft, bool automatic = false)
    {
        if (draft is null || editingEntry is null || !editingEntry.IsChest || isEditorBusy)
        {
            if (!automatic)
                ContainerStatus = "Выберите сундук в списке.";
            return;
        }
        if (home.WorldPath.Length == 0)
        {
            ContainerStatus = "Мир не выбран.";
            return;
        }

        int occupied = editingEntry.Items.Count;
        if (draft.Index > occupied)
        {
            if (!automatic)
                ContainerStatus = "Слот больше не существует — обновите список.";
            return;
        }

        string name = draft.Name.Trim();
        byte data = (byte)Math.Clamp(draft.Data, 0, 255);
        uint count = (uint)Math.Clamp(draft.Count, 0, int.MaxValue);

        if (draft.Index == occupied)
        {
            if (name.Length == 0)
                return;
            if (occupied >= MaxChestSlots)
            {
                ContainerStatus = "Сундук уже содержит 16 предметов.";
                return;
            }

            var addItem = new ChestItem(name, data, count);
            ChestEditPlan addPlan = ChestService.BuildEdit(home.WorldPath, editingEntry.Point, ChestEditKind.Add, occupied, addItem);
            if (!await ApplyChestPlanAsync(addPlan, "Добавить предмет", danger: false))
                return;
            ContainerStatus = "Предмет добавлен в слот " + (occupied + 1).ToString(CultureInfo.InvariantCulture) + ".";
            return;
        }

        ChestItem current = editingEntry.Items[draft.Index];
        if (name.Length == 0)
        {
            if (!automatic)
                ContainerStatus = "Введите имя предмета.";
            return;
        }

        if (string.Equals(current.Name, name, StringComparison.Ordinal)
            && current.Data == data
            && current.Count == count)
            return;

        var item = new ChestItem(name, data, count);
        ChestEditPlan plan = ChestService.BuildEdit(home.WorldPath, editingEntry.Point, ChestEditKind.Set, draft.Index, item);
        if (!await ApplyChestPlanAsync(plan, "Сохранить слот", danger: false, refresh: !automatic))
            return;

        ContainerStatus = "Слот " + (draft.Index + 1).ToString(CultureInfo.InvariantCulture) + " сохранён.";
    }

    private async Task ClearChestSlotAsync(ChestSlotDraft? draft)
    {
        if (draft is null || !draft.IsOccupied || editingEntry is null || !editingEntry.IsChest || isEditorBusy)
        {
            ContainerStatus = "Выберите занятый слот сундука.";
            return;
        }
        if (home.WorldPath.Length == 0)
        {
            ContainerStatus = "Мир не выбран.";
            return;
        }
        if (draft.Index >= editingEntry.Items.Count)
        {
            ContainerStatus = "Слот больше не существует — обновите список.";
            return;
        }

        ChestItem current = editingEntry.Items[draft.Index];
        var cleared = new ChestItem(string.Empty, 0, 0);
        if (current.Name.Length == 0 && current.Data == 0 && current.Count == 0)
        {
            ContainerStatus = "Слот уже очищен.";
            return;
        }

        ChestEditPlan plan = ChestService.BuildEdit(home.WorldPath, editingEntry.Point,
            ChestEditKind.Set, draft.Index, cleared);
        if (!await ApplyChestPlanAsync(plan, "Очистить слот", danger: true))
            return;

        ContainerStatus = "Слот " + (draft.Index + 1).ToString(CultureInfo.InvariantCulture) + " очищен.";
    }

    private async Task<bool> ApplyChestPlanAsync(ChestEditPlan plan, string label, bool danger, bool refresh = true)
    {
        if (!plan.Ok)
        {
            ContainerStatus = "План правки отклонён: " + (plan.Error ?? "неизвестная ошибка");
            return false;
        }
        if (plan.RawCopy)
        {
            ContainerStatus = "Файл не изменён (raw-copy): " + string.Join("\n", plan.Warnings);
            return false;
        }

        IsEditorBusy = true;
        try
        {
            ChestEditResult result = await Task.Run(() =>
                ChestService.RunEdit(plan, services.DataPaths, new OperationOptions()));
            if (!result.Ok)
            {
                ContainerStatus = "Ошибка записи сундука: " + (result.Error ?? result.Status);
                return false;
            }
            if (refresh)
                RefreshContainers();
            else if (editingKey is { } key)
            {
                ChestDetail detail = ChestService.ShowChest(home.WorldPath, key.Point);
                UpdateChestEditorAfterWrite(detail);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ContainerStatus = "Ошибка правки сундука: " + ex.Message;
            return false;
        }
        finally
        {
            IsEditorBusy = false;
        }
    }

    private async Task SaveSignAsync()
    {
        if (editingEntry is null || !editingEntry.IsSign || isEditorBusy)
        {
            ContainerStatus = "Выберите табличку в списке.";
            return;
        }
        if (home.WorldPath.Length == 0)
        {
            ContainerStatus = "Мир не выбран.";
            return;
        }

        string text = string.Join("\n", signLines.Select(line => line.TrimEnd()).Where(line => line.Length > 0));
        HudPoint point = editingEntry.Point;
        SignEditPlan plan = SignService.BuildSetText(home.WorldPath,
            point.WorldX, point.WorldY, point.WorldZ, text);

        if (!plan.Ok)
        {
            ContainerStatus = "План правки отклонён: " + (plan.Error ?? "неизвестная ошибка");
            return;
        }
        if (plan.RawCopy)
        {
            ContainerStatus = "Sign round-trip gate не пройден, файл не изменён: "
                              + (plan.FirstDiff is null
                                  ? plan.Error ?? "ошибка"
                                  : FormatSignDiff(plan.FirstDiff, plan.Error));
            return;
        }

        string details = string.Join("\n", plan.Warnings);
        bool confirmed = await dialogs.ConfirmAsync(
            "Табличка",
            "Заменить текст: " + plan.FullPath + "\n" + editingEntry.Title
            + "\n" + details + "\n\nПродолжить?",
            CancellationToken.None,
            "Заменить");
        if (!confirmed)
        {
            ContainerStatus = "Правка отменена.";
            return;
        }

        IsEditorBusy = true;
        try
        {
            SignEditResult result = await Task.Run(() =>
                SignService.RunEdit(plan, services.DataPaths, new OperationOptions()));
            if (!result.Ok)
            {
                ContainerStatus = "Ошибка правки таблички: " + (result.Error ?? result.Status);
                return;
            }
            RefreshContainers();
            ContainerStatus = "Текст таблички записан: " + editingEntry.Title + ".";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ContainerStatus = "Ошибка правки таблички: " + ex.Message;
        }
        finally
        {
            IsEditorBusy = false;
        }
    }

    private static string ChestSummary(IReadOnlyList<ChestItem> items, List<string> warnings)
    {
        int occupied = Math.Min(items.Count, MaxChestSlots);
        long total = items.Sum(item => (long)item.Count);
        if (items.Count > MaxChestSlots)
            warnings.Add("В файле больше 16 предметов: редактор показывает первые 16.");
        return "(" + occupied.ToString(CultureInfo.InvariantCulture) + "/" + MaxChestSlots.ToString(CultureInfo.InvariantCulture) + ") ("
               + total.ToString(CultureInfo.InvariantCulture) + " штук)";
    }

    private static string FormatSignDiff(SignDiff? diff, string? error)
    {
        if (diff is null)
            return error ?? "ошибка round-trip.";
        return "offset=" + diff.Offset.ToString(CultureInfo.InvariantCulture)
               + " expected=" + diff.Expected.ToString(CultureInfo.InvariantCulture)
               + " actual=" + diff.Actual.ToString(CultureInfo.InvariantCulture)
               + " windowHex=" + diff.WindowHex;
    }

    private BlockEntry? FindAvailable(string name)
        => availableItems.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.Ordinal));

    private static IReadOnlyList<BlockEntry> BuildAvailableItems(IEnumerable<ContainerEntry> entries)
    {
        var result = BlockCatalog.All.Where(b => b.Id != 0).ToList();
        var names = new HashSet<string>(result.Select(b => b.Name), StringComparer.Ordinal);
        foreach (ContainerEntry entry in entries)
        {
            foreach (ChestItem item in entry.Items)
            {
                if (item.Name.Length > 0 && names.Add(item.Name))
                    result.Add(new BlockEntry(0, string.Empty, item.Name, item.Name));
            }
        }
        return result
            .OrderBy(b => b.Label, StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true))
            .ThenBy(b => b.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static OperationKind ToKind(OperationType type) => type switch
    {
        OperationType.Export => OperationKind.Export,
        OperationType.Import => OperationKind.Import,
        OperationType.Cut => OperationKind.Cut,
        OperationType.Copy => OperationKind.Copy,
        OperationType.Relight => OperationKind.Relight,
        OperationType.Fill => OperationKind.Fill,
        _ => OperationKind.Fill
    };

    private static OperationType ToCore(OperationKind kind) => kind switch
    {
        OperationKind.Export => OperationType.Export,
        OperationKind.Import => OperationType.Import,
        OperationKind.Cut => OperationType.Cut,
        OperationKind.Copy => OperationType.Copy,
        OperationKind.Relight => OperationType.Relight,
        _ => OperationType.Fill
    };
}
