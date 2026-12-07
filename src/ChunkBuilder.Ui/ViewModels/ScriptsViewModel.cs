using System.Collections;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Раздел «Генерация → Скрипты»: подключение папки/файла, проверка, слои и экземпляры,
/// параметры запуска, предупреждение по порогу, бэкап, прогресс и отмена.
/// Вычисления и запись выполняются существующими сервисами; UI только отображает
/// и передаёт выбранные значения.
/// </summary>
public sealed class ScriptsViewModel : ViewModelBase, IChunkRangeEditor
{
    private readonly HomeViewModel home;
    private readonly AppServices services;
    private readonly IDialogService dialogs;

    private CancellationTokenSource? runCts;
    private bool isCompiling;
    private bool isBusy;
    private string scriptsRoot = string.Empty;
    private string? entryFile;
    private string scriptsPath = string.Empty;
    private ScriptProgram? program;
    private bool compileOk;
    private int threshold;
    private int defaultLight = 1;
    private ScriptBackupOption? selectedBackupOption;
    private int seed;
    private bool overwriteExisting;
    private string statusText = "Подключите папку или файл скрипта.";
    private string planText = "План появится после выбора мира и проверки скриптов.";
    private string compileSummary = string.Empty;
    private string currentStep = string.Empty;
    private int progressCurrent;
    private int progressTotal;
    private double progressPercent;
    private OperationReportUi? lastReport;

    public ScriptsViewModel(HomeViewModel home, AppServices services, IDialogService dialogs)
    {
        this.home = home;
        this.services = services;
        this.dialogs = dialogs;

        BackupOptions = new[]
        {
            new ScriptBackupOption("Затронутые файлы", ScriptBackupMode.Touched),
            new ScriptBackupOption("Без бэкапа", ScriptBackupMode.None)
        };

        PickFolderCommand = new AsyncRelayCommand(PickFolderAsync);
        PickFileCommand = new AsyncRelayCommand(PickFileAsync);
        CompileCommand = new AsyncRelayCommand(CompileAsync, () => CanCompile);
        ClearScriptsCommand = new RelayCommand(ClearScripts, () => HasScripts && !IsBusy);
        RunCommand = new AsyncRelayCommand(RunAsync, () => CanRun);
        CancelCommand = new RelayCommand(() => runCts?.Cancel(), () => IsBusy);

        Refresh();
        home.PropertyChanged += OnHomePropertyChanged;
        services.Settings.SettingsChanged += _ => Dispatcher.UIThread.Post(Refresh);
        UpdatePlan();
    }

    public event Action? OperationCompleted;

    #region Источник скриптов

    public ICommand PickFolderCommand { get; }
    public ICommand PickFileCommand { get; }
    public AsyncRelayCommand CompileCommand { get; }
    public ICommand ClearScriptsCommand { get; }

    public bool HasScripts => scriptsRoot.Length > 0 || entryFile is not null;

    public string ScriptsPath
    {
        get => scriptsPath;
        private set => SetProperty(ref scriptsPath, value);
    }

    public string ScriptsKindText
    {
        get
        {
            if (entryFile is not null)
                return "Файл: " + Path.GetFileName(entryFile);
            if (scriptsRoot.Length > 0)
            {
                string name = new DirectoryInfo(scriptsRoot).Name;
                return "Папка: " + (name.Length > 0 ? name : scriptsRoot);
            }
            return string.Empty;
        }
    }

    public string ScriptsHint => OperatingSystem.IsAndroid()
        ? "Выберите папку или файл .cubic. Если система не даёт локальный путь, папка копируется во внутреннее хранилище приложения. Одиночный файл копируется без соседних модулей: для импортов выбирайте папку."
        : "Выберите папку со скриптами или отдельный файл .cubic. Рецепт ищется в корне папки.";

    public bool IsCompiling
    {
        get => isCompiling;
        private set
        {
            if (SetProperty(ref isCompiling, value))
                NotifyCanExecute();
        }
    }

