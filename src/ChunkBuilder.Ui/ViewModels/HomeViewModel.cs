using System.Globalization;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// «Главная»: мир, диапазон, блок, свет, файл .bsbuild и запуск операций Core.
/// План строится только через публичные билдеры Core; запись идёт через OperationRunner
/// или через stream-перегрузки .bsbuild. Никакой поблочной логики и координатной математики UI нет.
/// </summary>
public sealed class HomeViewModel : ViewModelBase
{
    private readonly AppServices services;
    private readonly IDialogService dialogs;
    private readonly Func<CancellationToken> tokenProvider;

    private string worldPath = string.Empty;
    private string worldStatus = "Папка мира не выбрана. Автопоиск отключён — укажите путь вручную.";
    private BlockEntry selectedBlock;
    private decimal dataValue;
    private AirLight selectedLight;
    private int fromX, fromY, fromZ, toX, toY, toZ;
    private bool toIsEmpty = true;
    private string planText = "Заполните параметры — план появится здесь.";
    private string status = "Готово к работе.";
    private OperationType selectedOperation = OperationType.Fill;
    private string exportFileName = string.Empty;
    private string importFileName = string.Empty;
    private string targetWorldPath = string.Empty;
    private int centerX, centerY = 64, centerZ;
    private byte[]? importBytes;
    private string importPath = string.Empty;
    private bool isBusy;
    private CutMode selectedCutMode = CutMode.Delete;
    private int sunLevel = 1;
    private readonly ImportArchivePreviewService importPreviewService = new();
    private ImportArchiveResult? importArchive;
    private bool isArchivePreviewBusy;
    private int importPreviewVersion;

    private static readonly ushort[] DesignBlockIds =
    {
        1, 8, 4, 3, 7, 5, 6, 20, 9, 21, 14, 15, 16, 13, 17, 10, 22, 72, 150, 29, 73, 18, 11, 74
    };

    public HomeViewModel(AppServices services, IDialogService dialogs, Func<CancellationToken> tokenProvider)
    {
        this.services = services;
        this.dialogs = dialogs;
        this.tokenProvider = tokenProvider;

        Blocks = BlockCatalog.All
            .OrderBy(b => b.Label, StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true))
            .ThenBy(b => b.Id)
            .ToList();
        DesignBlocks = DesignBlockIds
            .Select(FindBlock)
            .Where(b => b is not null)
            .Select(b => b!.Value)
            .ToList();
        Lights = AirLights.All.ToList();
        CollisionPolicies = Enum.GetValues<CollisionPolicy>().ToList();
        selectedBlock = DesignBlocks.First(b => b.Id == 8); // Камень — как в макете.
        selectedLight = Lights.First();
        ApplySettings(services.Settings.GetCurrent());
        services.Settings.SettingsChanged += settings =>
            Dispatcher.UIThread.Post(() => ApplySettings(settings));

