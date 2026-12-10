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
        SelectConflictPolicyCommand = new RelayCommand<string?>(policy =>
        {
            bool overwrite = string.Equals(policy, "overwrite", StringComparison.Ordinal);
            if (Editor.OverwriteExisting == overwrite)
            {
                // Повторный клик не должен снимать отметку у выбранного варианта.
                OnPropertyChanged(nameof(OverwriteExisting));
                OnPropertyChanged(nameof(SkipExisting));
                return;
            }
            Editor.OverwriteExisting = overwrite;
        });

        newWorldName = RandomWorldName();
        newWorldSeed = RandomSeedText();
        newWorldMode = RandomWorldMode();

        PresetPicker.SelectionChanged += OnPresetSelected;
        PresetPicker.OpenFolderRequested += path => OpenFolderRequested?.Invoke(path);
        Editor.ManifestChanged += OnEditorChanged;
        Editor.DraftSaved += _ => PresetPicker.RefreshDrafts();
        Editor.PresetListChanged += folder =>
        {
            PresetPicker.RefreshPresets();
            if (folder != null)
                PresetPicker.SelectPreset(folder);
            UpdateRunSummary();
        };
        home.PropertyChanged += OnHomePropertyChanged;
        services.Settings.SettingsChanged += _ =>
        {
            OnPropertyChanged(nameof(Threads));
            OnPropertyChanged(nameof(ThreadsText));
        };

        if (PresetPicker.SelectedEntry != null)
            Editor.Load(PresetPicker.SelectedEntry);
        UpdateRunSummary();
    }

    // ---------------------------------------------------------------- подразделы

    public PresetPickerViewModel PresetPicker { get; }
    public PresetEditorViewModel Editor { get; }
    public ScriptPreviewViewModel Preview { get; }

    // Диапазон чанков для раздела «Генерация»: сохраняется между сменой разделов.
    public ChunkRangeViewModel ChunkRange { get; }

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

    // ---------------------------------------------------------------- новый мир

    public ICommand SelectNewWorldModeCommand { get; }
    public ICommand RandomizeNewWorldSeedCommand { get; }
    public ICommand SelectConflictPolicyCommand { get; }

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
            UpdateRunSummary();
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
            UpdateRunSummary();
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
    public bool OverwriteExisting => Editor.OverwriteExisting;
    public bool SkipExisting => !Editor.OverwriteExisting;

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
        PresetPicker.Refresh();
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

    /// <summary>Режим terrain-пресета: значения узла главнее старого блока terrain.</summary>
    static GenerationMode? TerrainModeOf(PresetManifest manifest)
        => manifest.Layers
               .SelectMany(layer => layer.Nodes)
               .FirstOrDefault(node => node.Kind == PresetNodeKind.Terrain)?.Terrain?.Mode
           ?? manifest.Terrain?.Mode;

    async Task<bool> ConfirmRunAsync(PresetPlan plan, PresetManifest manifest, CancellationToken ct)
    {
        string summary = PlanSummary(plan);
        if (GenerateNewWorld)
            summary = "Новый мир: " + ResolvedNewWorldPath + "\n" + summary;
        if (manifest.Runtime == PresetRuntime.Terrain && TerrainModeOf(manifest) == GenerationMode.Beautiful)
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
            string newWorld = GenerateNewWorld ? "\nНовый мир: " + ResolvedNewWorldPath : "";
            return "Пресет: " + manifest.Name + " (" + (Editor.IsTerrain ? "рельеф" : "скрипты") + ")\n"
                + "Диапазон: " + CurrentSpan.Count.ToString(CultureInfo.InvariantCulture) + " чанков.\n"
                + "Seed: " + seed.ToString(CultureInfo.InvariantCulture)
                + ", свет: " + light.ToString(CultureInfo.InvariantCulture)
                + ", перезапись: " + (Editor.OverwriteExisting ? "да" : "нет") + "."
                + newWorld;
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
        OnPropertyChanged(nameof(OverwriteExisting));
        OnPropertyChanged(nameof(SkipExisting));
        OnPropertyChanged(nameof(ResolvedNewWorldPath));
        OnPropertyChanged(nameof(NewWorldPathHint));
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