    public string CompileSummary
    {
        get => compileSummary;
        private set => SetProperty(ref compileSummary, value);
    }

    #endregion

    #region Мир и диапазон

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

    #endregion

    #region Слои и экземпляры

    public ObservableCollection<ScriptLayerRow> Layers { get; } = new();
    public ObservableCollection<ScriptDiagnosticRow> Diagnostics { get; } = new();

    public bool HasLayers => Layers.Count > 0;
    public bool HasDiagnostics => Diagnostics.Count > 0;
    public bool HasDiagnosticErrors => Diagnostics.Any(d => d.IsError);
    public string DiagnosticsSummary => HasDiagnostics
        ? "Сообщений: " + Diagnostics.Count.ToString(CultureInfo.InvariantCulture)
        : "Диагностика пуста.";
    public string LayerCountText => "слоёв: " + Layers.Count.ToString(CultureInfo.InvariantCulture)
        + ", экземпляров: " + Layers.Sum(l => l.Instances.Count).ToString(CultureInfo.InvariantCulture);
    public bool IsManualRecipe => program?.RecipeIsManual == true;

    #endregion

    #region Параметры запуска

    public IReadOnlyList<ScriptBackupOption> BackupOptions { get; }

    public int Seed
    {
        get => seed;
        set
        {
            if (SetProperty(ref seed, value))
                UpdatePlan();
        }
    }

    public int DefaultLight
    {
        get => defaultLight;
        set
        {
            int next = Math.Clamp(value, 0, 15);
            if (SetProperty(ref defaultLight, next))
                UpdatePlan();
        }
    }

    public ScriptBackupOption? SelectedBackupOption
    {
        get => selectedBackupOption;
        set
        {
            if (SetProperty(ref selectedBackupOption, value))
                UpdatePlan();
        }
    }

    public bool OverwriteExisting
    {
        get => overwriteExisting;
        set
        {
            if (SetProperty(ref overwriteExisting, value))
                UpdatePlan();
        }
    }

    public int Threshold => threshold;

    public bool ShowThresholdWarning =>
        threshold > 0 && HasWorld && home.CurrentSpan.Count > threshold;

    public string ThresholdWarningText => ShowThresholdWarning
        ? "В диапазоне " + home.CurrentSpan.Count.ToString(CultureInfo.InvariantCulture)
          + " чанков, порог предупреждения — " + threshold.ToString(CultureInfo.InvariantCulture)
          + ". Запуск не блокируется, но может занять много времени."
        : string.Empty;

    #endregion

