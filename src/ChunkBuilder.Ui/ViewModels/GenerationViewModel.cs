using System.Globalization;
using System.Text;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Раздел «Генерация»: режимы рельефа, параметры и пресеты из Core, превью по heightmap,
/// план до записи и запуск через общий runner. UI не читает и не пишет .chunk сам,
/// не повторяет формулы рельефа и освещения.
/// </summary>
public sealed class GenerationViewModel : ViewModelBase, IChunkRangeEditor
{
    private readonly HomeViewModel home;
    private readonly AppServices services;
    private readonly IDialogService dialogs;
    private readonly GenerationRequest defaults = new();

    private CancellationTokenSource? previewCts;
    private CancellationTokenSource? runCts;
    private int previewVersion;
    private bool initialized;
    private long limitDecisionPlanned = -1;
    private LimitChoice? limitDecision;

    private GenerationMode selectedMode = GenerationMode.Terrain;
    private GenerationPreset? selectedPreset;
    private int seed;
    private int baseHeight;
    private int amplitude;
    private decimal frequency;
    private int fadeWidth;
    private int flatHeight;
    private int waterLevel;
    private int riverDepth;
    private int coalPercent;
    private int ironPercent;
    private int goldPercent;
    private bool waterfalls;
    private int sunLevel;
    private bool overwriteExisting;
    private bool rebuildExisting;
    private bool autoPreview = true;
    private bool preview3D;
    private bool isPreviewBusy;
    private Heightmap? previewMap;
    private string previewStatus = "Превью не рассчитано.";
    private bool isBusy;
    private bool showScripts;
    private string statusText = "Готово.";
    private string planText = "Настройте параметры и диапазон — план появится здесь.";
    private int progressCurrent;
    private int progressTotal;
    private double progressPercent;
    private GeneratePlan? lastPlan;
    private RelightPlan? lastRelightPlan;
    private GenerationRequest? lastRequest;
    private OperationReportUi? lastReport;

    public GenerationViewModel(HomeViewModel home, AppServices services, IDialogService dialogs)
    {
        this.home = home;
        this.services = services;
        this.dialogs = dialogs;
        Scripts = new ScriptsViewModel(home, services, dialogs);

        ApplyPresetValues(GenerationPresets.DefaultFor(GenerationMode.Terrain));
        selectedPreset = GenerationPresets.DefaultFor(GenerationMode.Terrain);
        seed = defaults.Seed;
        sunLevel = defaults.SunLevel;
        waterfalls = defaults.Waterfalls;

        SelectModeCommand = new RelayCommand<GenerationMode?>(mode =>
        {
            if (mode is GenerationMode value)
                SelectedMode = value;
        });
        SelectPresetCommand = new RelayCommand<GenerationPreset?>(preset =>
        {
            if (preset is not null)
                SelectedPreset = preset;
        });
        BuildPlanCommand = new AsyncRelayCommand(BuildPlanAsync, () => CanBuildPlan);
        BuildRelightPlanCommand = new AsyncRelayCommand(BuildRelightPlanAsync, () => CanBuildPlan);
        RunCommand = new AsyncRelayCommand(RunAsync, () => CanRun);
        RebuildWithLightCommand = new AsyncRelayCommand(RebuildWithLightAsync, () => CanRun);
        RelightCommand = new AsyncRelayCommand(RelightAsync, () => CanRun);
        CancelCommand = new RelayCommand(() => runCts?.Cancel(), () => IsBusy);
        RefreshPreviewCommand = new RelayCommand(() => SchedulePreview(immediate: true));
        Show2DCommand = new RelayCommand(() => Preview3D = false);
        Show3DCommand = new RelayCommand(() => Preview3D = true);
        ShowGeneratorCommand = new RelayCommand(() => ShowScripts = false);
        ShowScriptsCommand = new RelayCommand(() => ShowScripts = true);

        home.PropertyChanged += OnHomePropertyChanged;
        initialized = true;
    }

    #region Режимы и параметры

    /// <summary>Подраздел «Скрипты» внутри «Генерации».</summary>
    public ScriptsViewModel Scripts { get; }

    public bool ShowScripts
    {
        get => showScripts;
        set => SetProperty(ref showScripts, value);
    }

    public GenerationMode SelectedMode
    {
        get => selectedMode;
        set
        {
            if (!SetProperty(ref selectedMode, value))
                return;
            OnPropertyChanged(nameof(ShowAmplitude));
            OnPropertyChanged(nameof(ShowWaterfalls));
            OnPropertyChanged(nameof(ShowFlatHeight));
            OnPropertyChanged(nameof(ShowPresets));
            OnPropertyChanged(nameof(AmplitudeHint));
            SchedulePreview();
        }
    }

