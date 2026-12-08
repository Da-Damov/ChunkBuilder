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
/// Оба runtime (рельеф и скрипты) планируются и запускаются через PresetOperation.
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
    string planText = "Настройте пресет и диапазон — план появится здесь.";
    string statusText = "Готово.";
    int progressCurrent;
    int progressTotal;
    double progressPercent;
    string currentStep = "";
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
        services.Settings.SettingsChanged += _ =>
        {
            OnPropertyChanged(nameof(Threads));
            OnPropertyChanged(nameof(ThreadsText));
        };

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
            PresetOperation.EffectiveSeed(manifest, null),
            PresetOperation.EffectiveLight(manifest, null));
    }

    /// <summary>Перечитывает каталог пресетов: после операции или смены мира.</summary>
    public void Refresh()
    {
        Browser.Refresh();
        UpdateRunSummary();
    }

    // ---------------------------------------------------------------- потоки

    /// <summary>Из Settings.GenerationThreads: 0 = «Авто», иначе 1..8.</summary>
    public int Threads => services.Settings.GetCurrent().GenerationThreads;

    public string ThreadsText => Threads == 0
        ? "Потоков: Авто"
        : "Потоков: " + Threads.ToString(CultureInfo.InvariantCulture);

    public string ThreadsHint => Editor.IsScripts
        ? "Скрипты используют несколько потоков только при радиус=0 и состоянии «чанк»; иначе один поток. Результат не зависит от числа потоков."
        : "Рельеф параллелится по чанкам; результат не зависит от числа потоков.";

    // ---------------------------------------------------------------- план

    public bool CanBuildPlan => !IsBusy && HasWorld && Editor.HasManifest;
    public bool CanRun => CanBuildPlan && !Editor.HasErrors;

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

    public string ConflictHint => Editor.OverwriteExisting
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
            (PresetPlan? plan, _) = await BuildPresetPlanAsync(manifest, CancellationToken.None);
            if (plan != null)
                StatusText = plan.Ok ? "План готов." : "План содержит ошибки.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            StatusText = "Ошибка построения плана: " + exception.Message;
        }
    }

    /// <summary>Read-only план через PresetOperation: оба runtime, мягкий лимит только для рельефа.</summary>
    async Task<(PresetPlan? Plan, long? Limit)> BuildPresetPlanAsync(PresetManifest manifest, CancellationToken ct)
    {
        PresetEntry? entry = Editor.CurrentEntry;
        if (entry == null)
            return (null, null);

        long? limit = null;
        if (manifest.Runtime == PresetRuntime.Terrain)
        {
            (bool proceed, long? resolved) = await ResolveLimitAsync(home.CurrentSpan.Count, ct);
            if (!proceed)
            {
                StatusText = "План не построен: выбор лимита отменён.";
                return (null, null);
            }

            limit = resolved;
        }

        PresetPlan plan = await Task.Run(() => PresetOperation.BuildPlan(entry.FolderPath, manifest,
            home.CurrentSpan, home.WorldPath, Editor.OverwriteExisting, limit));
        LastPresetPlan = plan;
        PlanText = FormatPresetPlan(plan);
        return (plan, limit);
    }

    static string FormatPresetPlan(PresetPlan plan)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Пресет: " + plan.PresetId + " (" + (plan.Runtime == PresetRuntime.Terrain ? "рельеф" : "скрипты") + ")");
        if (plan.TerrainRequest is { } terrain)
            builder.AppendLine("Режим рельефа: " + ModeTitle(terrain.Mode));
        builder.AppendLine("Чанков в диапазоне: " + plan.TotalChunks.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Создать: " + plan.CreateChunks.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Перезаписать: " + plan.OverwriteChunks.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("Пропустить: " + plan.SkipChunks.ToString(CultureInfo.InvariantCulture));
        if (plan.Runtime == PresetRuntime.Terrain)
        {
            long processed = plan.CreateChunks + plan.OverwriteChunks + plan.SkipChunks;
            builder.AppendLine(plan.Limited
                ? $"Лимит: limited=true, limit={plan.Limit}, planned={plan.TotalChunks}, processed={processed}"
                : $"Лимит: limited=false, planned={plan.TotalChunks}, processed={processed}");
        }

        if (plan.CountsAreUpperBound)
            builder.AppendLine("Оценка: точное число затронутых чанков определяется при запуске (пробный прогон).");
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

    static string PlanSummary(PresetPlan plan)
        => "Пресет: " + plan.PresetId + "\n"
           + "Диапазон: " + plan.TotalChunks.ToString(CultureInfo.InvariantCulture) + " чанков.\n"
           + "Создать: " + plan.CreateChunks.ToString(CultureInfo.InvariantCulture)
           + ", перезаписать: " + plan.OverwriteChunks.ToString(CultureInfo.InvariantCulture)
           + ", пропустить: " + plan.SkipChunks.ToString(CultureInfo.InvariantCulture)
           + (plan.Limited
               ? "\nЛимит: обрабатываются первые " + plan.Limit.ToString(CultureInfo.InvariantCulture)
                 + " из " + plan.TotalChunks.ToString(CultureInfo.InvariantCulture) + "."
               : "")
           + (plan.CountsAreUpperBound
               ? "\nОценка: точное число затронутых чанков определяется при запуске."
               : "");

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
        PresetEntry? entry = Editor.CurrentEntry;
        if (manifest == null || entry == null)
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
            (PresetPlan? plan, long? limit) = await BuildPresetPlanAsync(manifest, ct);
            if (plan == null)
                return;
            if (!plan.Ok)
            {
                StatusText = "План содержит ошибки: операция не запущена.";
                return;
            }

            if (plan.CreateChunks + plan.OverwriteChunks == 0)
            {
                StatusText = "Нечего делать: все чанки диапазона уже существуют (skip).";
                return;
            }

            ScriptBackupMode backup = Editor.SelectedBackupOption?.Mode == PresetBackupMode.None
                ? ScriptBackupMode.None
                : ScriptBackupMode.Touched;
            if (manifest.Runtime == PresetRuntime.Scripts)
            {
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
            }

            bool confirmed = await ConfirmRunAsync(plan, manifest, ct);
            if (!confirmed)
            {
                StatusText = "Операция отменена пользователем.";
                return;
            }

            StartProgress(plan.TotalChunks);
            var options = new PresetRunOptions
            {
                PresetRoot = entry.FolderPath,
                Manifest = manifest,
                WorldPath = home.WorldPath,
                Span = home.CurrentSpan,
                // null = значения пресета: terrain.seed/sunLevel или manifest.seed/defaultLight.
                Seed = null,
                DefaultLight = null,
                Limit = limit,
                Threads = Threads,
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

    async Task<bool> ConfirmRunAsync(PresetPlan plan, PresetManifest manifest, CancellationToken ct)
    {
        string summary = PlanSummary(plan);
        if (manifest.Runtime == PresetRuntime.Terrain && manifest.Terrain?.Mode == GenerationMode.Beautiful)
        {
            return await dialogs.ConfirmAsync(
                "Красивый мир",
                "КРАСИВЫЙ МИР?\nГоры, реки, озёра, водопады, снег, руды + свет.\n"
                + "Существующие чанки не тронуты!\n\n" + summary,
                ct, "Сгенерировать");
        }

        return await dialogs.ConfirmAsync(
            "Запуск пресета",
            "Сгенерировать чанки?\n\n" + summary,
            ct, "Запустить", danger: plan.OverwriteChunks > 0);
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
        PresetEntry? entry = Editor.CurrentEntry;
        if (manifest == null || entry == null)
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
            long? limit = null;
            if (manifest.Runtime == PresetRuntime.Terrain)
            {
                (bool proceed, long? resolved) = await ResolveLimitAsync(home.CurrentSpan.Count, ct);
                if (!proceed)
                    return;
                limit = resolved;
            }

            OperationResult result = await Task.Run(() => PresetOperation.Run(new PresetRunOptions
            {
                PresetRoot = entry.FolderPath,
                Manifest = manifest,
                WorldPath = home.WorldPath,
                Span = home.CurrentSpan,
                Seed = null,
                DefaultLight = null,
                Limit = limit,
                Threads = Threads,
                OverwriteExisting = Editor.OverwriteExisting,
                Backup = ScriptBackupMode.None,
                CancellationToken = ct,
                DryRun = true,
                DataPaths = services.DataPaths
            }), ct);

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
            if (manifest == null)
                return "Пресет не выбран.";
            int seed = PresetOperation.EffectiveSeed(manifest, null);
            int light = PresetOperation.EffectiveLight(manifest, null);
            return "Пресет: " + manifest.Name + " (" + (Editor.IsTerrain ? "рельеф" : "скрипты") + ")\n"
                + "Диапазон: " + CurrentSpan.Count.ToString(CultureInfo.InvariantCulture) + " чанков.\n"
                + "Seed: " + seed.ToString(CultureInfo.InvariantCulture)
                + ", свет: " + light.ToString(CultureInfo.InvariantCulture)
                + ", перезапись: " + (Editor.OverwriteExisting ? "да" : "нет") + ".";
        }
    }

    void UpdateRunSummary()
    {
        OnPropertyChanged(nameof(RunSummary));
        OnPropertyChanged(nameof(ConflictHint));
        OnPropertyChanged(nameof(ChunkCountText));
        OnPropertyChanged(nameof(Threads));
        OnPropertyChanged(nameof(ThreadsText));
        OnPropertyChanged(nameof(ThreadsHint));
    }

    void NotifyRunState()
    {
        OnPropertyChanged(nameof(CanBuildPlan));
        OnPropertyChanged(nameof(CanRun));
        ((AsyncRelayCommand)BuildPlanCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)ExactPlanCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)RunCommand).NotifyCanExecuteChanged();
        ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
    }

    public AsyncRelayCommand BuildPlanCommand { get; }
    public AsyncRelayCommand ExactPlanCommand { get; }
    public AsyncRelayCommand RunCommand { get; }
    public ICommand CancelCommand { get; }
}
