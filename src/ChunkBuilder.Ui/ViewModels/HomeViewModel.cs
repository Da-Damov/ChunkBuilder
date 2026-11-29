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
    private string exportFileName = "chunks.bsbuild";
    private string importFileName = string.Empty;
    private string targetWorldPath = string.Empty;
    private int centerX, centerY = 64, centerZ;
    private byte[]? importBytes;
    private string importPath = string.Empty;
    private bool isBusy;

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
            if (kind is OperationType value) SelectedOperation = value;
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
            if (light is not null) SelectedLight = light.Value;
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
        _ => "Операция"
    };

    public bool NeedsBuildFile => selectedOperation is OperationType.Import or OperationType.Cut;
    public bool NeedsTargetWorld => selectedOperation == OperationType.Copy;
    public bool ShowBlock => selectedOperation == OperationType.Fill;
    public bool ShowExportFile => selectedOperation is OperationType.Export or OperationType.Cut;

    /// <summary>Drag&amp;drop скрыт на Android: SAF не даёт гарантированный локальный путь.</summary>
    public bool AllowDragDrop => !OperatingSystem.IsAndroid();

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (SetProperty(ref worldPath, BlockResolver.CleanPath(value)))
            {
                OnPropertyChanged(nameof(HasWorld));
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

    public bool IsAir => selectedBlock.Id == 1;
    public string DataLabel => IsAir ? "Освещение" : "Data (0–255)";
    public byte EffectiveData => IsAir ? selectedLight.Data : (byte)dataValue;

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
        set => SetProperty(ref exportFileName, value);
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

    public string TargetWorldPath
    {
        get => targetWorldPath;
        set => SetProperty(ref targetWorldPath, BlockResolver.CleanPath(value));
    }

    public int CenterX { get => centerX; set => SetProperty(ref centerX, value); }
    public int CenterY { get => centerY; set => SetProperty(ref centerY, value); }
    public int CenterZ { get => centerZ; set => SetProperty(ref centerZ, value); }

    private CollisionPolicy collision = CollisionPolicy.Overwrite;

    public CollisionPolicy Collision
    {
        get => collision;
        set
        {
            if (SetProperty(ref collision, value))
                RefreshPlan();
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
        RefreshPlan();
    }

    public void SetImportPath(string path)
    {
        importBytes = null;
        importPath = BlockResolver.CleanPath(path);
        ImportFileName = string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetFileName(path);
        OnPropertyChanged(nameof(HasImportFile));
        RefreshPlan();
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

        Collision = settings.DefaultChunkConflict == "skip"
            ? CollisionPolicy.Skip
            : CollisionPolicy.Overwrite;
    }

    private void SaveSettings()
    {
        services.Settings.Update(s =>
        {
            s.LastBlockId = selectedBlock.Id;
            s.LastData = EffectiveData;
            s.DefaultLighting = selectedLight.Name;
            s.DefaultChunkConflict = Collision == CollisionPolicy.Skip ? "skip" : "replace";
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
                    PlanText = Format(plan.ToDto(), warnings);
                    return;
                }
                case OperationType.Export:
                {
                    BsBuildPlan plan = BsBuildWriter.BuildPlan(worldPath, span);
                    PlanText = plan.Ok
                        ? $"Экспорт: {plan.ChunkCount} чанков, {plan.ChestCount} сундуков, Sign: {plan.HasSign}, signs.json: {plan.HasSigns}.\n" +
                          FormatList("Предупреждения", plan.Warnings)
                        : "Ошибки плана:\n• " + string.Join("\n• ", plan.Errors);
                    return;
                }
                case OperationType.Cut:
                {
                    if (string.IsNullOrWhiteSpace(ExportFileName))
                    {
                        PlanText = "Укажите имя .bsbuild для вырезанного фрагмента.";
                        return;
                    }
                    CutPlan plan = CutOperation.BuildPlan(worldPath, span, ExportFileName, EffectiveData);
                    PlanText = plan.Ok
                        ? $"Вырезка: {span.Count} чанков → Air(1,{EffectiveData}), архив рядом с миром.\n" +
                          FormatList("Предупреждения", plan.Warnings)
                        : "Ошибки плана:\n• " + string.Join("\n• ", plan.Errors);
                    return;
                }
                case OperationType.Import:
                    PlanText = HasImportFile
                        ? $"Импорт: {ImportFileName}. Центральный чанк HUD ({CenterX}, {CenterY}, {CenterZ}). " +
                          "Точный план будет построен после проверки архива при запуске."
                        : "Выберите файл .bsbuild.";
                    return;
                case OperationType.Copy:
                    PlanText = targetWorldPath.Length > 0
                        ? $"Копирование: {span.Count} чанков из {WorldPaths.WorldName(worldPath)} " +
                          $"в {WorldPaths.WorldName(targetWorldPath)}."
                        : "Выберите мир-приёмник.";
                    return;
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

    private static string Format(OperationPlanDto dto, IEnumerable<string>? warnings)
    {
        string bounds = dto.Blocks is null
            ? "—"
            : $"X {dto.Blocks.MinX}..{dto.Blocks.MaxX}, Y {dto.Blocks.MinY}..{dto.Blocks.MaxY}, Z {dto.Blocks.MinZ}..{dto.Blocks.MaxZ}";
        string hud = dto.Hud is null
            ? "—"
            : $"({dto.Hud.From.X}, {dto.Hud.From.Y}, {dto.Hud.From.Z}) .. ({dto.Hud.To.X}, {dto.Hud.To.Y}, {dto.Hud.To.Z})";

        return new[]
        {
            $"Операция: {dto.Type}; мир: {dto.WorldName}",
            $"Чанков: {dto.ChunkCount}; HUD: {hud}",
            $"Границы в блоках: {bounds}",
            $"Создать: {dto.Create.Length}, перезаписать: {dto.Overwrite.Length}, удалить: {dto.Delete.Length}, пропустить: {dto.Skip.Length}",
            FormatList("Предупреждения", warnings?.ToArray() ?? dto.Warnings),
            FormatList("Ошибки", dto.Errors)
        }.Aggregate((a, b) => a + "\n" + b);
    }

    private static string FormatList(string title, IReadOnlyList<string> items) =>
        items.Count == 0 ? title + ": —" : title + ":\n• " + string.Join("\n• ", items);

    private async Task RunAsync()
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
                    Format(plan.ToDto(), warnings), plan.ActionableCount, errors, warnings, null);
            }
            case OperationType.Export:
            {
                BsBuildPlan plan = BsBuildWriter.BuildPlan(worldPath, span);
                string preview = plan.Ok
                    ? $"Экспорт: {plan.ChunkCount} чанков, {plan.ChestCount} сундуков, Sign: {plan.HasSign}."
                    : "Ошибки плана:\n• " + string.Join("\n• ", plan.Errors);
                return new PreparedOperation(selectedOperation, OperationTitle, null, plan, null, null, null,
                    preview, plan.Entries.Count, new List<string>(plan.Errors), new List<string>(plan.Warnings), null);
            }
            case OperationType.Cut:
            {
                CutPlan plan = CutOperation.BuildPlan(worldPath, span, ExportFileName, EffectiveData);
                string preview = plan.Ok
                    ? $"Вырезка: {span.Count} чанков → Air(1,{EffectiveData}); архив: {ExportFileName}."
                    : "Ошибки плана:\n• " + string.Join("\n• ", plan.Errors);
                return new PreparedOperation(selectedOperation, OperationTitle, null, null, plan, null, null,
                    preview, plan.Replace?.Files.Count ?? 1, new List<string>(plan.Errors), new List<string>(plan.Warnings), null);
            }
            case OperationType.Import:
            {
                if (!HasImportFile)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, "Файл .bsbuild не выбран.");

                BsBuildArchive? archive;
                if (importBytes is not null)
                {
                    using var stream = new MemoryStream(importBytes, writable: false);
                    BsBuildReadResult read = BsBuildReader.Read(stream, ImportFileName);
                    if (!read.Ok)
                        return PreparedOperation.Fail(selectedOperation, OperationTitle, string.Join("; ", read.Errors), read.Warnings);
                    archive = read.Archive;
                }
                else
                {
                    BsBuildReadResult read = BsBuildReader.Read(importPath);
                    if (!read.Ok)
                        return PreparedOperation.Fail(selectedOperation, OperationTitle, string.Join("; ", read.Errors), read.Warnings);
                    archive = read.Archive;
                }

                if (archive is null)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, "Архив пуст.");

                (int ox, int oy, int oz) = ImportOffsets(archive);
                var conflicts = new BsBuildConflictOptions
                {
                    ChunkConflict = Collision == CollisionPolicy.Skip ? "skip" : "replace",
                    ChestConflict = "skip"
                };
                OperationPlan plan = BsBuildImporter.BuildPlan(worldPath, archive, ox, oy, oz, conflicts);
                string preview = $"Импорт: {ImportFileName}, {plan.ChunkCount} чанков, смещение ({ox}, {oy}, {oz}).";
                return new PreparedOperation(selectedOperation, OperationTitle, plan, null, null, null, archive,
                    preview, plan.ActionableCount, new List<string>(plan.Errors), new List<string>(plan.Warnings), null);
            }
            case OperationType.Copy:
            {
                if (targetWorldPath.Length == 0)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, "Мир-приёмник не выбран.");
                if (!Directory.Exists(targetWorldPath))
                    return PreparedOperation.Fail(selectedOperation, OperationTitle, "Папка мира-приёмника не найдена.");

                // Dry-run ничего не пишет: архив строится в памяти и проверяется.
                BsBuildCopyResult previewResult = await Task.Run(() => BsBuildCopier.Run(
                    worldPath, span, targetWorldPath, 0, 0, 0, services.DataPaths,
                    new OperationOptions { DryRun = true, CancellationToken = ct }), ct);
                if (!previewResult.Ok)
                    return PreparedOperation.Fail(selectedOperation, OperationTitle,
                        string.Join("; ", previewResult.Errors), previewResult.Warnings);

                OperationPlan? plan = previewResult.Plan;
                string preview = plan is null
                    ? "Копирование: план не построен."
                    : Format(plan.ToDto(), previewResult.Warnings);
                return new PreparedOperation(selectedOperation, OperationTitle, null, null, null, previewResult, null,
                    preview, Math.Max(1, plan?.ActionableCount ?? 1), new List<string>(), new List<string>(previewResult.Warnings), null);
            }
            default:
                return PreparedOperation.Fail(selectedOperation, OperationTitle, "Неизвестная операция.");
        }
    }

    /// <summary>Смещение в чанках: центральный чанк архива совмещается с HUD-координатой пользователя.</summary>
    private (int ox, int oy, int oz) ImportOffsets(BsBuildArchive archive)
    {
        int cx = ChunkFiles.ChunkIndex(centerX);
        int cy = ChunkFiles.ChunkIndex(centerY);
        int cz = ChunkFiles.ChunkIndex(centerZ);
        int ax = archive.Manifest.Origin.Cx + Math.Max(0, archive.Manifest.Size.X - 1) / 2;
        int ay = archive.Manifest.Origin.Cy + Math.Max(0, archive.Manifest.Size.Y - 1) / 2;
        int az = archive.Manifest.Origin.Cz + Math.Max(0, archive.Manifest.Size.Z - 1) / 2;
        return (cx - ax, cy - ay, cz - az);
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
                    return ToReport(result, prepared.Plan!.Files.Select(f => f.RelativePath));
                }
                finally
                {
                    runner.ProgressChanged -= onProgress;
                    runner.OperationCompleted -= onCompleted;
                }
            }
            case OperationType.Export:
            {
                BsBuildResult result;
                if (prepared.OutputStream is not null)
                {
                    using Stream stream = prepared.OutputStream;
                    result = BsBuildWriter.WriteToStream(prepared.ExportPlan!, stream, options);
                }
                else
                {
                    result = BsBuildWriter.Write(prepared.ExportPlan!, ExportFileName,
                        services.DataPaths, options);
                }
                return new OperationReportUi(
                    OperationTitle, result.Status, "Экспорт .bsbuild",
                    result.Files.Select(f => f.Path).ToList(), result.Warnings, result.Errors,
                    string.Empty, result.OpId);
            }
            case OperationType.Cut:
            {
                CutResult result = CutOperation.Run(worldPath, CurrentSpan, ExportFileName, EffectiveData,
                    services.DataPaths, options);
                IEnumerable<string> files = (result.Export?.Files.Select(f => f.Path)
                    ?? Enumerable.Empty<string>())
                    .Concat(result.Plan?.Replace?.Files.Select(f => f.RelativePath)
                    ?? Enumerable.Empty<string>());
                return new OperationReportUi(
                    OperationTitle, result.Status, "Вырезка в Air",
                    files.ToList(), result.Warnings, result.Errors,
                    result.BackupPath ?? string.Empty, result.OperationId ?? string.Empty);
            }
            case OperationType.Copy:
            {
                BsBuildCopyResult result = prepared.CopyPreview ?? BsBuildCopier.Run(
                    worldPath, CurrentSpan, targetWorldPath, 0, 0, 0, services.DataPaths, options);
                // Preview was dry-run: execute the real copy now.
                result = BsBuildCopier.Run(
                    worldPath, CurrentSpan, targetWorldPath, 0, 0, 0, services.DataPaths, options);
                IEnumerable<string> files = result.Plan?.Files.Select(f => f.RelativePath)
                    ?? result.Export?.Files.Select(f => f.Path)
                    ?? Enumerable.Empty<string>();
                return new OperationReportUi(
                    OperationTitle, result.Result?.Status ?? "error", "Копирование мира",
                    files.ToList(), result.Warnings, result.Errors,
                    result.Result?.BackupPath ?? string.Empty, result.Result?.OpId ?? result.TempArchivePath);
            }
            default:
                return new OperationReportUi(OperationTitle, "error", "Неизвестная операция",
                    Array.Empty<string>(), Array.Empty<string>(), new[] { "Неизвестная операция." }, string.Empty, string.Empty);
        }
    }

    private static OperationReportUi ToReport(OperationResult result, IEnumerable<string> files) =>
        new(result.OperationType.Length == 0 ? "Операция" : result.OperationType,
            result.Status,
            result.Status,
            files.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct().ToList(),
            result.Warnings,
            result.Errors.Concat(result.NotWritten).Distinct().ToList(),
            result.BackupPath,
            result.OpId);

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

        public static PreparedOperation Fail(OperationType type, string title, string error,
            IEnumerable<string>? warnings = null) =>
            new(type, title, null, null, null, null, null, error, 1, new[] { error },
                warnings?.ToArray() ?? Array.Empty<string>(), null);
    }
}