    public IReadOnlyList<GenerationPreset> Presets => GenerationPresets.All;

    public GenerationPreset? SelectedPreset
    {
        get => selectedPreset;
        set
        {
            if (!SetProperty(ref selectedPreset, value) || value is null)
                return;
            ApplyPresetValues(value);
        }
    }

    public bool ShowAmplitude => SelectedMode != GenerationMode.Fields;
    public bool ShowWaterfalls => SelectedMode != GenerationMode.Fields;
    public bool ShowFlatHeight => SelectedMode != GenerationMode.Beautiful;
    public bool ShowPresets => SelectedMode == GenerationMode.Beautiful;

    public string AmplitudeHint => ShowAmplitude
        ? string.Empty
        : "Поля: амплитуда принудительно 0.";

    public int Seed { get => seed; set => SetParameter(ref seed, value); }
    public int BaseHeight { get => baseHeight; set => SetParameter(ref baseHeight, value); }
    public int Amplitude { get => amplitude; set => SetParameter(ref amplitude, value); }
    public decimal Frequency { get => frequency; set => SetParameter(ref frequency, value); }
    public int FadeWidth { get => fadeWidth; set => SetParameter(ref fadeWidth, value); }
    public int FlatHeight { get => flatHeight; set => SetParameter(ref flatHeight, value); }
    public int WaterLevel { get => waterLevel; set => SetParameter(ref waterLevel, value); }
    public int RiverDepth { get => riverDepth; set => SetParameter(ref riverDepth, value); }
    public int CoalPercent { get => coalPercent; set => SetParameter(ref coalPercent, value); }
    public int IronPercent { get => ironPercent; set => SetParameter(ref ironPercent, value); }
    public int GoldPercent { get => goldPercent; set => SetParameter(ref goldPercent, value); }
    public bool Waterfalls { get => waterfalls; set => SetParameter(ref waterfalls, value); }
    public int SunLevel { get => sunLevel; set => SetParameter(ref sunLevel, value); }

    public bool OverwriteExisting
    {
        get => overwriteExisting;
        set
        {
            if (SetProperty(ref overwriteExisting, value))
                OnPropertyChanged(nameof(ConflictHint));
        }
    }

    public bool RebuildExisting
    {
        get => rebuildExisting;
        set
        {
            if (SetProperty(ref rebuildExisting, value))
                OnPropertyChanged(nameof(ConflictHint));
        }
    }

    public string ConflictHint => rebuildExisting
        ? "Пересоздание: существующие чанки будут удалены и созданы заново (постройки уничтожаются)."
        : overwriteExisting
            ? "Перезапись: существующие чанки будут заменены новыми."
            : "По умолчанию существующие чанки пропускаются (skip).";

    /// <summary>Запрос генерации из текущих полей; «Поля» всегда дают amplitude 0.</summary>
    public GenerationRequest BuildRequest(GenerationMode? modeOverride = null,
        bool? rebuildOverride = null, bool? overwriteOverride = null)
    {
        GenerationMode mode = modeOverride ?? SelectedMode;
        bool rebuild = rebuildOverride ?? RebuildExisting;
        bool overwrite = rebuild || (overwriteOverride ?? OverwriteExisting);
        return new GenerationRequest
        {
            Span = home.CurrentSpan,
            Mode = mode,
            Seed = Seed,
            BaseHeight = BaseHeight,
            Amplitude = mode == GenerationMode.Fields ? 0 : Amplitude,
            Frequency = (double)Frequency,
            FadeWidth = FadeWidth,
            // В «Красивом мире» плоской высоты нет (как в старом UI), в «Полях» нет водопадов.
            FlatHeight = mode == GenerationMode.Beautiful ? 0 : FlatHeight,
            WaterLevel = WaterLevel,
            RiverDepth = RiverDepth,
            CoalPercent = CoalPercent,
            IronPercent = IronPercent,
            GoldPercent = GoldPercent,
            Waterfalls = mode != GenerationMode.Fields && Waterfalls,
            SunLevel = SunLevel,
            OverwriteExisting = overwrite,
            DeleteExisting = rebuild
        };
    }

