using System.Globalization;
using System.Text;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Раздел «Генерация»: мир, браузер пресетов, редактор пресета, превью с настраиваемой областью,
/// план и запуск. UI не читает и не пишет .chunk, preset.json, .cubic и .bsbuild сам и не
/// исполняет скрипты: всё идёт через сервисы ChunkBuilder.Core/Scripting и OperationRunner.
/// </summary>
public sealed class GenerationViewModel : ViewModelBase, IChunkRangeEditor
{
    readonly HomeViewModel home;
    readonly AppServices services;
    readonly IDialogService dialogs;

    CancellationTokenSource? runCts;
    long limitDecisionPlanned = -1;
    LimitChoice? limitDecision;

    bool isBusy;
    bool rebuildExisting;
    string planText = "Настройте пресет и диапазон — план появится здесь.";
    string statusText = "Готово.";
    int progressCurrent;
    int progressTotal;
    double progressPercent;
    string currentStep = "";
    GeneratePlan? lastTerrainPlan;
    GenerationRequest? lastTerrainRequest;
    PresetPlan? lastPresetPlan;
    OperationReportUi? lastReport;

    public GenerationViewModel(HomeViewModel home, AppServices services, IDialogService dialogs)
    {
        this.home = home ?? throw new ArgumentNullException(nameof(home));
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        Editor = new PresetEditorViewModel(services, dialogs);
        Preview = new ScriptPreviewViewModel(BuildPreviewRequest, services.UiPreferences);
        Browser = new PresetBrowserViewModel(services, dialogs);

        BuildPlanCommand = new AsyncRelayCommand(BuildPlanAsync, () => CanBuildPlan);
        ExactPlanCommand = new AsyncRelayCommand(ExactPlanAsync, () => CanBuildPlan);
        RunCommand = new AsyncRelayCommand(RunAsync, () => CanRun);
        RebuildWithLightCommand = new AsyncRelayCommand(RebuildWithLightAsync, () => CanRun && Editor.IsTerrain);
        CancelCommand = new RelayCommand(() => runCts?.Cancel(), () => IsBusy);

        Browser.SelectionChanged += OnPresetSelected;
        Browser.OpenFolderRequested += path => OpenFolderRequested?.Invoke(path);
        Editor.ManifestChanged += OnEditorChanged;
        Editor.DraftSaved += _ => Browser.RefreshDraft();
        Editor.PresetListChanged += folder =>
        {
            Browser.Refresh();
            if (folder != null)
                Browser.SelectPreset(folder);
            UpdateRunSummary();
        };
        home.PropertyChanged += OnHomePropertyChanged;

        if (Browser.SelectedEntry != null)
            Editor.Load(Browser.SelectedEntry);
        UpdateRunSummary();
    }

    // ---------------------------------------------------------------- подразделы

    public PresetBrowserViewModel Browser { get; }
    public PresetEditorViewModel Editor { get; }
    public ScriptPreviewViewModel Preview { get; }

    /// <summary>Пользователь закончил операцию: оболочка обновляет контейнеры и списки.</summary>
    public event Action? OperationCompleted;

    /// <summary>Открыть папку пресета в файловом менеджере (десктоп).</summary>
    public event Action<string>? OpenFolderRequested;

    void OnPresetSelected(PresetEntry? entry)
    {
        Editor.Load(entry);
        Preview.RefreshArea();
        Preview.SchedulePreview();
        ResetLimitDecision();
        UpdateRunSummary();
        NotifyRunState();
    }

    void OnEditorChanged()
    {
        Preview.RefreshArea();
        Preview.SchedulePreview();
        ResetLimitDecision();
        UpdateRunSummary();
        NotifyRunState();
    }

    // ---------------------------------------------------------------- мир и диапазон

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

    public bool HasWorld => home.HasWorld;
    public string ChunkCountText => home.ChunkCountText;
    public ChunkSpan CurrentSpan => home.CurrentSpan;
    public ICommand OpenWorldPickerCommand => home.OpenWorldPickerCommand;