        SelectOperationCommand = new RelayCommand<OperationType?>(kind =>
        {
            if (kind is not OperationType value)
                return;
            if (SelectedOperation == value)
            {
                // Повторный клик по уже выбранной ячейке не должен снимать её отметку.
                OnPropertyChanged(nameof(SelectedOperation));
                return;
            }
            SelectedOperation = value;
        });
        SelectLightModeCommand = new RelayCommand<AirLightMode?>(mode =>
        {
            if (mode is not AirLightMode value) return;
            byte data = value switch
            {
                AirLightMode.Keep => 0,
                AirLightMode.Recalculate => 1,
                _ => 2
            };
            AirLight? light = Lights.FirstOrDefault(l => l.Data == data);
            if (light is null) return;
            if (SelectedLight.Data == light.Value.Data)
            {
                OnPropertyChanged(nameof(SelectedLight));
                return;
            }
            SelectedLight = light.Value;
        });
        ApplyPresetCommand = new RelayCommand<string>(ApplyPreset);
        OpenWorldPickerCommand = new RelayCommand(() => WorldPickerRequested?.Invoke());
        PickTargetWorldCommand = new RelayCommand(() => TargetWorldPickRequested?.Invoke());
        PickImportFileCommand = new RelayCommand(() => ImportFilePickRequested?.Invoke());
        PickExportFileCommand = new RelayCommand(() => ExportFilePickRequested?.Invoke());
        RunCommand = new AsyncRelayCommand(RunAsync, () => !isBusy && worldPath.Length > 0);
        PrepareCommand = new RelayCommand(() => RefreshPlan());
    }

    public event Action<string, int>? ProgressStarted;
    public event Action<double, int, int>? ProgressChanged;
    public event Action? ProgressFinished;
    public event Action? OperationCompleted;
    public event Action<string>? ToastRequested;
    public event Action? WorldPickerRequested;
    public event Action? TargetWorldPickRequested;
    public event Action? ImportFilePickRequested;
    public event Action? ExportFilePickRequested;

    public ICommand RunCommand { get; }
    public ICommand PrepareCommand { get; }
    public ICommand SelectOperationCommand { get; }
    public ICommand SelectLightModeCommand { get; }
    public ICommand ApplyPresetCommand { get; }
    public ICommand OpenWorldPickerCommand { get; }
    public ICommand PickTargetWorldCommand { get; }
    public ICommand PickImportFileCommand { get; }
    public ICommand PickExportFileCommand { get; }

    public IReadOnlyList<BlockEntry> Blocks { get; }
    public IReadOnlyList<BlockEntry> DesignBlocks { get; }
    public IReadOnlyList<AirLight> Lights { get; }
    public IReadOnlyList<CollisionPolicy> CollisionPolicies { get; }

    public OperationType SelectedOperation
    {
        get => selectedOperation;
        set
        {
            if (SetProperty(ref selectedOperation, value))
            {
                OnPropertyChanged(nameof(OperationTitle));
                OnPropertyChanged(nameof(NeedsBuildFile));
                OnPropertyChanged(nameof(NeedsTargetWorld));
                OnPropertyChanged(nameof(ShowBlock));
                OnPropertyChanged(nameof(ShowSunLevel));
                RefreshPlan();
            }
        }
    }

    public string OperationTitle => selectedOperation switch
    {
        OperationType.Fill => "Заполнить",
        OperationType.Export => "Экспорт .bsbuild",
        OperationType.Import => "Импорт .bsbuild",
        OperationType.Cut => "Вырезать",
        OperationType.Copy => "Копировать мир → мир",
        OperationType.Relight => "Осветить",
        _ => "Операция"
    };

    public bool NeedsBuildFile => selectedOperation == OperationType.Import;
    public bool NeedsTargetWorld => selectedOperation == OperationType.Copy;
    public bool ShowBlock => selectedOperation == OperationType.Fill;
    public bool ShowSunLevel => selectedOperation == OperationType.Relight;
    public bool ShowExportFile => selectedOperation is OperationType.Export or OperationType.Cut;
    public bool IsCut => selectedOperation == OperationType.Cut;
    public bool IsAirCut => selectedCutMode == CutMode.Air;

    public IReadOnlyList<CutMode> CutModes { get; } = new[] { CutMode.Delete, CutMode.Copy, CutMode.Air };

    public CutMode SelectedCutMode
    {
        get => selectedCutMode;
        set
        {
            if (SetProperty(ref selectedCutMode, value))
            {
                OnPropertyChanged(nameof(IsAirCut));
                OnPropertyChanged(nameof(CutModeLabel));
                OnPropertyChanged(nameof(ResolvedExportPath));
                OnPropertyChanged(nameof(ExportDestinationHint));
                RefreshPlan();
            }
        }
    }

    public string CutModeLabel => selectedCutMode switch
    {
        CutMode.Delete => "Удалить (по умолчанию): чанки удаляются из мира после проверки архива.",
        CutMode.Copy => "Копировать: мир не меняется, создаётся только проверенный архив.",
        CutMode.Air => "Заместить воздухом (legacy): после проверки архива чанки заполняются Air(1,light).",
        _ => "Неизвестный режим вырезки."
    };

    public string ResolvedExportPath
    {
        get
        {
            if (selectedOperation is not (OperationType.Export or OperationType.Cut))
                return string.Empty;
            string? nameArg = string.IsNullOrWhiteSpace(exportFileName) ? null : exportFileName;
            try
            {
                return WorldArtifactPaths.Resolve(services.DataPaths, null, nameArg, worldPath, selectedOperation == OperationType.Cut);
            }
            catch (ArgumentException ex)
            {
                return "Ошибка пути: " + ex.Message;
            }
        }
    }

    public string ExportDestinationHint
    {
        get
        {
            if (selectedOperation is not (OperationType.Export or OperationType.Cut))
                return string.Empty;
            string resolved = ResolvedExportPath;
            if (resolved.StartsWith("Ошибка пути:", StringComparison.Ordinal))
                return resolved;
            string def = WorldArtifactPaths.Resolve(services.DataPaths, null, null, worldPath,
                selectedOperation == OperationType.Cut);
            if (selectedOperation == OperationType.Cut && !string.IsNullOrWhiteSpace(worldPath))
            {
                try
                {
                    def = WorldArtifactPaths.FreeCutWorldFolder(def, worldPath);
                }
                catch (ArgumentException)
                {
                    // The plan reports the invalid world name; the hint keeps the Cut root.
                }
            }
            return string.IsNullOrWhiteSpace(exportFileName)
                ? $"По умолчанию: {def}"
                : selectedOperation == OperationType.Cut
                    ? $"Папка Cut: {resolved}"
                    : $"Архив: {resolved}";
        }
    }

    /// <summary>Drag&amp;drop скрыт на Android: SAF не даёт гарантированный локальный путь.</summary>
    public bool AllowDragDrop => !OperatingSystem.IsAndroid();

    public string WorldPath
    {
        get => worldPath;
        set
        {
            string next = BlockResolver.CleanPath(value);
            if (string.Equals(worldPath, next, StringComparison.Ordinal))
                return;
            if (SetProperty(ref worldPath, next))
            {
                OnPropertyChanged(nameof(HasWorld));
                RebuildArchivePlan();
                RefreshPlan();
            }
        }
    }

    public bool HasWorld => worldPath.Length > 0;

    public string WorldStatus
    {
        get => worldStatus;
        private set => SetProperty(ref worldStatus, value);
    }

    public string ChunkCountText => "чанков: " + CurrentSpan.Count.ToString(CultureInfo.InvariantCulture);

    public string PlanText
    {
        get => planText;
        private set => SetProperty(ref planText, value);
    }

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
                ((AsyncRelayCommand)RunCommand).NotifyCanExecuteChanged();
        }
    }

    public BlockEntry SelectedBlock
    {
        get => selectedBlock;
        set
        {
            if (SetProperty(ref selectedBlock, value))
            {
                OnPropertyChanged(nameof(IsAir));
                OnPropertyChanged(nameof(DataLabel));
                RefreshPlan();
            }
        }
    }

    public decimal DataValue
    {
        get => dataValue;
        set
        {
            if (SetProperty(ref dataValue, Math.Clamp(value, 0, 255)))
                RefreshPlan();
        }
    }

    public AirLight SelectedLight
    {
        get => selectedLight;
        set
        {
            if (SetProperty(ref selectedLight, value))
            {
                OnPropertyChanged(nameof(LightMode));
                RefreshPlan();
            }
        }
    }

    /// <summary>Яркость sun для «Осветить», 0..15.</summary>
    public int SunLevel
    {
        get => sunLevel;
        set
        {
            int next = Math.Clamp(value, 0, 15);
            if (SetProperty(ref sunLevel, next))
                RefreshPlan();
        }
    }

    public bool IsAir => selectedBlock.Id == 1;
    public string DataLabel => IsAir ? "Освещение" : "Data (0–255)";
    public byte EffectiveData => IsAir ? selectedLight.Data : (byte)dataValue;
    private byte EffectiveCutLight => selectedCutMode == CutMode.Air ? selectedLight.Data : CutOperation.DefaultLight;

    public AirLightMode LightMode => selectedLight.Data switch
    {
        0 => AirLightMode.Keep,
        1 => AirLightMode.Recalculate,
        _ => AirLightMode.Night
    };

    public int FromX { get => fromX; set => SetCoord(ref fromX, value); }
    public int FromY { get => fromY; set => SetCoord(ref fromY, value); }
    public int FromZ { get => fromZ; set => SetCoord(ref fromZ, value); }
    public int ToX { get => toX; set => SetCoord(ref toX, value); }
    public int ToY { get => toY; set => SetCoord(ref toY, value); }
    public int ToZ { get => toZ; set => SetCoord(ref toZ, value); }

    public string FromXText { get => IntText(fromX); set => SetFromText(value, v => FromX = v); }
    public string FromYText { get => IntText(fromY); set => SetFromText(value, v => FromY = v); }
    public string FromZText { get => IntText(fromZ); set => SetFromText(value, v => FromZ = v); }
    public string ToXText { get => toIsEmpty ? string.Empty : IntText(toX); set => SetToText(value, v => toX = v); }
    public string ToYText { get => toIsEmpty ? string.Empty : IntText(toY); set => SetToText(value, v => toY = v); }
    public string ToZText { get => toIsEmpty ? string.Empty : IntText(toZ); set => SetToText(value, v => toZ = v); }

    public bool ToIsEmpty
    {
        get => toIsEmpty;
        set
        {
            if (SetProperty(ref toIsEmpty, value))
            {
                OnPropertyChanged(nameof(ToXText));
                OnPropertyChanged(nameof(ToYText));
                OnPropertyChanged(nameof(ToZText));
                RefreshPlan();
            }
        }
    }

    public string ExportFileName
    {
        get => exportFileName;
        set
        {
            if (SetProperty(ref exportFileName, value))
            {
                OnPropertyChanged(nameof(ResolvedExportPath));
                OnPropertyChanged(nameof(ExportDestinationHint));
                RefreshPlan();
            }
        }
    }

    public string ImportFileName
    {
        get => importFileName;
        private set
        {
            if (SetProperty(ref importFileName, value))
                OnPropertyChanged(nameof(HasImportFile));
        }
    }

    public bool HasImportFile => importFileName.Length > 0 || importBytes is not null;

    /// <summary>Превью архива строится до подтверждения операции, записи на диск нет.</summary>
    public bool HasArchivePreview => importArchive is not null && importArchive.Ok;
    public bool IsArchivePreviewBusy => isArchivePreviewBusy;
    public ArchivePreview? ArchivePreview => importArchive?.Preview;
    public string ArchiveSummaryText => importArchive?.Preview.Summary ?? ImportFileName;
    public string ArchiveCountsText => importArchive?.Preview.CountsText ?? string.Empty;
    public string ArchiveSha256Text => importArchive?.Preview.Sha256Text ?? string.Empty;
    public string ArchiveFilesText => importArchive?.Preview.FilesText ?? string.Empty;
    public string ArchivePlanText => importArchive?.Preview.PlanText ?? string.Empty;
    public IReadOnlyList<ArchiveFilePreviewRow> ArchiveFormatRows =>
        importArchive?.Preview.FormatRows ?? Array.Empty<ArchiveFilePreviewRow>();
    public IReadOnlyList<string> ArchivePreviewErrors =>
        importArchive?.Preview.Errors ?? Array.Empty<string>();

    public string TargetWorldPath
    {
        get => targetWorldPath;
        set
        {
            string next = BlockResolver.CleanPath(value);
            if (SetProperty(ref targetWorldPath, next))
                RefreshPlan();
        }
    }

    public int CenterX { get => centerX; set => SetCenter(ref centerX, value); }
    public int CenterY { get => centerY; set => SetCenter(ref centerY, value); }
    public int CenterZ { get => centerZ; set => SetCenter(ref centerZ, value); }

    private CollisionPolicy collision = CollisionPolicy.Overwrite;

    public CollisionPolicy Collision
    {
        get => collision;
        set
        {
            if (SetProperty(ref collision, value))
            {
                RebuildArchivePlan();
                RefreshPlan();
            }
        }
    }

    public ChunkSpan CurrentSpan => ChunkSpan.Between(
        new HudPoint(fromX, fromY, fromZ),
        toIsEmpty ? new HudPoint(fromX, fromY, fromZ) : new HudPoint(toX, toY, toZ));

    public void SetImportBytes(string displayName, byte[] bytes)
    {
        ImportFileName = displayName;
        importPath = string.Empty;
        importBytes = bytes;
        OnPropertyChanged(nameof(HasImportFile));
        RequestArchivePreview();
    }

    public void SetImportPath(string path)
    {
        importBytes = null;
        importPath = BlockResolver.CleanPath(path);
        ImportFileName = string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetFileName(path);
        OnPropertyChanged(nameof(HasImportFile));
        RequestArchivePreview();
    }

    private void SetCenter(ref int field, int value)
    {
        if (SetProperty(ref field, value))
            RebuildArchivePlan();
    }

    private BsBuildConflictOptions ImportConflicts()
    {
        Settings settings = services.Settings.GetCurrent();
        // Политика берётся из настроек Core и передаётся в Core напрямую: стратегия
        // (в т.ч. резолв «ask» в безопасный fallback) выполняется Core, UI не дублирует её.
        return new BsBuildConflictOptions
        {
            ChunkConflict = settings.DefaultChunkConflict,
            ChestConflict = settings.DefaultChestConflict
        };
    }

    /// <summary>
    /// Существующие файлы назначения из плана импорта. Core при политике skip складывает их
    /// в Skip, при replace — в Overwrite; для вопроса нужны только выбранные «Спрашивать» типы.
    /// </summary>
    private static CopyConflictReport BuildConflictReport(OperationPlan plan,
        BsBuildConflictOptions conflicts, bool askChunks, bool askChests)
    {
        var chunks = new List<string>();
        var chests = new List<string>();
        foreach (string path in plan.Overwrite.Concat(plan.Skip))
        {
            if (askChests && path.EndsWith(".chest", StringComparison.OrdinalIgnoreCase))
                chests.Add(path);
            else if (askChunks && path.EndsWith(".chunk", StringComparison.OrdinalIgnoreCase))
                chunks.Add(path);
        }

        return new CopyConflictReport(chunks, chests, conflicts.ChunkConflict, conflicts.ChestConflict);
    }

    private void RequestArchivePreview()
    {
        int version = ++importPreviewVersion;
        importArchive = null;
        isArchivePreviewBusy = HasImportFile;
        NotifyArchivePreview();
        RefreshPlan();
        if (!HasImportFile)
            return;

        string name = ImportFileName;
        string? path = importBytes is null ? importPath : null;
        byte[]? bytes = importBytes;
        string world = worldPath;
        int cx = centerX, cy = centerY, cz = centerZ;
        BsBuildConflictOptions conflicts = ImportConflicts();

        _ = Task.Run(() =>
        {
            try
            {
                return importPreviewService.Read(name, path, bytes, world, cx, cy, cz, conflicts);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                var failed = new BsBuildReadResult { SourcePath = name };
                failed.Errors.Add(ex.Message);
                return importPreviewService.Build(name, failed, world, cx, cy, cz, conflicts);
            }
        }).ContinueWith(task =>
        {
            ImportArchiveResult result = task.Result;
            Dispatcher.UIThread.Post(() =>
            {
                if (version != importPreviewVersion)
                    return;
                importArchive = result.Archive is null
                    ? result
                    : importPreviewService.Build(result.DisplayName, result.Read, worldPath,
                        centerX, centerY, centerZ, ImportConflicts());
                isArchivePreviewBusy = false;
                NotifyArchivePreview();
                RefreshPlan();
            });
        });
    }

    /// <summary>Новые координаты/мир/политика меняют план, но не требуют повторного чтения архива.</summary>
    private void RebuildArchivePlan()
    {
        if (importArchive?.Archive is null)
            return;
        importArchive = importPreviewService.Build(importArchive.DisplayName, importArchive.Read,
            worldPath, centerX, centerY, centerZ, ImportConflicts());
        NotifyArchivePreview();
    }

    private void NotifyArchivePreview()
    {
        OnPropertyChanged(nameof(HasArchivePreview));
        OnPropertyChanged(nameof(IsArchivePreviewBusy));
        OnPropertyChanged(nameof(ArchivePreview));
        OnPropertyChanged(nameof(ArchiveSummaryText));
        OnPropertyChanged(nameof(ArchiveCountsText));
        OnPropertyChanged(nameof(ArchiveSha256Text));
        OnPropertyChanged(nameof(ArchiveFilesText));
        OnPropertyChanged(nameof(ArchivePlanText));
        OnPropertyChanged(nameof(ArchiveFormatRows));
        OnPropertyChanged(nameof(ArchivePreviewErrors));
    }

    public void SetExportPath(string path)
    {
        if (!string.IsNullOrWhiteSpace(path)) ExportFileName = path;
    }

    public void SetTargetWorld(string path) => TargetWorldPath = path;

    private void SetCoord(ref int field, int value)
    {
        if (SetProperty(ref field, value))
            RefreshPlan();
    }

    private static BlockEntry? FindBlock(ushort id) =>
        BlockCatalog.All.FirstOrDefault(b => b.Id == id);

    private static string IntText(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void SetFromText(string? value, Action<int> assign)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            assign(parsed);
    }

    private void SetToText(string? value, Action<int> assign)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            ToIsEmpty = true;
            return;
        }
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            return;

        assign(parsed);
        if (toIsEmpty)
        {
            toIsEmpty = false;
            OnPropertyChanged(nameof(ToIsEmpty));
        }
        RefreshPlan();
    }

    private void ApplySettings(Settings settings)
    {
        if (settings.LastBlockId is ushort id && FindBlock(id) is BlockEntry block)
            SelectedBlock = block;
        if (settings.LastData is byte data && !IsAir)
            DataValue = data;

        AirLight? light = Lights.FirstOrDefault(l =>
            string.Equals(l.Name, settings.DefaultLighting, StringComparison.OrdinalIgnoreCase));
        if (light.HasValue)
            SelectedLight = light.Value;

        Collision = CollisionPolicyText.Parse(settings.DefaultChunkConflict);
    }

    private void SaveSettings()
    {
        services.Settings.Update(s =>
        {
            s.LastBlockId = selectedBlock.Id;
            s.LastData = EffectiveData;
            s.DefaultLighting = selectedLight.Name;
            s.DefaultChunkConflict = CollisionPolicyText.Format(Collision);
        });
    }

    private void ApplyPreset(string? preset)
    {
        switch (preset)
        {
            case "chest":
                SelectedBlock = Blocks.First(b => b.Id == 72);
                DataValue = 128;
                break;
            case "spawner":
                SelectedBlock = Blocks.First(b => b.Id == 79);
                DataValue = 0;
                break;
            case "air":
                SelectedBlock = Blocks.First(b => b.Id == 1);
                break;
        }
    }

    /// <summary>Read-only план для карточки превью. Записи на диск нет.</summary>
    private void RefreshPlan()
    {
        try
        {
            WorldStatus = worldPath.Length == 0
                ? "Папка мира не выбрана. Автопоиск отключён — укажите путь вручную."
                : $"Мир: {worldPath}";
            OnPropertyChanged(nameof(ChunkCountText));

            if (worldPath.Length == 0)
            {
                PlanText = "Выберите папку мира.";
                return;
            }

            ChunkSpan span = CurrentSpan;
            switch (selectedOperation)
            {
                case OperationType.Fill:
                {
                    var errors = new List<string>();
                    var warnings = new List<string>();
                    FillOperation.Validate(worldPath, span, selectedBlock, errors, warnings);
                    if (errors.Count > 0)
                    {
                        PlanText = "Ошибки плана:\n• " + string.Join("\n• ", errors);
                        return;
                    }
                    OperationPlan plan = FillOperation.BuildOperation(worldPath, span, selectedBlock, EffectiveData);
                    PlanText = PlanPreviewFormatter.Format(plan.ToDto(), warnings);
                    return;
                }
                case OperationType.Export:
                {
                    string outPath = SafeResolveExportPath(cut: false);
                    if (outPath.StartsWith("Ошибка пути:", StringComparison.Ordinal))
                    {
                        PlanText = outPath;
                        return;
                    }
                    BsBuildPlan plan = BsBuildWriter.BuildPlan(worldPath, span);
                    PlanText = plan.Ok
                        ? $"Экспорт: {plan.ChunkCount} чанков, {plan.ChestCount} сундуков, Sign: {plan.HasSign}, signs.json: {plan.HasSigns}.\nАрхив: {outPath}\n" +
                          PlanPreviewFormatter.FormatList("Предупреждения", plan.Warnings)
                        : "Ошибки плана:\n• " + string.Join("\n• ", plan.Errors);
                    return;
                }
                case OperationType.Cut:
                {
                    string outPath = SafeResolveExportPath(cut: true);
                    if (outPath.StartsWith("Ошибка пути:", StringComparison.Ordinal))
                    {
                        PlanText = outPath;
                        return;
                    }
                    byte cutLight = EffectiveCutLight;
                    CutPlan plan = CutOperation.BuildPlan(worldPath, span, outPath, cutLight, selectedCutMode);
                    string modeText = selectedCutMode switch
                    {
                        CutMode.Delete => "удаление чанков из мира",
                        CutMode.Copy => "копирование без изменения мира",
                        CutMode.Air => $"замена на Air(1,{cutLight})",
                        _ => "неизвестный режим"
                    };
                    PlanText = plan.Ok
                        ? $"Вырезка: {span.Count} чанков, режим: {modeText}.\nПапка Cut: {plan.OutPath}\n" +
                          "Бэкап создаётся перед фазой B (кроме режима Копировать).\n" +
                          PlanPreviewFormatter.FormatList("Предупреждения", plan.Warnings)
                        : "Ошибки плана:\n• " + string.Join("\n• ", plan.Errors);
                    return;
                }
                case OperationType.Import:
                    PlanText = isArchivePreviewBusy
                        ? "Проверка архива…"
                        : importArchive is null
                            ? "Выберите файл .bsbuild."
                            : importArchive.Preview.PlanText;
                    return;
                case OperationType.Copy:
                    PlanText = targetWorldPath.Length > 0
                        ? $"Копирование: {span.Count} чанков из {WorldPaths.WorldName(worldPath)} " +
                          $"в {WorldPaths.WorldName(targetWorldPath)}."
                        : "Выберите мир-приёмник.";
                    return;
                case OperationType.Relight:
                {
                    // Живой план только для чтения: без лимита. Мягкий лимит выбирается при запуске.
                    RelightPlan plan = RelightOperation.BuildPlan(worldPath, span, SunLevel);
                    PlanText = PlanPreviewFormatter.FormatRelight(plan);
                    return;
                }
                default:
                    PlanText = string.Empty;
                    return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            PlanText = "Не удалось построить план: " + ex.Message;
        }
    }

    /// <summary>Запуск выбранной операции: план → подтверждение → runner. Возвращает управление по завершении.</summary>
    public async Task RunAsync()
    {
        if (isBusy || worldPath.Length == 0) return;
        IsBusy = true;
        Status = "Подготовка плана…";
        CancellationToken ct = tokenProvider();
        Stream? exportStream = null;

        try
        {
            SaveSettings();
            PreparedOperation prepared = await BuildForExecutionAsync(ct);
            if (prepared.Errors.Count > 0)
            {
                Status = "План отклонён: " + prepared.Errors[0];
                PlanText = "Ошибки плана:\n• " + string.Join("\n• ", prepared.Errors);
                ToastRequested?.Invoke(Status);
                return;
            }

            PlanText = prepared.Preview;
            if (prepared.Notice is { } notice)
            {
                Status = notice;
                ToastRequested?.Invoke(notice);
                return;
            }

            bool confirmed = await dialogs.ConfirmAsync(
                "Подтверждение операции",
                $"{OperationTitle}\n{prepared.Preview}\n\nПродолжить?",
                CancellationToken.None,
                ConfirmLabel(),
                selectedOperation is OperationType.Fill or OperationType.Cut or OperationType.Import or OperationType.Copy);
            if (!confirmed)
            {
                Status = "Операция отменена пользователем.";
                return;
            }

            if (selectedOperation == OperationType.Export && OperatingSystem.IsAndroid())
            {
                exportStream = await dialogs.SaveFileStreamAsync(
                    Path.GetFileName(ExportFileName), CancellationToken.None);
                prepared.OutputStream = exportStream;
            }

            StartProgress(Math.Max(1, prepared.Total));

            // StartProgress пересоздаёт CTS — токен исполнения берём после сброса,
            // иначе кнопка «Отмена» не прервёт уже запущенную операцию.
            ct = tokenProvider();
            var progress = new Progress<OperationProgress>(p => ReportProgress(p));
            OperationReportUi report = await Task.Run(
                () => Execute(prepared, progress, ct), ct);

            LastReport = report;
            Status = report.Summary;
            ToastRequested?.Invoke($"{OperationTitle}: {report.StatusText}");
            await dialogs.ShowReportAsync(report, CancellationToken.None);
            OperationCompleted?.Invoke();
        }
        catch (OperationCanceledException)
        {
            Status = "Операция отменена.";
            ToastRequested?.Invoke(Status);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка: " + ex.Message;
            ToastRequested?.Invoke(Status);
        }
        finally
        {
            exportStream?.Dispose();
            IsBusy = false;
            ProgressFinished?.Invoke();
        }
    }

    public OperationReportUi? LastReport { get; private set; }

    private string ConfirmLabel() => selectedOperation switch
    {
        OperationType.Fill or OperationType.Copy => "Перезаписать",
        OperationType.Cut => "Вырезать",
        OperationType.Import => "Разместить",
        OperationType.Relight => "Осветить",
        _ => "Экспортировать"
    };

    private async Task<PreparedOperation> BuildForExecutionAsync(CancellationToken ct)
    {
        ChunkSpan span = CurrentSpan;
        switch (selectedOperation)
        {
            case OperationType.Fill:
            {
                var errors = new List<string>();
                var warnings = new List<string>();
                FillOperation.Validate(worldPath, span, selectedBlock, errors, warnings);
                OperationPlan plan = FillOperation.BuildOperation(worldPath, span, selectedBlock, EffectiveData);
                return new PreparedOperation(selectedOperation, OperationTitle, plan, null, null, null, null,
                    PlanPreviewFormatter.Format(plan.ToDto(), warnings), plan.ActionableCount, errors, warnings, null);
            }
            case OperationType.Export:
            {
                string outPath = SafeResolveExportPath(cut: false);
                if (outPath.StartsWith("Ошибка пути:", StringComparison.Ordinal))
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, outPath);
                BsBuildPlan plan = BsBuildWriter.BuildPlan(worldPath, span);
                string preview = plan.Ok
                    ? $"Экспорт: {plan.ChunkCount} чанков, {plan.ChestCount} сундуков, Sign: {plan.HasSign}.\nАрхив: {outPath}"
                    : "Ошибки плана:\n• " + string.Join("\n• ", plan.Errors);
                return new PreparedOperation(selectedOperation, OperationTitle, null, plan, null, null, null,
                    preview, plan.Entries.Count, new List<string>(plan.Errors), new List<string>(plan.Warnings), null)
                { OutPath = outPath };
            }
            case OperationType.Cut:
            {
                string outPath = SafeResolveExportPath(cut: true);
                if (outPath.StartsWith("Ошибка пути:", StringComparison.Ordinal))
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, outPath);
                byte cutLight = EffectiveCutLight;
                CutPlan plan = CutOperation.BuildPlan(worldPath, span, outPath, cutLight, selectedCutMode);
                string modeText = selectedCutMode switch
                {
                    CutMode.Delete => "удаление чанков",
                    CutMode.Copy => "копирование без изменения мира",
                    CutMode.Air => $"замена на Air(1,{cutLight})",
                    _ => "неизвестный режим"
                };
                string preview = plan.Ok
                    ? $"Вырезка: {span.Count} чанков, режим: {modeText}.\nПапка Cut: {plan.OutPath}."
                    : "Ошибки плана:\n• " + string.Join("\n• ", plan.Errors);
                return new PreparedOperation(selectedOperation, OperationTitle, null, null, plan, null, null,
                    preview, plan.Replace?.Files.Count ?? 1, new List<string>(plan.Errors), new List<string>(plan.Warnings), null)
                { OutPath = outPath, CutMode = selectedCutMode };
            }
            case OperationType.Import:
            {
                if (!HasImportFile)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, "Файл .bsbuild не выбран.");

                Settings settings = services.Settings.GetCurrent();
                BsBuildConflictOptions conflicts = ImportConflicts();
                ImportArchiveResult result = importArchive is not null && importArchive.Ok
                    ? importArchive
                    : await Task.Run(() => importPreviewService.Read(
                        ImportFileName,
                        importBytes is null ? importPath : null,
                        importBytes,
                        worldPath, centerX, centerY, centerZ, conflicts), ct);
                if (!result.Ok || result.Plan is null)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle,
                        string.Join("; ", result.Read.Errors), result.Read.Warnings);

                // «Спрашивать»: до запуска показываем существующие файлы и уточняем политику.
                bool askChunks = BsBuildConflictOptions.IsAskPolicy(settings.DefaultChunkConflict);
                bool askChests = BsBuildConflictOptions.IsAskPolicy(settings.DefaultChestConflict);
                if (askChunks || askChests)
                {
                    CopyConflictReport report = BuildConflictReport(result.Plan, conflicts, askChunks, askChests);
                    if (report.Chunk.Count > 0 || report.Chest.Count > 0)
                    {
                        conflicts = await dialogs.ConfirmCopyConflictsAsync(report, conflicts, ct);
                        result = importPreviewService.Build(result.DisplayName, result.Read,
                            worldPath, centerX, centerY, centerZ, conflicts);
                        if (!result.Ok || result.Plan is null)
                            return PreparedOperation.Fail(selectedOperation, OperationTitle,
                                string.Join("; ", result.Read.Errors), result.Read.Warnings);
                    }
                }

                OperationPlan plan = result.Plan;
                return new PreparedOperation(selectedOperation, OperationTitle, plan, null, null, null,
                    result.Archive, result.Preview.PlanText, plan.ActionableCount,
                    new List<string>(plan.Errors), new List<string>(plan.Warnings), null);
            }
            case OperationType.Copy:
            {
                if (targetWorldPath.Length == 0)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, "Мир-приёмник не выбран.");
                if (!Directory.Exists(targetWorldPath))
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, "Папка мира-приёмника не найдена.");

                var settings = services.Settings.GetCurrent();
                // Хранимая политика (replace|skip|ask) передаётся в Core напрямую:
                // резолв стратегии и проверка выполняются Core, UI не дублирует политики.
                var conflictOptions = new BsBuildConflictOptions
                {
                    ChunkConflict = settings.DefaultChunkConflict,
                    ChestConflict = settings.DefaultChestConflict
                };

                // Dry-run ничего не пишет: архив строится в памяти и проверяется.
                BsBuildCopyResult previewResult = await Task.Run(() => BsBuildCopier.Run(
                    worldPath, span, targetWorldPath, 0, 0, 0, services.DataPaths,
                    new OperationOptions { DryRun = true, CancellationToken = ct }, conflictOptions), ct);

                bool hasConflicts = previewResult.Conflicts is { } c
                    && ((BsBuildConflictOptions.IsAskPolicy(settings.DefaultChunkConflict) && c.Chunk.Count > 0)
                 || (BsBuildConflictOptions.IsAskPolicy(settings.DefaultChestConflict) && c.Chest.Count > 0));
                if (hasConflicts)
                {
                    conflictOptions = await dialogs.ConfirmCopyConflictsAsync(
                        previewResult.Conflicts!, conflictOptions, ct);
                }

                BsBuildCopyResult finalPreview = hasConflicts
                    ? await Task.Run(() => BsBuildCopier.Run(
                        worldPath, span, targetWorldPath, 0, 0, 0, services.DataPaths,
                        new OperationOptions { DryRun = true, CancellationToken = ct }, conflictOptions), ct)
                    : previewResult;

                if (!finalPreview.Ok)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle,
                        string.Join("; ", finalPreview.Errors), finalPreview.Warnings);

                OperationPlan? plan = finalPreview.Plan;
                string preview = plan is null
                    ? "Копирование: план не построен."
                    : PlanPreviewFormatter.Format(plan.ToDto(), finalPreview.Warnings);
                string conflictSummary = finalPreview.Conflicts is null
                    ? string.Empty
                    : $"\nКонфликты: чанки {finalPreview.Conflicts.Chunk.Count} ({finalPreview.Conflicts.ChunkPolicy}), " +
                      $"сундуки {finalPreview.Conflicts.Chest.Count} ({finalPreview.Conflicts.ChestPolicy}).";
                return new PreparedOperation(selectedOperation, OperationTitle, null, null, null, finalPreview, null,
                    preview + conflictSummary, Math.Max(1, plan?.ActionableCount ?? 1), new List<string>(),
                    new List<string>(finalPreview.Warnings), null)
                { ConflictOptions = conflictOptions };
            }
            case OperationType.Relight:
            {
                long? limit = null;
                if (span.Count > ChunkSpan.MaxChunks)
                {
                    LimitChoice? choice = await dialogs.ConfirmLimitAsync(span.Count, ChunkSpan.MaxChunks, ct);
                    if (choice is null)
                        return PreparedOperation.WithNotice(selectedOperation, OperationTitle, "Операция отменена.");
                    if (choice == LimitChoice.Limit)
                        limit = ChunkSpan.MaxChunks;
                }

                RelightPlan plan = await Task.Run(
                    () => RelightOperation.BuildPlan(worldPath, span, SunLevel, limit), ct);
                string preview = PlanPreviewFormatter.FormatRelight(plan);
                if (!plan.Ok)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle,
                        string.Join("; ", plan.Errors), plan.Warnings);
                if (plan.Overwrite.Count == 0)
                    return PreparedOperation.WithNotice(selectedOperation, OperationTitle,
                        "Нет существующих чанков для освещения.", preview);

                string limitLine = plan.Limited
                    ? $"\nЛимит: первые {plan.Processed} из {plan.Planned} (limit={plan.Limit})."
                    : string.Empty;
                bool confirmed = await dialogs.ConfirmAsync(
                    "Освещение",
                    $"ОСВЕТИТЬ?\nВоздух->{SunLevel}, Вода->0, Блоки->{SunLevel}\nID не меняются!"
                    + $"\n\nПерезаписать: {plan.Overwrite.Count}, пропустить: {plan.Skip.Count}" + limitLine,
                    ct, "Осветить");
                if (!confirmed)
                    return PreparedOperation.WithNotice(selectedOperation, OperationTitle,
                        "Операция отменена пользователем.", preview);

                OperationPlan operation = RelightOperation.BuildOperation(worldPath, span, SunLevel, plan);
                return new PreparedOperation(selectedOperation, OperationTitle, operation, null, null, null, null,
                    preview, Math.Max(1, plan.Overwrite.Count), new List<string>(),
                    new List<string>(plan.Warnings), null)
                { RelightPreview = plan };
            }
            default:
                return PreparedOperation.Fail(selectedOperation, OperationTitle, "Неизвестная операция.");
        }
    }

    private OperationReportUi Execute(PreparedOperation prepared, IProgress<OperationProgress> progress, CancellationToken ct)
    {
        var options = new OperationOptions
        {
            CancellationToken = ct,
            Progress = progress,
            ContinueOnError = true
        };

        switch (prepared.Type)
        {
            case OperationType.Fill:
            case OperationType.Import:
            {
                OperationRunner runner = services.Runner;
                Action<OperationProgress> onProgress = p => ReportProgress(p);
                Action<OperationResult> onCompleted = _ => { };
                runner.ProgressChanged += onProgress;
                runner.OperationCompleted += onCompleted;
                try
                {
                    OperationResult result = runner.Run(prepared.Plan!, options);
                    return PlanPreviewFormatter.ToReport(result, prepared.Plan!.Files.Select(f => f.RelativePath));
                }
                finally
                {
                    runner.ProgressChanged -= onProgress;
                    runner.OperationCompleted -= onCompleted;
                }
            }
            case OperationType.Export:
            {
                string outPath = prepared.OutPath ?? SafeResolveExportPath(cut: false);
                BsBuildResult result;
                if (prepared.OutputStream is not null)
                {
                    using Stream stream = prepared.OutputStream;
                    result = BsBuildWriter.WriteToStream(prepared.ExportPlan!, stream, options);
                }
                else
                {
                    result = BsBuildWriter.Write(prepared.ExportPlan!, outPath,
                        services.DataPaths, options);
                }
                return new OperationReportUi(
                    OperationTitle, result.Status, "Экспорт .bsbuild",
                    result.Files.Select(f => f.Path).ToList(), result.Warnings, result.Errors,
                    string.Empty, result.OpId);
            }
            case OperationType.Cut:
            {
                string outPath = prepared.OutPath ?? SafeResolveExportPath(cut: true);
                byte cutLight = prepared.CutMode == CutMode.Air ? selectedLight.Data : CutOperation.DefaultLight;
                CutResult result = CutOperation.Run(worldPath, CurrentSpan, outPath, cutLight,
                    prepared.CutMode, services.DataPaths, options);
                IEnumerable<string> files = (result.Export?.Files.Select(f => f.Path)
                    ?? Enumerable.Empty<string>())
                    .Concat(result.Plan?.Replace?.Files.Select(f => f.RelativePath)
                    ?? Enumerable.Empty<string>());
                var warnings = new List<string>(result.Warnings);
                warnings.Add($"Архив: {result.ArchivePath}");
                warnings.Add($"Режим: {prepared.CutMode}");
                if (result.Verify is not null)
                    warnings.Add(result.Verify.Ok ? "Верификация архива: OK" : "Верификация архива: ошибка");
                return new OperationReportUi(
                    OperationTitle, result.Status, "Вырезка: " + prepared.CutMode,
                    files.ToList(), warnings, result.Errors,
                    result.BackupPath ?? string.Empty, result.OperationId ?? string.Empty);
            }
            case OperationType.Copy:
            {
                BsBuildCopyResult result = BsBuildCopier.Run(
                    worldPath, CurrentSpan, targetWorldPath, 0, 0, 0, services.DataPaths, options,
                    prepared.ConflictOptions);
                IEnumerable<string> files = result.Plan?.Files.Select(f => f.RelativePath)
                    ?? result.Export?.Files.Select(f => f.Path)
                    ?? Enumerable.Empty<string>();
                var warnings = new List<string>(result.Warnings);
                if (result.Conflicts is not null)
                {
                    warnings.Add($"Конфликты чанков: {result.Conflicts.Chunk.Count}, политика: {result.Conflicts.ChunkPolicy}");
                    warnings.Add($"Конфликты сундуков: {result.Conflicts.Chest.Count}, политика: {result.Conflicts.ChestPolicy}");
                }
                return new OperationReportUi(
                    OperationTitle, result.Result?.Status ?? "error", "Копирование мира",
                    files.ToList(), warnings, result.Errors,
                    result.Result?.BackupPath ?? string.Empty, result.Result?.OpId ?? result.TempArchivePath);
            }
            case OperationType.Relight:
            {
                OperationResult result = services.Runner.Run(prepared.Plan!, options);
                return BuildRelightReport(prepared.RelightPreview!, result);
            }
            default:
                return new OperationReportUi(OperationTitle, "error", "Неизвестная операция",
                    Array.Empty<string>(), Array.Empty<string>(), new[] { "Неизвестная операция." }, string.Empty, string.Empty);
        }
    }

    private OperationReportUi BuildRelightReport(RelightPlan plan, OperationResult result)
    {
        var warnings = new List<string>(result.Warnings)
        {
            plan.Limited
                ? $"Лимит: limited=true, limit={plan.Limit}, planned={plan.Planned}, processed={plan.Processed}"
                : $"Лимит: limited=false, planned={plan.Planned}, processed={plan.Processed}"
        };
        string description =
            $"Перезаписано: {plan.Overwrite.Count}, пропущено: {plan.Skip.Count}. "
            + $"Записано: {result.Written}, ошибок: {result.Failed}, отменено: {result.Cancelled}.";
        return new OperationReportUi("Освещение", result.Status, description,
            plan.Overwrite, warnings, result.Errors, result.BackupPath, result.OpId);
    }

    private void StartProgress(int total)
    {
        ProgressStarted?.Invoke(OperationTitle, Math.Max(1, total));
    }

    private void ReportProgress(OperationProgress p)
    {
        int total = Math.Max(1, p.TotalFiles);
        double percent = total <= 0 ? 0 : 100d * p.DoneFiles / total;
        ProgressChanged?.Invoke(percent, p.DoneFiles, total);
    }

    private string SafeResolveExportPath(bool cut)
    {
        string? nameArg = string.IsNullOrWhiteSpace(exportFileName) ? null : exportFileName;
        try
        {
            return WorldArtifactPaths.Resolve(services.DataPaths, null, nameArg, worldPath, cut);
        }
        catch (ArgumentException ex)
        {
            return "Ошибка пути: " + ex.Message;
        }
    }

    private sealed record PreparedOperation(
        OperationType Type,
        string Title,
        OperationPlan? Plan,
        BsBuildPlan? ExportPlan,
        CutPlan? CutPlan,
        BsBuildCopyResult? CopyPreview,
        BsBuildArchive? Archive,
        string Preview,
        int Total,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings,
        string? Unused)
    {
        /// <summary>Android SAF: поток выгрузки, когда локальный путь недоступен.</summary>
        public Stream? OutputStream { get; set; }
        public string? OutPath { get; init; }
        public CutMode CutMode { get; init; } = CutMode.Delete;
        public BsBuildConflictOptions? ConflictOptions { get; init; }

        /// <summary>План освещения для отчёта (relight).</summary>
        public RelightPlan? RelightPreview { get; init; }

        /// <summary>Сообщение вместо запуска: отмена, «нечего делать».</summary>
        public string? Notice { get; init; }

        public static PreparedOperation Fail(OperationType type, string title, string error,
            IEnumerable<string>? warnings = null) =>
            new(type, title, null, null, null, null, null, error, 1, new[] { error },
                warnings?.ToArray() ?? Array.Empty<string>(), null);

        public static PreparedOperation WithNotice(OperationType type, string title, string message,
            string? preview = null) =>
            new(type, title, null, null, null, null, null, preview ?? message, 1, Array.Empty<string>(),
                Array.Empty<string>(), null) { Notice = message };
    }
}