    #region План и выполнение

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

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
                return;
            NotifyCanExecute();
        }
    }

    public bool CanCompile => HasScripts && !IsBusy && !IsCompiling;
    public bool CanRun => HasWorld && compileOk && program is { Instances.Count: > 0 }
        && !IsBusy && !IsCompiling;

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

    public OperationReportUi? LastReport
    {
        get => lastReport;
        private set => SetProperty(ref lastReport, value);
    }

    public AsyncRelayCommand RunCommand { get; }
    public ICommand CancelCommand { get; }

    #endregion

    #region Действия

    private async Task PickFolderAsync()
    {
        try
        {
            string? path = await dialogs.ImportScriptsFolderAsync("Папка скриптов", CancellationToken.None);
            if (string.IsNullOrWhiteSpace(path))
                return;
            OpenScripts(path, isFolder: true);
            await CompileAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = "Не удалось открыть папку скриптов: " + ex.Message;
        }
    }

    private async Task PickFileAsync()
    {
        try
        {
            string? path = await dialogs.PickScriptFileAsync("Файл скрипта .cubic", CancellationToken.None);
            if (string.IsNullOrWhiteSpace(path))
                return;
            OpenScripts(path, isFolder: false);
            await CompileAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = "Не удалось открыть файл скрипта: " + ex.Message;
        }
    }

    /// <summary>Подключает папку скриптов или отдельный .cubic и сбрасывает прошлый результат проверки.</summary>
    public void OpenScripts(string path, bool isFolder)
    {
        scriptsPath = path;
        if (isFolder)
        {
            scriptsRoot = path;
            entryFile = null;
        }
        else
        {
            entryFile = path;
            scriptsRoot = Path.GetDirectoryName(path) ?? string.Empty;
        }

        program = null;
        compileOk = false;
        CompileSummary = string.Empty;
        Diagnostics.Clear();
        Layers.Clear();
        OnPropertyChanged(nameof(HasScripts));
        OnPropertyChanged(nameof(ScriptsPath));
        OnPropertyChanged(nameof(ScriptsKindText));
        OnPropertyChanged(nameof(HasLayers));
        OnPropertyChanged(nameof(HasDiagnostics));
        OnPropertyChanged(nameof(HasDiagnosticErrors));
        OnPropertyChanged(nameof(DiagnosticsSummary));
        OnPropertyChanged(nameof(LayerCountText));
        OnPropertyChanged(nameof(IsManualRecipe));
        StatusText = "Скрипты подключены. Проверка…";
        UpdatePlan();
        NotifyCanExecute();
    }

    private void ClearScripts()
    {
        scriptsRoot = string.Empty;
        entryFile = null;
        scriptsPath = string.Empty;
        program = null;
        compileOk = false;
        CompileSummary = string.Empty;
        Diagnostics.Clear();
        Layers.Clear();
        OnPropertyChanged(nameof(HasScripts));
        OnPropertyChanged(nameof(ScriptsPath));
        OnPropertyChanged(nameof(ScriptsKindText));
        OnPropertyChanged(nameof(HasLayers));
        OnPropertyChanged(nameof(HasDiagnostics));
        OnPropertyChanged(nameof(HasDiagnosticErrors));
        OnPropertyChanged(nameof(DiagnosticsSummary));
        OnPropertyChanged(nameof(LayerCountText));
        OnPropertyChanged(nameof(IsManualRecipe));
        StatusText = "Скрипты отключены.";
        UpdatePlan();
        NotifyCanExecute();
    }

    /// <summary>Проверяет подключённые скрипты и заполняет слои, экземпляры и диагностику.</summary>
    public async Task CompileAsync()
    {
        if (!HasScripts)
        {
            StatusText = "Сначала выберите папку или файл скрипта.";
            return;
        }

        IsCompiling = true;
        StatusText = "Проверка скриптов…";
        try
        {
            var options = new ScriptCompileOptions
            {
                ScriptRoot = scriptsRoot,
                EntryFile = entryFile
            };
            ScriptCompileResult result = await Task.Run(() => ScriptCompiler.Compile(options));
            ApplyCompileResult(result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException or ArgumentException)
        {
            program = null;
            compileOk = false;
            Diagnostics.Clear();
            Layers.Clear();
            OnPropertyChanged(nameof(HasDiagnostics));
            OnPropertyChanged(nameof(HasDiagnosticErrors));
            OnPropertyChanged(nameof(DiagnosticsSummary));
            OnPropertyChanged(nameof(HasLayers));
            OnPropertyChanged(nameof(LayerCountText));
            StatusText = "Ошибка проверки: " + ex.Message;
            UpdatePlan();
            NotifyCanExecute();
        }
        finally
        {
            IsCompiling = false;
        }
    }

    private void ApplyCompileResult(ScriptCompileResult result)
    {
        Diagnostics.Clear();
        foreach (ScriptDiagnostic diagnostic in result.Diagnostics)
            Diagnostics.Add(new ScriptDiagnosticRow(diagnostic));

        OnPropertyChanged(nameof(HasDiagnostics));
        OnPropertyChanged(nameof(HasDiagnosticErrors));
        OnPropertyChanged(nameof(DiagnosticsSummary));

        if (!result.Ok || result.Program is null)
        {
            program = null;
            compileOk = false;
            Layers.Clear();
            OnPropertyChanged(nameof(HasLayers));
            OnPropertyChanged(nameof(LayerCountText));
            OnPropertyChanged(nameof(IsManualRecipe));

            int errors = result.Diagnostics.Count(d => d.Severity == ScriptSeverity.Error);
            StatusText = errors > 0
                ? "Проверка не пройдена: ошибок " + errors.ToString(CultureInfo.InvariantCulture) + "."
                : "Проверка не пройдена.";
            UpdatePlan();
            NotifyCanExecute();
            return;
        }

        program = result.Program;
        compileOk = true;
        BuildLayers(program);
        CompileSummary = LayerCountText;
        StatusText = program.Instances.Count > 0
            ? "Проверка пройдена. " + LayerCountText + "."
            : "Проверка пройдена, но экземпляров нет: добавьте генераторы или рецепт.";
        UpdatePlan();
        NotifyCanExecute();
    }

    private void BuildLayers(ScriptProgram compiled)
    {
        Layers.Clear();
        foreach (string layerName in compiled.Layers)
        {
            var instances = new List<ScriptInstanceRow>();
            foreach (ScriptInstance instance in compiled.Instances)
            {
                if (!string.Equals(instance.Layer, layerName, StringComparison.Ordinal))
                    continue;

                GeneratorDescriptor? descriptor = compiled.Generators.FirstOrDefault(
                    g => string.Equals(g.QualifiedName, instance.Generator, StringComparison.Ordinal));
                instances.Add(BuildInstance(instance, descriptor));
            }

            Layers.Add(new ScriptLayerRow(layerName, Layers.Count, instances));
        }

        OnPropertyChanged(nameof(HasLayers));
        OnPropertyChanged(nameof(LayerCountText));
        OnPropertyChanged(nameof(IsManualRecipe));
    }

    private static ScriptInstanceRow BuildInstance(ScriptInstance instance, GeneratorDescriptor? descriptor)
    {
        var parameters = new List<ScriptParameterRow>();
        if (descriptor is not null)
        {
            foreach (ParameterDescriptor parameter in descriptor.Parameters)
            {
                object? value = instance.Parameters.TryGetValue(parameter.Name, out object? overridden)
                    ? overridden
                    : parameter.Default;
                parameters.Add(new ScriptParameterRow(parameter.Name, parameter.Type, FormatValue(value)));
            }
        }
        else
        {
            foreach (KeyValuePair<string, object?> pair in instance.Parameters
                         .OrderBy(p => p.Key, StringComparer.Ordinal))
                parameters.Add(new ScriptParameterRow(pair.Key, GuessType(pair.Value), FormatValue(pair.Value)));
        }

        return new ScriptInstanceRow(
            instance.Name,
            instance.Generator,
            instance.Layer,
            descriptor?.Radius ?? 0,
            descriptor?.StateMode ?? "chunk",
            descriptor?.Isolated ?? false,
            parameters);
    }

    private static string GuessType(object? value) => value switch
    {
        null => "значение",
        bool => "bool",
        string => "string",
        IReadOnlyDictionary<string, object?> => "dict",
        IDictionary => "dict",
        IEnumerable => "list",
        _ => "number"
    };

    private static string FormatValue(object? value)
    {
        switch (value)
        {
            case null:
                return "ничто";
            case bool boolean:
                return boolean ? "истина" : "ложь";
            case string text:
                return "\"" + text + "\"";
            case IReadOnlyDictionary<string, object?> dictionary:
                return "{" + string.Join(", ", dictionary.Select(pair => pair.Key + ": " + FormatValue(pair.Value))) + "}";
            case IDictionary dictionary:
                return "{" + string.Join(", ", dictionary.Keys.Cast<object>()
                    .Select(key => FormatValue(key) + ": " + FormatValue(dictionary[key]))) + "}";
            case IEnumerable sequence:
                return "[" + string.Join(", ", sequence.Cast<object?>().Select(FormatValue)) + "]";
            case IFormattable formattable:
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            default:
                return value.ToString() ?? string.Empty;
        }
    }

    /// <summary>Запускает скриптовую генерацию по диапазону мира.</summary>
    public async Task RunAsync()
    {
        if (!CanRun || program is null)
            return;

        ChunkSpan span = home.CurrentSpan;
        long planned = span.Count;
        ScriptBackupMode backup = selectedBackupOption?.Mode ?? ScriptBackupMode.Touched;

        if (threshold > 0 && planned > threshold)
        {
            ScriptBackupMode? choice = await dialogs.ConfirmScriptBackupAsync(planned, threshold, CancellationToken.None);
            if (choice is null)
            {
                StatusText = "Операция отменена.";
                return;
            }
            backup = choice.Value;
        }

        if (overwriteExisting)
        {
            bool confirmed = await dialogs.ConfirmAsync(
                "Скриптовая генерация",
                "Перезаписать существующие чанки?\n\n" + PlanSummary(planned),
                CancellationToken.None, "Запустить", danger: true);
            if (!confirmed)
            {
                StatusText = "Операция отменена пользователем.";
                return;
            }
        }

        runCts?.Dispose();
        runCts = new CancellationTokenSource();
        CancellationToken ct = runCts.Token;
        try
        {
            IsBusy = true;
            StartProgress(planned);
            StatusText = "Скриптовая генерация…";

            var options = new ScriptRunOptions
            {
                ScriptRoot = scriptsRoot,
                EntryFile = entryFile,
                WorldPath = home.WorldPath,
                Span = span,
                Seed = Seed,
                OverwriteExisting = OverwriteExisting,
                Backup = backup,
                DefaultLight = DefaultLight,
                CancellationToken = ct,
                Progress = new Progress<ScriptProgress>(ReportProgress),
                DryRun = false,
                DataPaths = services.DataPaths
            };

            OperationResult result = await Task.Run(() => ScriptOperation.Run(options), ct);
            LastReport = BuildReport(result, planned);
            StatusText = "Скрипты: " + result.Status;
            FinishProgress();
            await dialogs.ShowReportAsync(LastReport, CancellationToken.None);
            OperationCompleted?.Invoke();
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

    private OperationReportUi BuildReport(OperationResult result, long planned)
    {
        var warnings = new List<string>
        {
            "Диапазон: " + planned.ToString(CultureInfo.InvariantCulture) + " чанков."
        };
        warnings.AddRange(result.Warnings);

        string description =
            "Записано: " + result.Written.ToString(CultureInfo.InvariantCulture)
            + ", ошибок: " + result.Failed.ToString(CultureInfo.InvariantCulture)
            + ", отменено: " + result.Cancelled.ToString(CultureInfo.InvariantCulture) + ".";

        return new OperationReportUi("Скрипты", result.Status, description,
            result.NotWritten, warnings, result.Errors, result.BackupPath, result.OpId);
    }

    private void StartProgress(long total)
    {
        ProgressTotal = (int)Math.Max(1, Math.Min(int.MaxValue, total));
        ProgressCurrent = 0;
        ProgressPercent = 0;
        CurrentStep = string.Empty;
    }

    private void ReportProgress(ScriptProgress progress)
    {
        int total = progress.TotalChunks > 0 ? progress.TotalChunks : ProgressTotal;
        ProgressTotal = Math.Max(1, total);
        ProgressCurrent = Math.Clamp(progress.DoneChunks, 0, ProgressTotal);
        ProgressPercent = Math.Clamp(100d * ProgressCurrent / ProgressTotal, 0, 100);
        CurrentStep = string.IsNullOrEmpty(progress.CurrentInstance)
            ? "Слой: " + progress.CurrentLayer
            : "Слой: " + progress.CurrentLayer + " · " + progress.CurrentInstance;
    }

    private void FinishProgress()
    {
        ProgressCurrent = ProgressTotal;
        ProgressPercent = 100;
        CurrentStep = string.Empty;
    }

    #endregion

    #region Служебное

    /// <summary>Перечитывает порог, свет и политику бэкапа из настроек.</summary>
    public void Refresh()
    {
        Settings current = services.Settings.GetCurrent();
        threshold = current.ScriptChunkWarningThreshold;
        defaultLight = Math.Clamp(current.ScriptDefaultLight, 0, 15);
        ScriptBackupMode mode = ParseBackup(current.ScriptBackupMode);
        selectedBackupOption = BackupOptions.FirstOrDefault(option => option.Mode == mode) ?? BackupOptions[0];

        OnPropertyChanged(nameof(Threshold));
        OnPropertyChanged(nameof(DefaultLight));
        OnPropertyChanged(nameof(SelectedBackupOption));
        OnPropertyChanged(nameof(ShowThresholdWarning));
        OnPropertyChanged(nameof(ThresholdWarningText));
        UpdatePlan();
    }

    private static ScriptBackupMode ParseBackup(string? value) =>
        string.Equals(value, "none", StringComparison.OrdinalIgnoreCase)
            ? ScriptBackupMode.None
            : ScriptBackupMode.Touched;

    private void OnHomePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null)
            return;

        if (args.PropertyName is nameof(HomeViewModel.WorldPath))
        {
            OnPropertyChanged(nameof(WorldPath));
            OnPropertyChanged(nameof(HasWorld));
            OnPropertyChanged(nameof(WorldName));
            OnPropertyChanged(nameof(CanRun));
            OnPropertyChanged(nameof(ShowThresholdWarning));
            OnPropertyChanged(nameof(ThresholdWarningText));
            UpdatePlan();
            NotifyCanExecute();
            return;
        }

        if (args.PropertyName is nameof(HomeViewModel.FromXText) or nameof(HomeViewModel.FromYText)
            or nameof(HomeViewModel.FromZText) or nameof(HomeViewModel.ToXText)
            or nameof(HomeViewModel.ToYText) or nameof(HomeViewModel.ToZText)
            or nameof(HomeViewModel.ToIsEmpty))
        {
            OnPropertyChanged(args.PropertyName);
            OnPropertyChanged(nameof(ChunkCountText));
            OnPropertyChanged(nameof(ShowThresholdWarning));
            OnPropertyChanged(nameof(ThresholdWarningText));
            UpdatePlan();
        }
    }

    private void UpdatePlan()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Мир: " + (HasWorld ? WorldName : "не выбран"));
        if (HasWorld)
        {
            sb.AppendLine("Чанков в диапазоне: "
                + home.CurrentSpan.Count.ToString(CultureInfo.InvariantCulture));
        }
        sb.AppendLine("Слоёв: " + Layers.Count.ToString(CultureInfo.InvariantCulture)
            + ", экземпляров: " + Layers.Sum(l => l.Instances.Count).ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Рецепт: " + (IsManualRecipe ? "ручной" : "авторежим"));
        sb.AppendLine("Seed: " + Seed.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Свет по умолчанию: " + DefaultLight.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Бэкап: " + (SelectedBackupOption?.Label ?? "—"));
        sb.AppendLine("Перезапись существующих: " + (OverwriteExisting ? "да" : "нет (skip)"));
        PlanText = sb.ToString().TrimEnd();
    }

    private string PlanSummary(long planned)
    {
        return "Диапазон: " + planned.ToString(CultureInfo.InvariantCulture) + " чанков.\n"
            + "Слоёв: " + Layers.Count.ToString(CultureInfo.InvariantCulture)
            + ", экземпляров: " + Layers.Sum(l => l.Instances.Count).ToString(CultureInfo.InvariantCulture) + ".\n"
            + "Seed: " + Seed.ToString(CultureInfo.InvariantCulture)
            + ", свет по умолчанию: " + DefaultLight.ToString(CultureInfo.InvariantCulture) + ".\n"
            + "Бэкап: " + (SelectedBackupOption?.Label ?? "—") + ".";
    }

    private void NotifyCanExecute()
    {
        OnPropertyChanged(nameof(CanCompile));
        OnPropertyChanged(nameof(CanRun));
        CompileCommand.NotifyCanExecuteChanged();
        RunCommand.NotifyCanExecuteChanged();
        ((RelayCommand)ClearScriptsCommand).NotifyCanExecuteChanged();
        ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
    }

    #endregion
}