    public string FromXText { get => home.FromXText; set => home.FromXText = value; }
    public string FromYText { get => home.FromYText; set => home.FromYText = value; }
    public string FromZText { get => home.FromZText; set => home.FromZText = value; }
    public string ToXText { get => home.ToXText; set => home.ToXText = value; }
    public string ToYText { get => home.ToYText; set => home.ToYText = value; }
    public string ToZText { get => home.ToZText; set => home.ToZText = value; }

    void OnHomePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null)
            return;

        OnPropertyChanged(args.PropertyName);

        if (args.PropertyName is nameof(HomeViewModel.WorldPath))
        {
            OnPropertyChanged(nameof(HasWorld));
            OnPropertyChanged(nameof(WorldName));
            Preview.RefreshArea();
            Preview.SchedulePreview();
            ResetLimitDecision();
            UpdateRunSummary();
            NotifyRunState();
        }

        if (args.PropertyName is nameof(HomeViewModel.FromX) or nameof(HomeViewModel.FromY) or nameof(HomeViewModel.FromZ)
            or nameof(HomeViewModel.ToX) or nameof(HomeViewModel.ToY) or nameof(HomeViewModel.ToZ)
            or nameof(HomeViewModel.ToIsEmpty))
        {
            OnPropertyChanged(nameof(ChunkCountText));
            Preview.RefreshArea();
            Preview.SchedulePreview();
            ResetLimitDecision();
            UpdateRunSummary();
            NotifyRunState();
        }
    }

    /// <summary>Останавливает фоновый пересчёт превью (например, при закрытии теста).</summary>
    public void CancelPendingPreview() => Preview.Cancel();

    /// <summary>Запрос превью из текущего пресета и диапазона; null - превью недоступно.</summary>
    PreviewRequest? BuildPreviewRequest()
    {
        if (!HasWorld)
            return null;
        PresetManifest? manifest = Editor.Manifest;
        PresetEntry? entry = Editor.CurrentEntry;
        if (manifest == null || entry == null)
            return null;
        return new PreviewRequest(entry.FolderPath, manifest, home.CurrentSpan,
            Editor.Seed, Editor.DefaultLight);
    }

    /// <summary>Перечитывает каталог пресетов: после операции или смены мира.</summary>
    public void Refresh()
    {
        Browser.Refresh();
        UpdateRunSummary();
    }

    // ---------------------------------------------------------------- план

    public bool CanBuildPlan => !IsBusy && HasWorld && Editor.HasManifest;
    public bool CanRun => CanBuildPlan && !Editor.HasErrors;

    public GeneratePlan? LastTerrainPlan
    {
        get => lastTerrainPlan;
        private set => SetProperty(ref lastTerrainPlan, value);
    }

    public GenerationRequest? LastTerrainRequest
    {
        get => lastTerrainRequest;
        private set => SetProperty(ref lastTerrainRequest, value);
    }

    public PresetPlan? LastPresetPlan
    {
        get => lastPresetPlan;
        private set => SetProperty(ref lastPresetPlan, value);
    }

    public OperationReportUi? LastReport
    {
        get => lastReport;
        private set => SetProperty(ref lastReport, value);
    }

    public string PlanText
    {
        get => planText;
        private set => SetProperty(ref planText, value);
    }

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public bool RebuildExisting
    {
        get => rebuildExisting;
        set
        {
            if (SetProperty(ref rebuildExisting, value))
            {
                ResetLimitDecision();
                UpdateRunSummary();
                OnPropertyChanged(nameof(ConflictHint));
            }
        }
    }

    public bool ShowTerrainRunOptions => Editor.IsTerrain;

    public string ConflictHint => RebuildExisting
        ? "Пересоздание: существующие чанки будут удалены и созданы заново (постройки уничтожаются)."
        : Editor.OverwriteExisting
            ? "Перезапись: существующие чанки будут заменены новыми."
            : "По умолчанию существующие чанки пропускаются (skip).";

    void ResetLimitDecision()
    {
        limitDecisionPlanned = -1;
        limitDecision = null;
    }

    async Task<(bool Proceed, long? Limit)> ResolveLimitAsync(long planned, CancellationToken ct)
    {
        if (planned <= ChunkSpan.MaxChunks)
            return (true, null);

        LimitChoice? choice;
        if (limitDecisionPlanned == planned && limitDecision is { } cached)
        {
            choice = cached;
        }
        else
        {
            choice = await dialogs.ConfirmLimitAsync(planned, ChunkSpan.MaxChunks, ct);
            if (choice is null)
                return (false, null);
            limitDecisionPlanned = planned;
            limitDecision = choice;
        }

        return (true, choice == LimitChoice.Limit ? ChunkSpan.MaxChunks : null);
    }

    public async Task BuildPlanAsync()
    {
        if (!HasWorld)
        {
            StatusText = "Выберите папку мира.";
            return;
        }

        PresetManifest? manifest = Editor.Manifest;
        if (manifest == null)
        {
            StatusText = "Выберите пресет.";
            return;
        }

        try
        {
            StatusText = "Построение плана…";
            if (Editor.IsTerrain)
                await BuildTerrainPlanAsync(CancellationToken.None, RebuildExisting);
            else
                await BuildScriptPlanAsync(manifest, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            StatusText = "Ошибка построения плана: " + exception.Message;
        }
    }

    async Task<GeneratePlan?> BuildTerrainPlanAsync(CancellationToken ct, bool rebuild = false)
    {
        GenerationRequest request = BuildTerrainRequest(rebuild);
        (bool proceed, long? limit) = await ResolveLimitAsync(request.Span.Count, ct);
        if (!proceed)
        {
            StatusText = "План не построен: выбор лимита отменён.";
            return null;
        }

        GeneratePlan plan = await Task.Run(() => GenerateOperation.BuildPlan(home.WorldPath, request, limit));
        LastTerrainRequest = request;
        LastTerrainPlan = plan;
        LastPresetPlan = null;
        PlanText = FormatGeneratePlan(plan);
        StatusText = plan.Ok ? "План готов." : "План содержит ошибки.";
        return plan;
    }

    async Task<PresetPlan?> BuildScriptPlanAsync(PresetManifest manifest, CancellationToken ct)
    {
        PresetEntry? entry = Editor.CurrentEntry;
        if (entry == null)
            return null;
        PresetPlan plan = await Task.Run(() => PresetOperation.BuildPlan(entry.FolderPath, manifest,
            home.CurrentSpan, home.WorldPath, Editor.OverwriteExisting));
        LastPresetPlan = plan;
        LastTerrainPlan = null;
        LastTerrainRequest = null;
        PlanText = FormatPresetPlan(plan);
        StatusText = plan.Ok ? "План готов." : "План содержит ошибки.";
        return plan;
    }

    static string FormatPresetPlan(PresetPlan plan)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Пресет: " + plan.PresetId + " (" + (plan.Runtime == PresetRuntime.Terrain ? "рельеф" : "скрипты") + ")");
        builder.AppendLine("Чанков в диапазоне: " + plan.TotalChunks.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Создать: " + plan.CreateChunks.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Перезаписать: " + plan.OverwriteChunks.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Пропустить: " + plan.SkipChunks.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Слоёв: " + plan.Layers.Count.ToString(CultureInfo.InvariantCulture)
            + ", экземпляров: " + plan.Instances.Count.ToString(CultureInfo.InvariantCulture));
        if (plan.Layers.Count > 0)
            builder.AppendLine("Слои: " + string.Join(", ", plan.Layers));
        AppendDiagnostics(builder, plan.Diagnostics);
        return builder.ToString().TrimEnd();
    }

    static void AppendDiagnostics(StringBuilder builder, IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        if (diagnostics.Count == 0)
            return;
        builder.AppendLine("Диагностика:");
        foreach (PresetDiagnostic diagnostic in diagnostics)
            builder.AppendLine("• " + diagnostic);
    }

    public static string FormatGeneratePlan(GeneratePlan plan)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Режим: " + ModeTitle(plan.Request.Mode));
        builder.AppendLine("Чанков в диапазоне: " + plan.Planned.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("К обработке: " + plan.Processed.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine(plan.Limited
            ? $"Лимит: limited=true, limit={plan.Limit}, planned={plan.Planned}, processed={plan.Processed}"
            : $"Лимит: limited=false, planned={plan.Planned}, processed={plan.Processed}");
        builder.AppendLine("Создать: " + plan.Create.Count.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Перезаписать: " + plan.Overwrite.Count.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Удалить: " + plan.Delete.Count.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Пропустить: " + plan.Skip.Count.ToString(CultureInfo.InvariantCulture));
        AppendList(builder, "Предупреждения", plan.Warnings);
        AppendList(builder, "Ошибки", plan.Errors);
        return builder.ToString().TrimEnd();
    }

    static void AppendList(StringBuilder builder, string title, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
            return;
        builder.AppendLine(title + ":");
        foreach (string item in items)
            builder.AppendLine("• " + item);
    }

    static string ModeTitle(GenerationMode mode) => mode switch
    {
        GenerationMode.Fields => "Поля",
        GenerationMode.Beautiful => "Красивый мир",
        _ => "Рельеф"
    };

    static string PlanSummary(GeneratePlan plan)
        => $"Чанков: {plan.Planned}, к обработке: {plan.Processed}\n"
           + $"Создать: {plan.Create.Count}, перезаписать: {plan.Overwrite.Count}, "
           + $"удалить: {plan.Delete.Count}, пропустить: {plan.Skip.Count}"
           + (plan.Limited
               ? $"\nЛимит: обрабатываются первые {plan.Processed} из {plan.Planned} (limit={plan.Limit})."
               : string.Empty);

    /// <summary>Запрос terrain-пресета из формы редактора; семантика старого UI сохранена.</summary>
    public GenerationRequest BuildTerrainRequest(bool rebuild)
    {
        TerrainPresetSettings source = Editor.Manifest?.Terrain ?? new TerrainPresetSettings();
        bool overwrite = rebuild || Editor.OverwriteExisting;
        var normalized = new TerrainPresetSettings
        {
            Mode = source.Mode,
            Seed = source.Seed,
            BaseHeight = source.BaseHeight,
            Amplitude = source.Amplitude,
            Frequency = source.Frequency,
            FadeWidth = source.FadeWidth,
            // В «Красивом мире» плоской высоты нет (как в старом UI), в «Полях» нет водопадов.
            FlatHeight = source.Mode == GenerationMode.Beautiful ? 0 : source.FlatHeight,
            WaterLevel = source.WaterLevel,
            RiverDepth = source.RiverDepth,
            CoalPercent = source.CoalPercent,
            IronPercent = source.IronPercent,
            GoldPercent = source.GoldPercent,
            Waterfalls = source.Mode != GenerationMode.Fields && source.Waterfalls,
            SunLevel = source.SunLevel
        };
        return normalized.ToRequest(home.CurrentSpan, Editor.Seed, Editor.DefaultLight, overwrite, rebuild);
    }

    // ---------------------------------------------------------------- выполнение

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
                return;
            NotifyRunState();
        }
    }

    public int ProgressCurrent
    {
        get => progressCurrent;
        private set
        {
            if (SetProperty(ref progressCurrent, value))
                OnPropertyChanged(nameof(ProgressCount));
        }
    }

    public int ProgressTotal
    {
        get => progressTotal;
        private set
        {
            if (SetProperty(ref progressTotal, value))
                OnPropertyChanged(nameof(ProgressCount));
        }
    }

    public double ProgressPercent
    {
        get => progressPercent;
        private set => SetProperty(ref progressPercent, value);
    }

    public string ProgressCount =>
        "Чанк " + ProgressCurrent.ToString(CultureInfo.InvariantCulture)
        + " из " + ProgressTotal.ToString(CultureInfo.InvariantCulture);

    public string CurrentStep
    {
        get => currentStep;
        private set => SetProperty(ref currentStep, value);
    }

    public async Task RunAsync()
    {
        if (!HasWorld || IsBusy)
            return;
        PresetManifest? manifest = Editor.Manifest;
        if (manifest == null)
        {
            StatusText = "Выберите пресет.";
            return;
        }

        runCts?.Dispose();
        runCts = new CancellationTokenSource();
        CancellationToken ct = runCts.Token;
        try
        {
            IsBusy = true;
            if (Editor.IsTerrain)
                await RunTerrainAsync(manifest, ct);
            else
                await RunScriptsAsync(manifest, ct);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Операция отменена.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            StatusText = "Ошибка: " + exception.Message;
        }
        finally
        {
            IsBusy = false;
            runCts?.Dispose();
            runCts = null;
        }
    }

    async Task RunTerrainAsync(PresetManifest manifest, CancellationToken ct)
    {
        GeneratePlan? plan = await BuildTerrainPlanAsync(ct, RebuildExisting);
        if (plan == null)
            return;
        if (!plan.Ok)
        {
            StatusText = "План содержит ошибки: операция не запущена.";
            return;
        }

        if (plan.Create.Count == 0 && plan.Overwrite.Count == 0 && plan.Delete.Count == 0)
        {
            StatusText = "Нечего делать: все чанки диапазона уже существуют (skip).";
            return;
        }

        GenerationRequest request = LastTerrainRequest!;
        bool confirmed = await ConfirmTerrainAsync(plan, request, ct);
        if (!confirmed)
        {
            StatusText = "Операция отменена пользователем.";
            return;
        }

        int total = plan.Create.Count + plan.Overwrite.Count + plan.Delete.Count;
        StartProgress(Math.Max(1, total));
        OperationPlan operation = GenerateOperation.BuildOperation(home.WorldPath, request, plan);
        var progress = new Progress<OperationProgress>(ReportOperationProgress);
        OperationResult result = await Task.Run(() => services.Runner.Run(operation, new OperationOptions
        {
            CancellationToken = ct,
            Progress = progress,
            ContinueOnError = true
        }), ct);

        LastReport = BuildGenerateReport(plan, result);
        StatusText = "Генерация: " + result.Status;
        FinishProgress();
        OperationCompleted?.Invoke();
        await dialogs.ShowReportAsync(LastReport, CancellationToken.None);
    }

    async Task<bool> ConfirmTerrainAsync(GeneratePlan plan, GenerationRequest request, CancellationToken ct)
    {
        string summary = PlanSummary(plan);
        if (request.Mode == GenerationMode.Beautiful)
        {
            bool beautiful = await dialogs.ConfirmAsync(
                "Красивый мир",
                "КРАСИВЫЙ МИР?\nГоры, реки, озёра, водопады, снег, руды + свет.\n"
                + "Существующие чанки не тронуты!\n\n" + summary,
                ct, "Сгенерировать");
            if (!beautiful)
                return false;
        }

        if (RebuildExisting || request.DeleteExisting)
        {
            return await dialogs.ConfirmAsync(
                "Пересоздание",
                "⚠️ ПЕРЕСОЗДАТЬ?\nВсе постройки в диапазоне будут УНИЧТОЖЕНЫ!\n\n" + summary,
                ct, "Пересоздать", danger: true);
        }

        if (request.Mode != GenerationMode.Beautiful)
        {
            return await dialogs.ConfirmAsync(
                "Генерация",
                "Сгенерировать чанки?\n\n" + summary,
                ct, "Сгенерировать", danger: plan.Overwrite.Count > 0);
        }

        return true;
    }

    async Task RunScriptsAsync(PresetManifest manifest, CancellationToken ct)
    {
        PresetEntry? entry = Editor.CurrentEntry;
        if (entry == null)
        {
            StatusText = "Выберите пресет.";
            return;
        }

        PresetPlan? plan = await BuildScriptPlanAsync(manifest, ct);
        if (plan == null)
            return;
        if (!plan.Ok)
        {
            StatusText = "План содержит ошибки: операция не запущена.";
            return;
        }

        ScriptBackupMode backup = Editor.SelectedBackupOption?.Mode == PresetBackupMode.None
            ? ScriptBackupMode.None
            : ScriptBackupMode.Touched;
        int threshold = services.Settings.GetCurrent().ScriptChunkWarningThreshold;
        if (threshold > 0 && plan.TotalChunks > threshold)
        {
            ScriptBackupMode? choice = await dialogs.ConfirmScriptBackupAsync(plan.TotalChunks, threshold, ct);
            if (choice is null)
            {
                StatusText = "Операция отменена.";
                return;
            }

            backup = choice.Value;
        }

        string summary = "Пресет: " + manifest.Name + "\n"
            + "Диапазон: " + plan.TotalChunks.ToString(CultureInfo.InvariantCulture) + " чанков.\n"
            + "Создать: " + plan.CreateChunks.ToString(CultureInfo.InvariantCulture)
            + ", перезаписать: " + plan.OverwriteChunks.ToString(CultureInfo.InvariantCulture)
            + ", пропустить: " + plan.SkipChunks.ToString(CultureInfo.InvariantCulture) + ".\n"
            + "Seed: " + Editor.Seed.ToString(CultureInfo.InvariantCulture)
            + ", свет: " + Editor.DefaultLight.ToString(CultureInfo.InvariantCulture)
            + ", бэкап: " + (backup == ScriptBackupMode.Touched ? "затронутые файлы" : "без бэкапа") + ".";
        bool confirmed = await dialogs.ConfirmAsync("Запуск пресета", summary, ct, "Запустить",
            danger: Editor.OverwriteExisting);
        if (!confirmed)
        {
            StatusText = "Операция отменена пользователем.";
            return;
        }

        StartProgress(plan.TotalChunks);
        var options = new PresetRunOptions
        {
            PresetRoot = Editor.CurrentEntry!.FolderPath,
            Manifest = manifest,
            WorldPath = home.WorldPath,
            Span = home.CurrentSpan,
            Seed = Editor.Seed,
            DefaultLight = Editor.DefaultLight,
            OverwriteExisting = Editor.OverwriteExisting,
            Backup = backup,
            CancellationToken = ct,
            Progress = new Progress<ScriptProgress>(ReportScriptProgress),
            DryRun = false,
            DataPaths = services.DataPaths
        };

        OperationResult result = await Task.Run(() => PresetOperation.Run(options), ct);
        LastReport = BuildPresetReport(plan, result);
        StatusText = "Пресет: " + result.Status;
        FinishProgress();
        OperationCompleted?.Invoke();
        await dialogs.ShowReportAsync(LastReport, CancellationToken.None);
    }

    /// <summary>Пробный прогон без записи: точный план по всему диапазону.</summary>
    public async Task ExactPlanAsync()
    {
        if (!HasWorld || IsBusy)
        {
            StatusText = HasWorld ? "Дождитесь окончания операции." : "Выберите папку мира.";
            return;
        }

        PresetManifest? manifest = Editor.Manifest;
        if (manifest == null)
        {
            StatusText = "Выберите пресет.";
            return;
        }

        bool confirmed = await dialogs.ConfirmAsync(
            "Точный план",
            "Пробный прогон по всему диапазону без записи. Для больших диапазонов это может занять много времени. Продолжить?",
            CancellationToken.None, "Рассчитать");
        if (!confirmed)
            return;

        runCts?.Dispose();
        runCts = new CancellationTokenSource();
        CancellationToken ct = runCts.Token;
        try
        {
            IsBusy = true;
            StatusText = "Точный план: пробный прогон…";
            OperationResult result;
            if (Editor.IsTerrain)
            {
                GenerationRequest request = BuildTerrainRequest(RebuildExisting);
                (bool proceed, long? limit) = await ResolveLimitAsync(request.Span.Count, ct);
                if (!proceed)
                    return;
                GeneratePlan plan = await Task.Run(() => GenerateOperation.BuildPlan(home.WorldPath, request, limit), ct);
                LastTerrainRequest = request;
                LastTerrainPlan = plan;
                OperationPlan operation = GenerateOperation.BuildOperation(home.WorldPath, request, plan);
                result = await Task.Run(() => services.Runner.Run(operation, new OperationOptions
                {
                    DryRun = true,
                    CancellationToken = ct,
                    ContinueOnError = true
                }), ct);
            }
            else
            {
                result = await Task.Run(() => PresetOperation.Run(new PresetRunOptions
                {
                    PresetRoot = Editor.CurrentEntry!.FolderPath,
                    Manifest = manifest,
                    WorldPath = home.WorldPath,
                    Span = home.CurrentSpan,
                    Seed = Editor.Seed,
                    DefaultLight = Editor.DefaultLight,
                    OverwriteExisting = Editor.OverwriteExisting,
                    Backup = Editor.SelectedBackupOption?.Mode == PresetBackupMode.None
                        ? ScriptBackupMode.None
                        : ScriptBackupMode.Touched,
                    CancellationToken = ct,
                    DryRun = true,
                    DataPaths = services.DataPaths
                }), ct);
            }

            var builder = new StringBuilder();
            builder.AppendLine("Точный план (пробный прогон, без записи):");
            builder.AppendLine("Статус: " + result.Status);
            builder.AppendLine("Записано: " + result.Written.ToString(CultureInfo.InvariantCulture)
                + ", удалено: " + result.Deleted.ToString(CultureInfo.InvariantCulture)
                + ", ошибок: " + result.Failed.ToString(CultureInfo.InvariantCulture)
                + ", отменено: " + result.Cancelled.ToString(CultureInfo.InvariantCulture));
            AppendList(builder, "Предупреждения", result.Warnings);
            AppendList(builder, "Ошибки", result.Errors);
            PlanText = builder.ToString().TrimEnd();
            StatusText = "Точный план готов: " + result.Status;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Операция отменена.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            StatusText = "Ошибка точного плана: " + exception.Message;
        }
        finally
        {
            IsBusy = false;
            runCts?.Dispose();
            runCts = null;
        }
    }

    public async Task RebuildWithLightAsync()
    {
        Editor.TerrainMode = GenerationMode.Terrain;
        RebuildExisting = true;
        await RunAsync();
    }

    OperationReportUi BuildGenerateReport(GeneratePlan plan, OperationResult result)
    {
        var warnings = new List<string>(result.Warnings)
        {
            plan.Limited
                ? $"Лимит: limited=true, limit={plan.Limit}, planned={plan.Planned}, processed={plan.Processed}"
                : $"Лимит: limited=false, planned={plan.Planned}, processed={plan.Processed}"
        };
        var files = plan.Create.Concat(plan.Overwrite).Concat(plan.Delete).ToList();
        string description =
            $"Создано: {plan.Create.Count}, перезаписано: {plan.Overwrite.Count}, "
            + $"удалено: {plan.Delete.Count}, пропущено: {plan.Skip.Count}. "
            + $"Записано: {result.Written}, удалено: {result.Deleted}, "
            + $"ошибок: {result.Failed}, отменено: {result.Cancelled}.";
        return new OperationReportUi("Генерация", result.Status, description, files,
            warnings, result.Errors, result.BackupPath, result.OpId);
    }

    OperationReportUi BuildPresetReport(PresetPlan plan, OperationResult result)
    {
        var warnings = new List<string>(result.Warnings)
        {
            "Диапазон: " + plan.TotalChunks.ToString(CultureInfo.InvariantCulture) + " чанков."
        };
        string description =
            "Записано: " + result.Written.ToString(CultureInfo.InvariantCulture)
            + ", удалено: " + result.Deleted.ToString(CultureInfo.InvariantCulture)
            + ", ошибок: " + result.Failed.ToString(CultureInfo.InvariantCulture)
            + ", отменено: " + result.Cancelled.ToString(CultureInfo.InvariantCulture) + ".";
        return new OperationReportUi("Пресет", result.Status, description, result.NotWritten,
            warnings, result.Errors, result.BackupPath, result.OpId);
    }

    void StartProgress(long total)
    {
        ProgressTotal = (int)Math.Max(1, Math.Min(int.MaxValue, total));
        ProgressCurrent = 0;
        ProgressPercent = 0;
        CurrentStep = "";
    }

    void ReportOperationProgress(OperationProgress progress)
    {
        void Apply()
        {
            int total = Math.Max(1, progress.TotalFiles);
            ProgressTotal = total;
            ProgressCurrent = progress.DoneFiles;
            ProgressPercent = Math.Clamp(100d * progress.DoneFiles / total, 0, 100);
            CurrentStep = progress.CurrentFile;
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }

    void ReportScriptProgress(ScriptProgress progress)
    {
        void Apply()
        {
            int total = progress.TotalChunks > 0 ? progress.TotalChunks : ProgressTotal;
            ProgressTotal = Math.Max(1, total);
            ProgressCurrent = Math.Clamp(progress.DoneChunks, 0, ProgressTotal);
            ProgressPercent = Math.Clamp(100d * ProgressCurrent / ProgressTotal, 0, 100);
            CurrentStep = string.IsNullOrEmpty(progress.CurrentInstance)
                ? "Слой: " + progress.CurrentLayer
                : "Слой: " + progress.CurrentLayer + " · " + progress.CurrentInstance;
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }

    void FinishProgress()
    {
        ProgressCurrent = ProgressTotal;
        ProgressPercent = 100;
        CurrentStep = "";
    }

    // ---------------------------------------------------------------- сводка и команды

    public string RunSummary
    {
        get
        {
            PresetManifest? manifest = Editor.Manifest;
            string preset = manifest == null ? "не выбран" : manifest.Name;
            string runtime = Editor.IsTerrain ? "рельеф" : "скрипты";
            return "Пресет: " + preset + " (" + runtime + ")\n"
                + "Диапазон: " + CurrentSpan.Count.ToString(CultureInfo.InvariantCulture) + " чанков.\n"
                + "Seed: " + Editor.Seed.ToString(CultureInfo.InvariantCulture)
                + ", свет: " + Editor.DefaultLight.ToString(CultureInfo.InvariantCulture)
                + ", перезапись: " + (Editor.OverwriteExisting ? "да" : "нет")
                + (RebuildExisting ? ", пересоздание: да" : "") + ".";
        }
    }

    void UpdateRunSummary()
    {
        OnPropertyChanged(nameof(RunSummary));
        OnPropertyChanged(nameof(ConflictHint));
        OnPropertyChanged(nameof(ShowTerrainRunOptions));
        OnPropertyChanged(nameof(ChunkCountText));
    }

    void NotifyRunState()
    {
        OnPropertyChanged(nameof(CanBuildPlan));
        OnPropertyChanged(nameof(CanRun));
        ((AsyncRelayCommand)BuildPlanCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)ExactPlanCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)RunCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)RebuildWithLightCommand).NotifyCanExecuteChanged();
        ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
    }

    public AsyncRelayCommand BuildPlanCommand { get; }
    public AsyncRelayCommand ExactPlanCommand { get; }
    public AsyncRelayCommand RunCommand { get; }
    public AsyncRelayCommand RebuildWithLightCommand { get; }
    public ICommand CancelCommand { get; }
}
