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
    CancellationTokenSource? countsCts;
    long limitDecisionPlanned = -1;
    LimitChoice? limitDecision;
    int countsVersion;

    bool isBusy;
    string planText = "Настройте пресет и диапазон — план появится здесь.";
    string statusText = "Готово.";
    long progressCurrent;
    long progressTotal;
    double progressPercent;
    long runExistingChunks;
    int runCountsDelayMs = 250;
    PresetPlan? lastPresetPlan;
    OperationReportUi? lastReport;

    // Новый мир: при включённом флаге мета-файлы пишутся в отдельную папку до генерации.
    bool generateNewWorld;
    string newWorldName = "";
    string newWorldSeed = "";
    string newWorldVersion = WorldMetaReader.DefaultVersion;
    WorldMode newWorldMode = WorldMode.Survival;
    int newSpawnX;
    int newSpawnY = 64;
    int newSpawnZ;

    public GenerationViewModel(HomeViewModel home, AppServices services, IDialogService dialogs)
    {
        this.home = home ?? throw new ArgumentNullException(nameof(home));
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        Editor = new PresetEditorViewModel(services, dialogs);
        Preview = new ScriptPreviewViewModel(BuildPreviewRequest, services.UiPreferences);
        PresetPicker = new PresetPickerViewModel(services, dialogs);
        ChunkRange = new ChunkRangeViewModel();

        BuildPlanCommand = new AsyncRelayCommand(BuildPlanAsync, () => CanBuildPlan);
        ExactPlanCommand = new AsyncRelayCommand(ExactPlanAsync, () => CanBuildPlan);
        RunCommand = new AsyncRelayCommand(RunAsync, () => CanRun);
        SavePresetCommand = new AsyncRelayCommand(SavePresetAsync, () => Editor.HasManifest && Editor.IsEditable);
        CancelCommand = new RelayCommand(() => runCts?.Cancel(), () => IsBusy);
        SelectNewWorldModeCommand = new RelayCommand<WorldMode?>(mode =>
        {
            if (mode is not WorldMode value)
                return;
            if (newWorldMode == value)
            {
                OnPropertyChanged(nameof(NewWorldMode));
                return;
            }
            newWorldMode = value;
            OnPropertyChanged(nameof(NewWorldMode));
        });
        RandomizeNewWorldSeedCommand = new RelayCommand(() => NewWorldSeed = RandomSeedText());

        newWorldName = RandomWorldName();
        newWorldSeed = RandomSeedText();
        newWorldMode = RandomWorldMode();

        PresetPicker.SelectionChanged += OnPresetSelected;
        PresetPicker.OpenFolderRequested += path => OpenFolderRequested?.Invoke(path);
        Editor.ManifestChanged += OnEditorChanged;
        Editor.PropertyChanged += (sender, args) =>
        {
            if (args.PropertyName is nameof(Editor.OverwriteExisting) or nameof(Editor.Name)
                or nameof(Editor.HasManifest) or nameof(Editor.CurrentEntry))
                NotifyRunBlock();
            if (args.PropertyName is nameof(Editor.HasManifest) or nameof(Editor.IsEditable)
                or nameof(Editor.IsDraft) or nameof(Editor.CurrentEntry))
                NotifyRunState();
        };
        Editor.DraftSaved += _ => PresetPicker.RefreshDrafts();
        Editor.PresetListChanged += folder =>
        {
            PresetPicker.RefreshPresets();
            if (folder != null)
                PresetPicker.SelectPreset(folder);
            NotifyRunBlock();
            ScheduleRunCounts();
        };
        home.PropertyChanged += OnHomePropertyChanged;
        ChunkRange.PropertyChanged += (sender, args) => OnRangeChanged();
        services.Settings.SettingsChanged += _ =>
        {
            OnPropertyChanged(nameof(ThreadOptions));
            OnPropertyChanged(nameof(SelectedThreadOption));
            OnPropertyChanged(nameof(Threads));
        };

        if (PresetPicker.SelectedEntry != null)
            Editor.Load(PresetPicker.SelectedEntry);
        NotifyRunBlock();
        ScheduleRunCounts();
    }

    // ---------------------------------------------------------------- подразделы

    public PresetPickerViewModel PresetPicker { get; }
    public PresetEditorViewModel Editor { get; }
    public ScriptPreviewViewModel Preview { get; }

    // Диапазон чанков для раздела «Генерация»: сохраняется между сменой разделов.
    public ChunkRangeViewModel ChunkRange { get; }

    // Реализация интерфейса IChunkRangeEditor для ChunkRangePicker
    // (delegates to ChunkRangeViewModel, а не home.FromXText и т.д.)
    string IChunkRangeEditor.FromXText
    {
        get => ChunkRange.FromXText;
        set => ChunkRange.FromXText = value;
    }

    string IChunkRangeEditor.FromYText
    {
        get => ChunkRange.FromYText;
        set => ChunkRange.FromYText = value;
    }

    string IChunkRangeEditor.FromZText
    {
        get => ChunkRange.FromZText;
        set => ChunkRange.FromZText = value;
    }

    string IChunkRangeEditor.ToXText
    {
        get => ChunkRange.ToXText;
        set => ChunkRange.ToXText = value;
    }

    string IChunkRangeEditor.ToYText
    {
        get => ChunkRange.ToYText;
        set => ChunkRange.ToYText = value;
    }

    string IChunkRangeEditor.ToZText
    {
        get => ChunkRange.ToZText;
        set => ChunkRange.ToZText = value;
    }

    bool IChunkRangeEditor.ChunkMode => ChunkRange.ChunkMode;
    string IChunkRangeEditor.SecondAxisLabel => ChunkRange.SecondAxisLabel;
    string IChunkRangeEditor.ThirdAxisLabel => ChunkRange.ThirdAxisLabel;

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
        NotifyRunBlock();
        ScheduleRunCounts();
        NotifyRunState();
    }

    void OnEditorChanged()
    {
        Preview.RefreshArea();
        Preview.SchedulePreview();
        ResetLimitDecision();
        NotifyRunBlock();
        NotifyRunState();
    }

    /// <summary>Ввод в «Диапазон чанков»: пересчитать превью, счётчики запуска и доступность команд.</summary>
    void OnRangeChanged()
    {
        Preview.RefreshArea();
        Preview.SchedulePreview();
        ResetLimitDecision();
        NotifyRunBlock();
        OnPropertyChanged(nameof(RunTotalChunks));
        OnPropertyChanged(nameof(RunTotalChunksText));
        OnPropertyChanged(nameof(ChunkCountText));
        OnPropertyChanged(nameof(HasValidRange));
        OnPropertyChanged(nameof(RangeStatusText));
        OnPropertyChanged(nameof(RangeModeHint));
        ScheduleRunCounts();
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

    /// <summary>Подпись «Всего чанков» под полями диапазона (только при валидном вводе).</summary>
    public string ChunkCountText => "Всего чанков: "
        + (HasValidRange ? CurrentSpan.Count : 0).ToString(CultureInfo.InvariantCulture);

    /// <summary>Подсказка о порядке полей в текущем режиме диапазона.</summary>
    public string RangeModeHint => ChunkRange.ChunkMode
        ? "Порядок полей: X, Y, Z — как в имени файла чанка."
        : "Порядок полей: X, Z, Y — как координаты в игре.";

    /// <summary>Пояснение под полями диапазона, если ввод невалиден.</summary>
    public string RangeStatusText => HasValidRange
        ? ""
        : "Проверьте диапазон: в полях есть неверные значения.";

    /// <summary>
    /// Диапазон задаётся только полями «Генерации» (ChunkRangeState), а не «Мирами»:
    /// пустое «До» = один чанк, невалидный ввод диапазон не определяет.
    /// </summary>
    public ChunkSpan CurrentSpan => ChunkRange.TryGetSpan(out ChunkSpan span) ? span : default;

    public bool HasValidRange => ChunkRange.TryGetSpan(out _);
    public ICommand OpenWorldPickerCommand => home.OpenWorldPickerCommand;

    // ---------------------------------------------------------------- новый мир

    public ICommand SelectNewWorldModeCommand { get; }
    public ICommand RandomizeNewWorldSeedCommand { get; }

    public bool GenerateNewWorld
    {
        get => generateNewWorld;
        set
        {
            if (!SetProperty(ref generateNewWorld, value))
                return;
            if (value)
            {
                if (string.IsNullOrWhiteSpace(newWorldName))
                    NewWorldName = RandomWorldName();
                if (string.IsNullOrWhiteSpace(newWorldSeed))
                    NewWorldSeed = RandomSeedText();
            }
            OnPropertyChanged(nameof(ResolvedNewWorldPath));
            OnPropertyChanged(nameof(NewWorldPathHint));
            NotifyRunBlock();
            NotifyRunState();
        }
    }

    public string NewWorldName
    {
        get => newWorldName;
        set
        {
            if (!SetProperty(ref newWorldName, value ?? ""))
                return;
            OnPropertyChanged(nameof(ResolvedNewWorldPath));
            OnPropertyChanged(nameof(NewWorldPathHint));
            NotifyRunBlock();
        }
    }

    public string NewWorldSeed
    {
        get => newWorldSeed;
        set => SetProperty(ref newWorldSeed, value ?? "");
    }

    /// <summary>Содержимое файла version; Core не имеет поля версии в WorldMetaEdit, файл добавляется в тот же план.</summary>
    public string NewWorldVersion
    {
        get => newWorldVersion;
        set => SetProperty(ref newWorldVersion, value ?? "");
    }

    public WorldMode NewWorldMode => newWorldMode;

    public int NewSpawnX
    {
        get => newSpawnX;
        set => SetProperty(ref newSpawnX, value);
    }

    /// <summary>Высота Y (третье поле HUD).</summary>
    public int NewSpawnY
    {
        get => newSpawnY;
        set => SetProperty(ref newSpawnY, value);
    }

    /// <summary>Глубина Z (второе поле HUD).</summary>
    public int NewSpawnZ
    {
        get => newSpawnZ;
        set => SetProperty(ref newSpawnZ, value);
    }

    /// <summary>Папка нового мира: имя мира как имя папки; существующий мир с тем же именем не дублируется вложенной папкой.</summary>
    public string ResolvedNewWorldPath
    {
        get
        {
            string parent = WorldPath;
            if (string.IsNullOrWhiteSpace(parent))
                return "";
            string name = SafeFolderName(newWorldName);
            if (name.Length == 0)
                return parent;
            try
            {
                bool sameFolder = string.Equals(WorldPaths.WorldName(parent), name, StringComparison.Ordinal)
                                  && (LooksLikeWorld(parent) || IsEmptyFolder(parent));
                return sameFolder ? parent : Path.Combine(parent, name);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return "";
            }
        }
    }

    public string NewWorldPathHint => ResolvedNewWorldPath.Length == 0
        ? "Выберите папку, в которой создать новый мир."
        : "Папка нового мира: " + ResolvedNewWorldPath;

    static bool LooksLikeWorld(string folder) =>
        File.Exists(Path.Combine(folder, WorldMetaNames.Seed))
        || File.Exists(Path.Combine(folder, WorldMetaNames.Mode))
        || File.Exists(Path.Combine(folder, WorldMetaNames.Version));

    static bool IsEmptyFolder(string folder)
    {
        try
        {
            return Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static string SafeFolderName(string? name)
    {
        string text = (name ?? "").Trim();
        if (text.Length == 0)
            return "";
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
            builder.Append(char.IsControl(c) || c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*'
                ? '-'
                : c);
        string result = builder.ToString().Trim(' ', '.');
        return result.Length > 64 ? result[..64] : result;
    }

    static string RandomSeedText()
        => Random.Shared.Next(0, 1_000_000).ToString(CultureInfo.InvariantCulture);

    static string RandomWorldName()
        => "Мир-" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    static WorldMode RandomWorldMode()
    {
        WorldMode[] modes = Enum.GetValues<WorldMode>();
        return modes[Random.Shared.Next(modes.Length)];
    }

    /// <summary>Настройка из «Запуска»: та же Editor.OverwriteExisting, что в редакторе пресета.</summary>
    public bool OverwriteExisting
    {
        get => Editor.OverwriteExisting;
        set
        {
            if (Editor.OverwriteExisting == value)
            {
                OnPropertyChanged(nameof(OverwriteExisting));
                OnPropertyChanged(nameof(SkipExisting));
                return;
            }
            Editor.OverwriteExisting = value;
            OnPropertyChanged(nameof(OverwriteExisting));
            OnPropertyChanged(nameof(SkipExisting));
        }
    }

    public bool SkipExisting
    {
        get => !OverwriteExisting;
        set => OverwriteExisting = !value;
    }

    /// <summary>Пояснение под тумблером «Перезаписывать ↔ Пропускать».</summary>
    public string OverwriteModeHint => OverwriteExisting
        ? "Существующие чанки диапазона будут перезаписаны."
        : "Существующие чанки диапазона будут пропущены.";

    // Диапазон чанков теперь полностью управляем через ChunkRangeViewModel и ChunkRangeState,
    // независимо от HomeViewModel 'Миров'. Текст полей сохраняется между сменой разделов.

    // FromXText/FromYText/FromZText/ToXText/ToYText/ToZText переключаются через ChunkRangeViewModel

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
            NotifyRunBlock();
            ScheduleRunCounts();
            NotifyRunState();
        }
    }

    /// <summary>Останавливает фоновый пересчёт превью и счётчиков запуска (например, при закрытии теста).</summary>
    public void CancelPendingPreview()
    {
        Preview.Cancel();
        countsCts?.Cancel();
        countsCts?.Dispose();
        countsCts = null;
    }

    /// <summary>Запрос превью из текущего пресета и диапазона; null - превью недоступно.</summary>
    PreviewRequest? BuildPreviewRequest()
    {
        if (!HasWorld || !HasValidRange)
            return null;
        PresetManifest? manifest = Editor.Manifest;
        PresetEntry? entry = Editor.CurrentEntry;
        if (manifest == null || entry == null)
            return null;
        return new PreviewRequest(entry.FolderPath, manifest, CurrentSpan,
            PresetOperation.EffectiveSeed(manifest, null),
            PresetOperation.EffectiveLight(manifest, null));
    }

    /// <summary>Перечитывает каталог пресетов: после операции или смены мира.</summary>
    public void Refresh()
    {
        PresetPicker.Refresh();
        NotifyRunBlock();
        ScheduleRunCounts();
    }

    /// <summary>
    /// «Сохранить пресет»: черновик переносится в пользовательский каталог (папка черновика
    /// удаляется), пользовательский пресет сохраняется, встроенный — копируется.
    /// </summary>
    public async Task SavePresetAsync()
    {
        if (!Editor.HasManifest)
            return;
        if (Editor.IsDraft)
            await Editor.SaveDraftAsAsync();
        else if (Editor.IsBuiltIn)
            await Editor.DuplicateToUserAsync();
        else
            await Editor.SaveAsync();

        NotifyRunBlock();
        ScheduleRunCounts();
        NotifyRunState();
    }

    void NotifyRunBlock()
    {
        OnPropertyChanged(nameof(RunPresetText));
        OnPropertyChanged(nameof(RunTotalChunksText));
        OnPropertyChanged(nameof(RunExistingChunksText));
        OnPropertyChanged(nameof(ChunkCountText));
        OnPropertyChanged(nameof(ThreadOptions));
        OnPropertyChanged(nameof(SelectedThreadOption));
        OnPropertyChanged(nameof(OverwriteExisting));
        OnPropertyChanged(nameof(SkipExisting));
        OnPropertyChanged(nameof(OverwriteModeHint));
        OnPropertyChanged(nameof(ResolvedNewWorldPath));
        OnPropertyChanged(nameof(NewWorldPathHint));
    }

    // ---------------------------------------------------------------- потоки

    IReadOnlyList<ThreadOption>? threadOptions;

    /// <summary>Список потоков запуска: «Все» и 1..CPU (на Android до 4).</summary>
    public IReadOnlyList<ThreadOption> ThreadOptions => threadOptions ??= ThreadOption.GenerationOptions();

    /// <summary>
    /// Выбранный вариант потоков; значение хранится в Settings.GenerationThreads (0 = «Все»)
    /// и зеркалится в «Настройках».
    /// </summary>
    public ThreadOption? SelectedThreadOption
    {
        get
        {
            int threads = services.Settings.GetCurrent().GenerationThreads;
            return ThreadOptions.FirstOrDefault(option => option.Value == threads) ?? ThreadOptions[0];
        }
        set
        {
            if (value == null)
                return;
            if (services.Settings.GetCurrent().GenerationThreads == value.Value)
            {
                // Повторный выбор не должен снимать отметку с текущего варианта.
                OnPropertyChanged();
                return;
            }
            services.Settings.Update(settings => settings.GenerationThreads = value.Value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Threads));
        }
    }

    /// <summary>Число потоков для запуска: 0 = «Все» = все доступные ядра.</summary>
    public int Threads => SelectedThreadOption?.Value ?? 0;

    // ---------------------------------------------------------------- план

    public bool CanBuildPlan => !IsBusy && HasWorld && Editor.HasManifest && HasValidRange;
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

    // ---------------------------------------------------------------- запуск: сводка

    /// <summary>«Пресет: Имя» в блоке «Запуск».</summary>
    public string RunPresetText => "Пресет: " + (Editor.HasManifest ? Editor.Name : "не выбран");

    /// <summary>Всего чанков в выбранном диапазоне.</summary>
    public long RunTotalChunks => HasWorld && HasValidRange ? CurrentSpan.Count : 0;

    public string RunTotalChunksText => "Всего чанков: " + RunTotalChunks.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Существующие чанки диапазона: из read-only плана (пропуск + перезапись). Считается
    /// сервисами Core, UI только показывает число.
    /// </summary>
    public long RunExistingChunks
    {
        get => runExistingChunks;
        private set
        {
            if (SetProperty(ref runExistingChunks, value))
                OnPropertyChanged(nameof(RunExistingChunksText));
        }
    }

    public string RunExistingChunksText => "Существующие чанки: " + RunExistingChunks.ToString(CultureInfo.InvariantCulture);

    /// <summary>Задержка пересчёта счётчиков запуска; тесты выставляют 1 мс.</summary>
    public int RunCountsDelayMs
    {
        get => runCountsDelayMs;
        set => runCountsDelayMs = Math.Max(1, value);
    }

    public Task RefreshRunCountsAsync() => RefreshRunCountsCoreAsync(CancellationToken.None);

    void ScheduleRunCounts()
    {
        countsCts?.Cancel();
        countsCts?.Dispose();
        var cts = new CancellationTokenSource();
        countsCts = cts;
        _ = RefreshRunCountsAfterDelayAsync(cts.Token);
    }

    async Task RefreshRunCountsAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(RunCountsDelayMs, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await RefreshRunCountsCoreAsync(ct);
    }

    /// <summary>
    /// Read-only пересчёт «Существующие чанки» для блока «Запуск»: план без лимита и без
    /// диалогов, ничего не пишет.
    /// </summary>
    async Task RefreshRunCountsCoreAsync(CancellationToken ct)
    {
        int version = ++countsVersion;
        PresetManifest? manifest = Editor.Manifest;
        PresetEntry? entry = Editor.CurrentEntry;
        if (!HasWorld || !HasValidRange || manifest == null || entry == null)
        {
            RunExistingChunks = 0;
            return;
        }

        string root = entry.FolderPath;
        ChunkSpan span = CurrentSpan;
        string worldPath = home.WorldPath;
        try
        {
            PresetPlan plan = await Task.Run(
                () => PresetOperation.BuildPlan(root, manifest, span, worldPath, overwrite: true), ct);
            if (ct.IsCancellationRequested || version != countsVersion)
                return;
            RunExistingChunks = Math.Max(0, plan.SkipChunks + plan.OverwriteChunks);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            if (version == countsVersion)
                RunExistingChunks = 0;
        }
    }

    void UpdateCountsFromPlan(PresetPlan plan)
    {
        countsVersion++;
        RunExistingChunks = Math.Max(0, plan.SkipChunks + plan.OverwriteChunks);
        OnPropertyChanged(nameof(RunTotalChunks));
        OnPropertyChanged(nameof(RunTotalChunksText));
    }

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
            {
                StatusText = plan.Ok
                    ? GenerateNewWorld
                        ? "План готов. Новый мир будет создан при запуске: " + ResolvedNewWorldPath
                        : "План готов."
                    : "План содержит ошибки.";
            }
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
        if (!HasValidRange)
        {
            StatusText = "Проверьте диапазон: в полях есть неверные значения.";
            return (null, null);
        }

        long? limit = null;
        if (manifest.Runtime == PresetRuntime.Terrain)
        {
            (bool proceed, long? resolved) = await ResolveLimitAsync(CurrentSpan.Count, ct);
            if (!proceed)
            {
                StatusText = "План не построен: выбор лимита отменён.";
                return (null, null);
            }

            limit = resolved;
        }

        PresetPlan plan = await Task.Run(() => PresetOperation.BuildPlan(entry.FolderPath, manifest,
            CurrentSpan, home.WorldPath, Editor.OverwriteExisting, limit));
        LastPresetPlan = plan;
        PlanText = FormatPresetPlan(plan);
        UpdateCountsFromPlan(plan);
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

    public long ProgressCurrent
    {
        get => progressCurrent;
        private set
        {
            if (SetProperty(ref progressCurrent, value))
                OnPropertyChanged(nameof(ProgressCount));
        }
    }

    public long ProgressTotal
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

    /// <summary>«Сгенерировано: X из Y» — Y = чанки к созданию + перезаписи.</summary>
    public string ProgressCount =>
        "Сгенерировано: " + ProgressCurrent.ToString(CultureInfo.InvariantCulture)
        + " из " + ProgressTotal.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Создаёт папку нового мира и пишет мета-файлы через Core (WorldMetaService → OperationRunner).
    /// version добавляется одним файлом в тот же план: в WorldMetaEdit Core такого поля нет.
    /// </summary>
    async Task<bool> PrepareNewWorldAsync(CancellationToken ct)
    {
        string folder = ResolvedNewWorldPath;
        if (folder.Length == 0)
        {
            StatusText = "Выберите папку для нового мира.";
            return false;
        }

        bool exists = Directory.Exists(folder);
        bool nonEmpty = exists && Directory.EnumerateFileSystemEntries(folder).Any();
        if (nonEmpty)
        {
            bool overwrite = await dialogs.ConfirmAsync(
                "Новый мир",
                "Папка уже существует и не пуста:\n" + folder
                + "\n\nМета-файлы нового мира будут записаны поверх существующих. Продолжить?",
                ct, "Продолжить", danger: true);
            if (!overwrite)
            {
                StatusText = "Создание нового мира отменено.";
                return false;
            }
        }

        string seed = string.IsNullOrWhiteSpace(newWorldSeed) ? RandomSeedText() : newWorldSeed.Trim();
        string version = newWorldVersion.Trim();
        if (version.Contains('\r') || version.Contains('\n'))
        {
            StatusText = "Версия мира не должна содержать перевод строки.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(folder);
            var edit = new WorldMetaEdit
            {
                Mode = newWorldMode.ToString(),
                Seed = seed,
                // HUD (X, Z, Y) → мир (X, Y, Z) переводит Core.
                SpawnHud = new HudPoint(newSpawnX, newSpawnZ, newSpawnY)
            };
            OperationPlan plan = services.Meta.PlanMetaEdit(folder, edit);
            if (plan.Errors.Count == 0 && version.Length > 0)
            {
                string versionPath = Path.Combine(folder, WorldMetaNames.Version);
                plan.Files.Add(new OperationFile(
                    WorldMetaNames.Version,
                    File.Exists(versionPath) ? PlanAction.Overwrite : PlanAction.Create,
                    () => new UTF8Encoding(false).GetBytes(version)));
            }
            if (plan.Errors.Count > 0)
            {
                StatusText = "Мир не создан: " + string.Join("; ", plan.Errors);
                return false;
            }

            StatusText = "Создание нового мира…";
            OperationResult result = await Task.Run(
                () => services.Meta.ApplyMetaEdit(plan, edit, ct), ct);
            if (result.Status != "ok")
            {
                StatusText = "Мир не создан: " + string.Join("; ", result.Errors);
                return false;
            }

            NewWorldSeed = seed;
            // Сначала VM раздела (тесты без оболочки), затем оболочка: она обновит остальные разделы.
            home.WorldPath = folder;
            WorldPathChangeRequested?.Invoke(folder);
            // Мир создан: следующий запуск снова обычная генерация в выбранный мир.
            GenerateNewWorld = false;
            OnPropertyChanged(nameof(ResolvedNewWorldPath));
            OnPropertyChanged(nameof(NewWorldPathHint));
            StatusText = "Новый мир готов: " + folder;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException)
        {
            StatusText = "Мир не создан: " + exception.Message;
            return false;
        }
    }

    public async Task RunAsync()
    {
        if (!HasWorld || IsBusy)
            return;
        if (!HasValidRange)
        {
            StatusText = "Проверьте диапазон: в полях есть неверные значения.";
            return;
        }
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

            // 1) проверка имени пресета: конфликт → диалог переименования.
            string presetName = (manifest.Name ?? "").Trim();
            if (services.PresetService.NameExists(presetName, manifest.Id))
            {
                string? newName = await dialogs.RenamePresetAsync(presetName,
                    services.PresetService.FreeName(presetName), ct);
                if (newName is null)
                {
                    StatusText = "Переименование отменено.";
                    return;
                }
                if (!string.IsNullOrWhiteSpace(newName))
                {
                    if (Editor.IsEditable)
                        Editor.Name = newName;
                    else
                        manifest.Name = newName;
                }
            }

            // 2) текущий черновик поднимается в пользовательский пресет.
            if (Editor.IsDraft)
            {
                string draftId = Editor.CurrentDraftId;
                string newId = (manifest.Id ?? "").Trim();
                if (newId.Length == 0)
                    newId = draftId;
                if (string.IsNullOrWhiteSpace(draftId))
                {
                    StatusText = "Черновик не найден.";
                    return;
                }
                string draftName = (manifest.Name ?? "").Trim();
                if (string.IsNullOrWhiteSpace(draftName))
                    draftName = "Свой пресет";
                bool draftOverwrite = services.PresetService.UserPresetExists(newId);
                PresetEntry? promoted = services.PresetWorkspace.PromoteDraft(manifest, draftId,
                    newId, draftName, draftOverwrite, out _);
                if (promoted == null)
                {
                    StatusText = "Черновик не сохранён как пресет.";
                    return;
                }
                // PromoteDraft переносит папку черновика: удалять его отдельно не нужно.
                Editor.Load(promoted);
                PresetPicker.RefreshPresets();
                PresetPicker.SelectPreset(promoted.FolderPath);
                manifest = Editor.Manifest ?? manifest;
                entry = Editor.CurrentEntry;
                if (entry is null || manifest is null)
                {
                    StatusText = "Выберите пресет.";
                    return;
                }
            }

            if (GenerateNewWorld && !await PrepareNewWorldAsync(ct))
                return;
            Preview.Cancel();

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

            // Прогресс: знаменатель — чанки к созданию + перезаписи; пропуски не входят.
            StartProgress(plan.CreateChunks + plan.OverwriteChunks);
            var options = new PresetRunOptions
            {
                PresetRoot = entry.FolderPath,
                Manifest = manifest,
                WorldPath = home.WorldPath,
                Span = CurrentSpan,
                // null = значения пресета: terrain.seed/sunLevel или manifest.seed/defaultLight.
                Seed = null,
                DefaultLight = null,
                Limit = limit,
                Threads = Threads,
                OverwriteExisting = Editor.OverwriteExisting,
                Backup = ScriptBackupMode.Touched,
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
        if (!HasValidRange)
        {
            StatusText = "Проверьте диапазон: в полях есть неверные значения.";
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
                (bool proceed, long? resolved) = await ResolveLimitAsync(CurrentSpan.Count, ct);
                if (!proceed)
                    return;
                limit = resolved;
            }

            OperationResult result = await Task.Run(() => PresetOperation.Run(new PresetRunOptions
            {
                PresetRoot = entry.FolderPath,
                Manifest = manifest,
                WorldPath = home.WorldPath,
                Span = CurrentSpan,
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
        ProgressTotal = Math.Max(0, total);
        ProgressCurrent = 0;
        ProgressPercent = 0;
    }

    void ReportScriptProgress(ScriptProgress progress)
    {
        void Apply()
        {
            // Знаменатель фиксирован из плана: только чанки к созданию и перезаписи.
            if (ProgressTotal <= 0)
                return;
            ProgressCurrent = Math.Clamp(progress.DoneChunks, 0, ProgressTotal);
            ProgressPercent = Math.Clamp(100d * ProgressCurrent / ProgressTotal, 0, 100);
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }

    void FinishProgress()
    {
        ProgressCurrent = ProgressTotal;
        ProgressPercent = ProgressTotal > 0 ? 100 : 0;
    }

    void NotifyRunState()
    {
        OnPropertyChanged(nameof(CanBuildPlan));
        OnPropertyChanged(nameof(CanRun));
        ((AsyncRelayCommand)BuildPlanCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)ExactPlanCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)RunCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)SavePresetCommand).NotifyCanExecuteChanged();
        ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
    }

    public AsyncRelayCommand BuildPlanCommand { get; }
    public AsyncRelayCommand ExactPlanCommand { get; }
    public AsyncRelayCommand RunCommand { get; }
    public AsyncRelayCommand SavePresetCommand { get; }
    public ICommand CancelCommand { get; }
}