    private void SetParameter<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!SetProperty(ref field, value, name))
            return;
        if (initialized)
            SchedulePreview();
    }

    private void ApplyPresetValues(GenerationPreset preset)
    {
        BaseHeight = preset.BaseHeight;
        Amplitude = preset.Amplitude;
        Frequency = (decimal)Math.Round(preset.Frequency, 6);
        FadeWidth = preset.FadeWidth;
        WaterLevel = preset.WaterLevel;
        CoalPercent = preset.CoalPercent;
        IronPercent = preset.IronPercent;
        GoldPercent = preset.GoldPercent;
        RiverDepth = preset.RiverDepth;
    }

    #endregion

    #region Мир и диапазон (общие контролы)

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
    public ICommand OpenWorldPickerCommand => home.OpenWorldPickerCommand;

    public string FromXText { get => home.FromXText; set => home.FromXText = value; }
    public string FromYText { get => home.FromYText; set => home.FromYText = value; }
    public string FromZText { get => home.FromZText; set => home.FromZText = value; }
    public string ToXText { get => home.ToXText; set => home.ToXText = value; }
    public string ToYText { get => home.ToYText; set => home.ToYText = value; }
    public string ToZText { get => home.ToZText; set => home.ToZText = value; }

    private void OnHomePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null)
            return;

        OnPropertyChanged(args.PropertyName);

        if (args.PropertyName is nameof(HomeViewModel.WorldPath))
        {
            OnPropertyChanged(nameof(HasWorld));
            OnPropertyChanged(nameof(WorldName));
            OnPropertyChanged(nameof(CanBuildPlan));
            OnPropertyChanged(nameof(CanRun));
            ResetLimitDecision();
            SchedulePreview();
        }

        if (args.PropertyName is nameof(HomeViewModel.FromX) or nameof(HomeViewModel.FromY) or nameof(HomeViewModel.FromZ)
            or nameof(HomeViewModel.ToX) or nameof(HomeViewModel.ToY) or nameof(HomeViewModel.ToZ)
            or nameof(HomeViewModel.ToIsEmpty))
        {
            OnPropertyChanged(nameof(ChunkCountText));
            OnPropertyChanged(nameof(CanRun));
            ResetLimitDecision();
            SchedulePreview();
        }
    }

    #endregion

    #region Превью heightmap

    public bool AutoPreview
    {
        get => autoPreview;
        set => SetProperty(ref autoPreview, value);
    }

    public bool Preview3D
    {
        get => preview3D;
        set => SetProperty(ref preview3D, value);
    }

    public Heightmap? PreviewMap
    {
        get => previewMap;
        private set => SetProperty(ref previewMap, value);
    }

    public bool IsPreviewBusy
    {
        get => isPreviewBusy;
        private set => SetProperty(ref isPreviewBusy, value);
    }

    public string PreviewStatus
    {
        get => previewStatus;
        private set => SetProperty(ref previewStatus, value);
    }

    /// <summary>Шаг выборки heightmap: чем больше диапазон, тем реже сетка.</summary>
    public static int PreviewStep(ChunkSpan span)
    {
        long blocksX = (long)span.LastX - span.OriginX + 1;
        long blocksZ = (long)span.LastZ - span.OriginZ + 1;
        long longest = Math.Max(blocksX, blocksZ);
        return (int)Math.Max(1, Math.Min(8, (longest + 255) / 256));
    }

    private void SchedulePreview(bool immediate = false)
    {
        if (!AutoPreview && !immediate)
            return;

        previewCts?.Cancel();
        previewCts?.Dispose();
        var cts = new CancellationTokenSource();
        previewCts = cts;
        int version = ++previewVersion;
        _ = ComputePreviewAsync(version, immediate, cts.Token);
    }

    /// <summary>Останавливает фоновый пересчёт превью (например, при закрытии теста).</summary>
    public void CancelPendingPreview()
    {
        previewCts?.Cancel();
        previewCts?.Dispose();
        previewCts = null;
        previewVersion++;
    }

    private async Task ComputePreviewAsync(int version, bool immediate, CancellationToken ct)
    {
        try
        {
            if (!immediate)
                await Task.Delay(350, ct);

            if (!HasWorld)
            {
                SetPreviewOnUi(null, "Превью: выберите папку мира.");
                return;
            }

            GenerationRequest request = BuildRequest();
            int step = PreviewStep(request.Span);
            IsPreviewBusy = true;
            try
            {
                Heightmap map = await Task.Run(
                    () => WorldGenerator.SampleHeightmap(request, step, ct), ct);
                if (ct.IsCancellationRequested || version != previewVersion)
                    return;
                SetPreviewOnUi(map,
                    $"Превью: {map.Width}×{map.Depth}, шаг {map.Step}, высоты {map.MinY}..{map.MaxY}, вода {map.WaterLevel}.");
            }
            finally
            {
                IsPreviewBusy = false;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException or ArgumentException)
        {
            SetPreviewOnUi(null, "Превью недоступно: " + ex.Message);
        }
    }

    private void SetPreviewOnUi(Heightmap? map, string status)
    {
        void Apply()
        {
            PreviewMap = map;
            PreviewStatus = status;
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }

    #endregion

    #region План

    public bool CanBuildPlan => !IsBusy && HasWorld;
    public bool CanRun => CanBuildPlan;

    public GeneratePlan? LastPlan
    {
        get => lastPlan;
        private set => SetProperty(ref lastPlan, value);
    }

    public RelightPlan? LastRelightPlan
    {
        get => lastRelightPlan;
        private set => SetProperty(ref lastRelightPlan, value);
    }

    public GenerationRequest? LastRequest
    {
        get => lastRequest;
        private set => SetProperty(ref lastRequest, value);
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

    private void ResetLimitDecision()
    {
        limitDecisionPlanned = -1;
        limitDecision = null;
    }

    private async Task<(bool Proceed, long? Limit)> ResolveLimitAsync(long planned, CancellationToken ct)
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

        try
        {
            StatusText = "Построение плана…";
            GenerationRequest request = BuildRequest();
            (bool proceed, long? limit) = await ResolveLimitAsync(request.Span.Count, CancellationToken.None);
            if (!proceed)
            {
                StatusText = "План не построен: выбор лимита отменён.";
                return;
            }

            GeneratePlan plan = await Task.Run(
                () => GenerateOperation.BuildPlan(home.WorldPath, request, limit));
            LastRequest = request;
            LastPlan = plan;
            PlanText = FormatGeneratePlan(plan);
            StatusText = plan.Ok ? "План готов." : "План содержит ошибки.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException or ArgumentException)
        {
            StatusText = "Ошибка построения плана: " + ex.Message;
        }
    }

    public async Task BuildRelightPlanAsync()
    {
        if (!HasWorld)
        {
            StatusText = "Выберите папку мира.";
            return;
        }

        try
        {
            StatusText = "Построение плана освещения…";
            ChunkSpan span = home.CurrentSpan;
            (bool proceed, long? limit) = await ResolveLimitAsync(span.Count, CancellationToken.None);
            if (!proceed)
            {
                StatusText = "План не построен: выбор лимита отменён.";
                return;
            }

            RelightPlan plan = await Task.Run(
                () => RelightOperation.BuildPlan(home.WorldPath, span, SunLevel, limit));
            LastRelightPlan = plan;
            PlanText = FormatRelightPlan(plan);
            StatusText = plan.Ok ? "План освещения готов." : "План освещения содержит ошибки.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException or ArgumentException)
        {
            StatusText = "Ошибка построения плана: " + ex.Message;
        }
    }

    public static string FormatGeneratePlan(GeneratePlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Режим: " + ModeTitle(plan.Request.Mode));
        sb.AppendLine("Чанков в диапазоне: " + plan.Planned.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("К обработке: " + plan.Processed.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine(plan.Limited
            ? $"Лимит: limited=true, limit={plan.Limit}, planned={plan.Planned}, processed={plan.Processed}"
            : $"Лимит: limited=false, planned={plan.Planned}, processed={plan.Processed}");
        sb.AppendLine("Создать: " + plan.Create.Count.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Перезаписать: " + plan.Overwrite.Count.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Удалить: " + plan.Delete.Count.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Пропустить: " + plan.Skip.Count.ToString(CultureInfo.InvariantCulture));
        AppendList(sb, "Предупреждения", plan.Warnings);
        AppendList(sb, "Ошибки", plan.Errors);
        return sb.ToString().TrimEnd();
    }

    public static string FormatRelightPlan(RelightPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Освещение: sun=" + plan.Sun.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Чанков в диапазоне: " + plan.Planned.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("К обработке: " + plan.Processed.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine(plan.Limited
            ? $"Лимит: limited=true, limit={plan.Limit}, planned={plan.Planned}, processed={plan.Processed}"
            : $"Лимит: limited=false, planned={plan.Planned}, processed={plan.Processed}");
        sb.AppendLine("Перезаписать: " + plan.Overwrite.Count.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Пропустить: " + plan.Skip.Count.ToString(CultureInfo.InvariantCulture));
        AppendList(sb, "Предупреждения", plan.Warnings);
        AppendList(sb, "Ошибки", plan.Errors);
        return sb.ToString().TrimEnd();
    }

    private static void AppendList(StringBuilder sb, string title, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
            return;
        sb.AppendLine(title + ":");
        foreach (string item in items)
            sb.AppendLine("• " + item);
    }

    private static string ModeTitle(GenerationMode mode) => mode switch
    {
        GenerationMode.Fields => "Поля",
        GenerationMode.Beautiful => "Красивый мир",
        _ => "Рельеф"
    };

    private static string PlanSummary(GeneratePlan plan)
        => $"Чанков: {plan.Planned}, к обработке: {plan.Processed}\n"
           + $"Создать: {plan.Create.Count}, перезаписать: {plan.Overwrite.Count}, "
           + $"удалить: {plan.Delete.Count}, пропустить: {plan.Skip.Count}"
           + (plan.Limited
               ? $"\nЛимит: обрабатываются первые {plan.Processed} из {plan.Planned} (limit={plan.Limit})."
               : string.Empty);

    #endregion

    #region Выполнение

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
                return;
            OnPropertyChanged(nameof(CanBuildPlan));
            OnPropertyChanged(nameof(CanRun));
            BuildPlanCommand.NotifyCanExecuteChanged();
            BuildRelightPlanCommand.NotifyCanExecuteChanged();
            RunCommand.NotifyCanExecuteChanged();
            RebuildWithLightCommand.NotifyCanExecuteChanged();
            RelightCommand.NotifyCanExecuteChanged();
            ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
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
        "Файл " + ProgressCurrent.ToString(CultureInfo.InvariantCulture)
              + " из " + ProgressTotal.ToString(CultureInfo.InvariantCulture);

    public Task RunAsync() => ExecuteGenerateAsync(BuildRequest(), confirmRebuild: RebuildExisting);

    public Task RebuildWithLightAsync()
    {
        SelectedMode = GenerationMode.Terrain;
        return ExecuteGenerateAsync(
            BuildRequest(modeOverride: GenerationMode.Terrain, rebuildOverride: true, overwriteOverride: false),
            confirmRebuild: true);
    }

    private async Task ExecuteGenerateAsync(GenerationRequest request, bool confirmRebuild)
    {
        if (!HasWorld || IsBusy)
            return;

        runCts?.Dispose();
        runCts = new CancellationTokenSource();
        CancellationToken ct = runCts.Token;
        try
        {
            IsBusy = true;
            StatusText = "Построение плана…";
            (bool proceed, long? limit) = await ResolveLimitAsync(request.Span.Count, ct);
            if (!proceed)
            {
                StatusText = "Операция отменена.";
                return;
            }

            GeneratePlan plan = await Task.Run(
                () => GenerateOperation.BuildPlan(home.WorldPath, request, limit), ct);
            LastRequest = request;
            LastPlan = plan;
            PlanText = FormatGeneratePlan(plan);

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

            bool confirmed;
            if (request.Mode == GenerationMode.Beautiful)
            {
                confirmed = await dialogs.ConfirmAsync(
                    "Красивый мир",
                    "КРАСИВЫЙ МИР?\nГоры, реки, озёра, водопады, снег, руды + свет.\n"
                    + "Существующие чанки не тронуты!\n\n" + PlanSummary(plan),
                    ct, "Сгенерировать");
                if (!confirmed)
                {
                    StatusText = "Операция отменена пользователем.";
                    return;
                }
            }

            if (confirmRebuild || request.DeleteExisting)
            {
                confirmed = await dialogs.ConfirmAsync(
                    "Пересоздание",
                    "⚠️ ПЕРЕСОЗДАТЬ?\nВсе постройки в диапазоне будут УНИЧТОЖЕНЫ!\n\n" + PlanSummary(plan),
                    ct, "Пересоздать", danger: true);
            }
            else if (request.Mode != GenerationMode.Beautiful)
            {
                confirmed = await dialogs.ConfirmAsync(
                    "Генерация",
                    "Сгенерировать чанки?\n\n" + PlanSummary(plan),
                    ct, "Сгенерировать", danger: plan.Overwrite.Count > 0);
            }
            else
            {
                confirmed = true;
            }

            if (!confirmed)
            {
                StatusText = "Операция отменена пользователем.";
                return;
            }

            int total = plan.Create.Count + plan.Overwrite.Count + plan.Delete.Count;
            StartProgress(Math.Max(1, total));

            OperationPlan operation = GenerateOperation.BuildOperation(home.WorldPath, request, plan);
            var progress = new Progress<OperationProgress>(ReportProgress);
            OperationResult result = await Task.Run(() => services.Runner.Run(operation, new OperationOptions
            {
                CancellationToken = ct,
                Progress = progress,
                ContinueOnError = true
            }), ct);

            LastReport = BuildGenerateReport(plan, result);
            StatusText = "Генерация: " + result.Status;
            FinishProgress();
            await dialogs.ShowReportAsync(LastReport, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Операция отменена.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException or ArgumentException)
        {
            StatusText = "Ошибка: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            runCts?.Dispose();
            runCts = null;
        }
    }

    public async Task RelightAsync()
    {
        if (!HasWorld || IsBusy)
            return;

        runCts?.Dispose();
        runCts = new CancellationTokenSource();
        CancellationToken ct = runCts.Token;
        try
        {
            IsBusy = true;
            StatusText = "Построение плана освещения…";
            ChunkSpan span = home.CurrentSpan;
            (bool proceed, long? limit) = await ResolveLimitAsync(span.Count, ct);
            if (!proceed)
            {
                StatusText = "Операция отменена.";
                return;
            }

            RelightPlan plan = await Task.Run(
                () => RelightOperation.BuildPlan(home.WorldPath, span, SunLevel, limit), ct);
            LastRelightPlan = plan;
            PlanText = FormatRelightPlan(plan);

            if (!plan.Ok)
            {
                StatusText = "План освещения содержит ошибки: операция не запущена.";
                return;
            }

            if (plan.Overwrite.Count == 0)
            {
                StatusText = "Нет существующих чанков для освещения.";
                return;
            }

            bool confirmed = await dialogs.ConfirmAsync(
                "Освещение",
                $"ОСВЕТИТЬ?\nВоздух->{SunLevel}, Вода->0, Блоки->{SunLevel}\nID не меняются!"
                + $"\n\nПерезаписать: {plan.Overwrite.Count}, пропустить: {plan.Skip.Count}"
                + (plan.Limited ? $"\nЛимит: первые {plan.Processed} из {plan.Planned} (limit={plan.Limit})." : string.Empty),
                ct, "Осветить");
            if (!confirmed)
            {
                StatusText = "Операция отменена пользователем.";
                return;
            }

            StartProgress(Math.Max(1, plan.Overwrite.Count));
            OperationPlan operation = RelightOperation.BuildOperation(home.WorldPath, span, SunLevel, plan);
            var progress = new Progress<OperationProgress>(ReportProgress);
            OperationResult result = await Task.Run(() => services.Runner.Run(operation, new OperationOptions
            {
                CancellationToken = ct,
                Progress = progress,
                ContinueOnError = true
            }), ct);

            LastReport = BuildRelightReport(plan, result);
            StatusText = "Освещение: " + result.Status;
            FinishProgress();
            await dialogs.ShowReportAsync(LastReport, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Операция отменена.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException or ArgumentException)
        {
            StatusText = "Ошибка: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            runCts?.Dispose();
            runCts = null;
        }
    }

    private OperationReportUi BuildGenerateReport(GeneratePlan plan, OperationResult result)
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
        ProgressTotal = Math.Max(1, total);
        ProgressCurrent = 0;
        ProgressPercent = 0;
    }

    private void ReportProgress(OperationProgress progress)
    {
        int total = Math.Max(1, progress.TotalFiles);
        ProgressTotal = total;
        ProgressCurrent = progress.DoneFiles;
        ProgressPercent = Math.Clamp(100d * progress.DoneFiles / total, 0, 100);
    }

    private void FinishProgress()
    {
        ProgressCurrent = ProgressTotal;
        ProgressPercent = 100;
    }

    #endregion

    #region Команды

    public ICommand SelectModeCommand { get; }
    public ICommand SelectPresetCommand { get; }
    public AsyncRelayCommand BuildPlanCommand { get; }
    public AsyncRelayCommand BuildRelightPlanCommand { get; }
    public AsyncRelayCommand RunCommand { get; }
    public AsyncRelayCommand RebuildWithLightCommand { get; }
    public AsyncRelayCommand RelightCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand RefreshPreviewCommand { get; }
    public ICommand Show2DCommand { get; }
    public ICommand Show3DCommand { get; }
    public ICommand ShowGeneratorCommand { get; }
    public ICommand ShowScriptsCommand { get; }

    #endregion
}
