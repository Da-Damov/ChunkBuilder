using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Вкладка «Создать»: редактор мета-файлов мира и настройки шаблона. Генерации чанков нет.
/// Все чтения/записи идут через Core (WorldMetaService → OperationRunner); UI только
/// собирает WorldMetaEdit из полей и показывает уже готовый OperationPlan/OperationResult.
/// Список шаблонов должен прийти из Core WorldTemplatesService; здесь нет выдуманных шаблонов.
/// </summary>
public sealed class CreateViewModel : ViewModelBase
{
    readonly AppServices services;
    readonly IDialogService dialogs;
    readonly Func<CancellationToken> tokenProvider;
    OperationRunner? attachedRunner;
    OperationPlan? previewPlan;
    OperationResult? lastResult;
    HudPoint? currentSpawnHud;
    List<TemplateInfo> coreTemplates;
    bool isBusy;
    string worldFolder = string.Empty;
    string worldName = string.Empty;
    string seed = string.Empty;
    string timeText = WorldMetaReader.DefaultTime.ToString("R", CultureInfo.InvariantCulture);
    string previewText = string.Empty;
    string existingMetaText = string.Empty;
    string status = string.Empty;
    string lighting = Settings.CreateDefault().DefaultLighting;
    int spawnX, spawnY = 64, spawnZ;
    int beds, plants;
    int bufferChunks = Settings.CreateDefault().BufferChunks;
    bool killLayerEnabled = Settings.CreateDefault().KillLayerEnabled;

    public CreateViewModel(AppServices services, IDialogService dialogs, Func<CancellationToken> tokenProvider)
    {
        this.services = services;
        this.dialogs = dialogs;
        this.tokenProvider = tokenProvider;

        Modes = Enum.GetValues<WorldMode>().ToList();
        LightingModes = AirLights.All.Select(light => light.Name).ToList();
        coreTemplates = services.Templates.ListTemplates();

        PreviewCommand = new RelayCommand(BuildPreview, () => !isBusy);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => CanApply);
        CancelCommand = new RelayCommand(() => CancelRequested?.Invoke());
        PickWorldFolderCommand = new RelayCommand(() => WorldFolderPickRequested?.Invoke());
        ImportArchiveCommand = new AsyncRelayCommand(ImportArchiveAsync, () => !isBusy);
        ExportArchiveCommand = new AsyncRelayCommand(ExportArchiveAsync, () => !isBusy && HasWorldFolder);
        UseCurrentSpawnCommand = new RelayCommand(UseCurrentSpawn, () => HasCurrentSpawn && !isBusy);
        SelectModeCommand = new RelayCommand<WorldMode?>(value =>
        {
            if (value is WorldMode selected) Mode = selected;
        });

        LoadSettings();
        AttachRunner();
        services.Settings.SettingsChanged += OnSettingsChanged;
        services.Templates.TemplatesChanged += OnTemplatesChanged;
        status = "Укажите папку мира и seed, затем нажмите «Предпросмотр».";
    }

    public event Action? WorldFolderPickRequested;
    public event Action? CancelRequested;
    public event Action<string, int>? ProgressStarted;
    public event Action<double, int, int>? ProgressChanged;
    public event Action? ProgressFinished;
    public event Action? OperationCompleted;
    public event Action<string>? ToastRequested;
    public event Action? TemplatesChanged;

    public ICommand PreviewCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand PickWorldFolderCommand { get; }
    public ICommand ImportArchiveCommand { get; }
    public ICommand ExportArchiveCommand { get; }
    public ICommand UseCurrentSpawnCommand { get; }
    public ICommand SelectModeCommand { get; }

    public IReadOnlyList<WorldMode> Modes { get; }
    public IReadOnlyList<string> LightingModes { get; }

    /// <summary>Каталог шаблонов Core; служебный пункт «Свой» добавляет представление.</summary>
    public IReadOnlyList<TemplateInfo> CoreTemplates => coreTemplates;

    public string WorldFolder
    {
        get => worldFolder;
        set
        {
            string normalized = value?.Trim() ?? string.Empty;
            if (!SetProperty(ref worldFolder, normalized))
                return;
            OnPropertyChanged(nameof(HasWorldFolder));
            ((AsyncRelayCommand)ExportArchiveCommand).NotifyCanExecuteChanged();
            InvalidatePreview();
            LoadMeta();
        }
    }

    public bool HasWorldFolder => worldFolder.Length > 0;

    /// <summary>Отображаемое имя; путь мира задаёт пользователь, автоискателя нет.</summary>
    public string WorldName
    {
        get => worldName;
        set => SetProperty(ref worldName, value?.Trim() ?? string.Empty);
    }

    public string Seed
    {
        get => seed;
        set
        {
            if (SetProperty(ref seed, value ?? string.Empty))
                InvalidatePreview();
        }
    }

    public WorldMode Mode
    {
        get => mode;
        set
        {
            if (SetProperty(ref mode, value))
                InvalidatePreview();
        }
    }
    WorldMode mode = WorldMode.Story;

    public string TimeText
    {
        get => timeText;
        set
        {
            if (SetProperty(ref timeText, value ?? string.Empty))
                InvalidatePreview();
        }
    }

    public int SpawnX
    {
        get => spawnX;
        set { if (SetProperty(ref spawnX, value)) InvalidatePreview(); }
    }

    public int SpawnY
    {
        get => spawnY;
        set { if (SetProperty(ref spawnY, value)) InvalidatePreview(); }
    }

    public int SpawnZ
    {
        get => spawnZ;
        set { if (SetProperty(ref spawnZ, value)) InvalidatePreview(); }
    }

    public int Beds
    {
        get => beds;
        set { if (SetProperty(ref beds, value)) InvalidatePreview(); }
    }

    public int Plants
    {
        get => plants;
        set { if (SetProperty(ref plants, value)) InvalidatePreview(); }
    }

    public int BufferChunks
    {
        get => bufferChunks;
        set
        {
            if (!SetProperty(ref bufferChunks, Math.Clamp(value, 0, 32)))
                return;
            services.Settings.Update(s => s.BufferChunks = bufferChunks);
            OnPropertyChanged(nameof(BufferLabel));
        }
    }

    public string BufferLabel => "Воздушный буфер вокруг постройки: "
        + bufferChunks.ToString(CultureInfo.InvariantCulture) + " чанк(ов)";

    public bool KillLayerEnabled
    {
        get => killLayerEnabled;
        set
        {
            if (SetProperty(ref killLayerEnabled, value))
                services.Settings.Update(s => s.KillLayerEnabled = value);
        }
    }

    /// <summary>Толщина защитного слоя фиксирована в Core; поле ввода не дублирует её.</summary>
    public string KillLayerNote => "Фиксированный слой: 1 чанк";

    public string Lighting
    {
        get => lighting;
        set
        {
            string next = string.IsNullOrWhiteSpace(value) ? Settings.CreateDefault().DefaultLighting : value.Trim();
            if (SetProperty(ref lighting, next))
                services.Settings.Update(s => s.DefaultLighting = next);
        }
    }

    public string PreviewText
    {
        get => previewText;
        private set => SetProperty(ref previewText, value);
    }

    public bool HasPreview => previewText.Length > 0;

    /// <summary>Прочитанные Core-значения текущего мира, только для показа до правки.</summary>
    public string ExistingMetaText
    {
        get => existingMetaText;
        private set => SetProperty(ref existingMetaText, value);
    }

    public bool HasMeta => existingMetaText.Length > 0;

    public OperationResult? LastResult
    {
        get => lastResult;
        private set => SetProperty(ref lastResult, value);
    }

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public bool HasStatus => status.Length > 0;

    public bool HasCurrentSpawn => currentSpawnHud.HasValue;

    public string CurrentSpawnText => currentSpawnHud is { } hud
        ? $"HUD (X, Y, Z): {hud.ScreenX}, {hud.ScreenY}, {hud.ScreenZ}"
        : string.Empty;

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
                return;
            ((RelayCommand)PreviewCommand).NotifyCanExecuteChanged();
            ((AsyncRelayCommand)ApplyCommand).NotifyCanExecuteChanged();
            ((AsyncRelayCommand)ImportArchiveCommand).NotifyCanExecuteChanged();
            ((AsyncRelayCommand)ExportArchiveCommand).NotifyCanExecuteChanged();
            ((RelayCommand)UseCurrentSpawnCommand).NotifyCanExecuteChanged();
        }
    }

    public bool CanApply => !isBusy && previewPlan is not null
                            && previewPlan.Errors.Count == 0 && previewPlan.ActionableCount > 0;

    public bool IsAndroid => OperatingSystem.IsAndroid();

    public void SetWorldFolder(string path)
    {
        WorldFolder = path;
        WorldName = string.IsNullOrWhiteSpace(path) ? string.Empty : WorldPaths.WorldName(path);
    }

    /// <summary>Применить мета-настройки шаблона из Core. chank-генерации нет.</summary>
    public void ApplyTemplate(TemplateInfo? template)
    {
        if (template is null)
            return;
        if (WorldMetaReader.IsValidMode(template.Mode)
            && Enum.TryParse(template.Mode, ignoreCase: true, out WorldMode parsed))
            Mode = parsed;
        BufferChunks = Math.Clamp(template.BufferChunks, 0, WorldTemplatesService.MaxBufferChunks);
        KillLayerEnabled = template.HasKillLayer;
        Status = "Шаблон «" + template.Name + "»: режим/буфер/слой применены. Seed и спавн задайте вручную.";
    }

    public void UseCurrentSpawn()
    {
        if (currentSpawnHud is not { } hud)
            return;
        SpawnX = hud.ScreenX;
        SpawnY = hud.ScreenY;
        SpawnZ = hud.ScreenZ;
        Status = "Спавн подставлен из last.pos через Core (HUD → мир).";
    }

    /// <summary>Перечитать настройки, каталог шаблонов и мета-файлы после смены мира/операции.</summary>
    public void Refresh()
    {
        services.Templates.Refresh();
        LoadSettings();
        AttachRunner();
        LoadMeta();
    }

    void BuildPreview()
    {
        if (!TryBuildEdit(out WorldMetaEdit edit, out string error))
        {
            ClearPreview();
            Status = error;
            ToastRequested?.Invoke(error);
            return;
        }

        try
        {
            OperationPlan plan = services.Meta.PlanMetaEdit(worldFolder, edit);
            previewPlan = plan;
            PreviewText = PlanPreviewFormatter.Format(plan.ToDto());
            OnPropertyChanged(nameof(HasPreview));
            Status = plan.Errors.Count > 0
                ? "План отклонён: " + string.Join("; ", plan.Errors)
                : "План готов: " + plan.ActionableCount.ToString(CultureInfo.InvariantCulture) + " файл(ов).";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ClearPreview();
            Status = "Не удалось построить план: " + ex.Message;
            ToastRequested?.Invoke(Status);
        }
        finally
        {
            ((AsyncRelayCommand)ApplyCommand).NotifyCanExecuteChanged();
        }
    }

    async Task ApplyAsync()
    {
        if (isBusy || previewPlan is null || previewPlan.Errors.Count != 0)
            return;
        if (!TryBuildEdit(out WorldMetaEdit edit, out string error))
        {
            Status = error;
            ToastRequested?.Invoke(error);
            return;
        }

        string warning = Directory.Exists(worldFolder)
                         && Directory.EnumerateFileSystemEntries(worldFolder).Any()
            ? "\n\nПапка не пуста: существующие файлы будут перезаписаны. Core создаст бэкап."
            : string.Empty;
        bool confirmed = await dialogs.ConfirmAsync(
            "Запись мета-файлов",
            PreviewText + warning + "\n\nПродолжить?",
            CancellationToken.None,
            "Записать",
            danger: true);
        if (!confirmed)
        {
            Status = "Запись отменена пользователем.";
            return;
        }

        OperationPlan plan = previewPlan;
        IsBusy = true;
        Status = "Запись мета-файлов…";
        ProgressStarted?.Invoke("Мета-файлы мира", Math.Max(1, plan.ActionableCount));

        // StartProgress пересоздаёт CTS: токен берём после события, как в HomeViewModel.
        CancellationToken ct = tokenProvider();
        var progress = new Progress<OperationProgress>(ReportProgress);
        IReadOnlyList<string> files = plan.Files.Select(f => f.RelativePath).ToList();

        try
        {
            OperationResult result = await Task.Run(
                () => services.Meta.ApplyMetaEdit(plan, edit, ct, progress), ct);

            Status = result.Status == "ok"
                ? "Мета-файлы записаны: " + result.Written.ToString(CultureInfo.InvariantCulture) + " файл(ов)."
                : "Мета-файлы: " + result.Status + ". " + string.Join("; ", result.Errors);
            ToastRequested?.Invoke("Мета-файлы: " + result.Status);
            await dialogs.ShowReportAsync(PlanPreviewFormatter.ToReport(result, files), CancellationToken.None);
            OperationCompleted?.Invoke();

            ClearPreview();
            LoadMeta();
        }
        catch (OperationCanceledException)
        {
            Status = "Запись отменена.";
            ToastRequested?.Invoke(Status);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка записи: " + ex.Message;
            ToastRequested?.Invoke(Status);
        }
        finally
        {
            IsBusy = false;
            ProgressFinished?.Invoke();
        }
    }

    /// <summary>Android SAF: архив .zip → приватный каталог → обычный путь для Core.</summary>
    async Task ImportArchiveAsync()
    {
        if (isBusy)
            return;

        Stream? stream = await dialogs.PickFileStreamAsync("Архив мира (.zip)", "*.zip",
            CancellationToken.None);
        if (stream is null)
            return;

        IsBusy = true;
        Status = "Распаковка архива мира…";
        ProgressStarted?.Invoke("Импорт мира из архива", 1);
        CancellationToken ct = tokenProvider();
        var progress = new Progress<OperationProgress>(ReportProgress);
        string root = WorldWorkspace.CreateImportRoot("world");

        try
        {
            await using (stream)
            {
                await Task.Run(
                    () => WorldTransfer.UnpackFromStream(stream, root, false, progress, ct), ct);
            }
            SetWorldFolder(root);
            Status = "Мир распакован в приватный каталог: " + root;
            ToastRequested?.Invoke("Архив мира распакован.");
            OperationCompleted?.Invoke();
        }
        catch (OperationCanceledException)
        {
            Status = "Распаковка отменена.";
            ToastRequested?.Invoke(Status);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка распаковки: " + ex.Message;
            ToastRequested?.Invoke(Status);
        }
        finally
        {
            IsBusy = false;
            ProgressFinished?.Invoke();
        }
    }

    async Task ExportArchiveAsync()
    {
        if (isBusy || !HasWorldFolder)
            return;

        string folder = worldFolder;
        Stream? stream = await dialogs.SaveWorldArchiveStreamAsync(
            WorldPaths.WorldName(folder) + ".zip", CancellationToken.None);
        if (stream is null)
            return;

        IsBusy = true;
        Status = "Упаковка мира в архив…";
        ProgressStarted?.Invoke("Экспорт мира в архив", 1);
        CancellationToken ct = tokenProvider();
        var progress = new Progress<OperationProgress>(ReportProgress);

        try
        {
            await using (stream)
            {
                WorldTransferResult result = await Task.Run(
                    () => WorldTransfer.PackToStream(folder, stream, progress, ct), ct);
                Status = "Архив записан: " + result.Files.ToString(CultureInfo.InvariantCulture)
                         + " файл(ов), " + result.Bytes.ToString(CultureInfo.InvariantCulture) + " байт.";
            }
            ToastRequested?.Invoke("Архив мира записан.");
        }
        catch (OperationCanceledException)
        {
            Status = "Упаковка отменена.";
            ToastRequested?.Invoke(Status);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка упаковки: " + ex.Message;
            ToastRequested?.Invoke(Status);
        }
        finally
        {
            IsBusy = false;
            ProgressFinished?.Invoke();
        }
    }

    void OnTemplatesChanged(List<TemplateInfo> templates)
    {
        coreTemplates = templates;
        OnPropertyChanged(nameof(CoreTemplates));
        TemplatesChanged?.Invoke();
    }

    bool TryBuildEdit(out WorldMetaEdit edit, out string error)
    {
        edit = new WorldMetaEdit();
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(worldFolder) || !Directory.Exists(worldFolder))
        {
            error = "Укажите существующую папку мира.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(seed))
        {
            error = "Укажите seed — файл seed.txt обязателен.";
            return false;
        }
        if (!TryParseTime(timeText, out float time))
        {
            error = "Время суток: введите число (например, 0.5).";
            return false;
        }

        // HUD (экран X, Y, Z) передаётся в Core; перевод в мировые оси делает WorldMetaEdit.
        edit = new WorldMetaEdit
        {
            SetVersion = true,
            Mode = Mode.ToString(),
            Seed = seed.Trim(),
            Time = time,
            SpawnHud = new HudPoint(spawnX, spawnY, spawnZ),
            Beds = beds,
            Plants = plants
        };
        return true;
    }

    static bool TryParseTime(string text, out float value)
    {
        value = 0;
        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               || float.TryParse(text, NumberStyles.Float, CultureInfo.GetCultureInfo("ru-RU"), out value);
    }

    void ReportProgress(OperationProgress p)
    {
        int total = Math.Max(1, p.TotalFiles);
        double percent = 100d * p.DoneFiles / total;
        ProgressChanged?.Invoke(percent, p.DoneFiles, total);
    }

    void AttachRunner()
    {
        if (ReferenceEquals(attachedRunner, services.Runner))
            return;
        if (attachedRunner is not null)
        {
            attachedRunner.ProgressChanged -= OnRunnerProgress;
            attachedRunner.OperationCompleted -= OnRunnerCompleted;
        }

        attachedRunner = services.Runner;
        attachedRunner.ProgressChanged += OnRunnerProgress;
        attachedRunner.OperationCompleted += OnRunnerCompleted;
    }

    void OnRunnerProgress(OperationProgress p) => ReportProgress(p);

    void OnRunnerCompleted(OperationResult result) => LastResult = result;

    void OnSettingsChanged(Settings current)
    {
        LoadSettings(current);
        AttachRunner();
    }

    void LoadSettings()
    {
        LoadSettings(services.Settings.GetCurrent());
    }

    void LoadSettings(Settings current)
    {
        if (SetProperty(ref bufferChunks, current.BufferChunks))
            OnPropertyChanged(nameof(BufferLabel));
        SetProperty(ref killLayerEnabled, current.KillLayerEnabled);
        string lightingValue = LightingModes.Contains(current.DefaultLighting)
            ? current.DefaultLighting
            : Settings.CreateDefault().DefaultLighting;
        SetProperty(ref lighting, lightingValue);
    }

    void LoadMeta()
    {
        currentSpawnHud = null;
        ExistingMetaText = string.Empty;
        OnPropertyChanged(nameof(HasCurrentSpawn));
        OnPropertyChanged(nameof(CurrentSpawnText));
        ((RelayCommand)UseCurrentSpawnCommand).NotifyCanExecuteChanged();
        if (!Directory.Exists(worldFolder))
            return;

        try
        {
            WorldMetaInfo meta = services.Meta.ReadMeta(worldFolder);
            // Перевод мировых осей в HUD делает Core (HudPoint.FromWorld).
            currentSpawnHud = HudPoint.FromWorld(meta.SpawnWorldX, meta.SpawnWorldY, meta.SpawnWorldZ);
            ExistingMetaText = string.Join("\n", new[]
            {
                "version: " + meta.Version,
                "mode: " + meta.Mode,
                "seed: " + meta.Seed,
                "time: " + meta.Time.ToString("R", CultureInfo.InvariantCulture),
                "last.pos (мир XYZ): " + meta.SpawnWorldX + ", " + meta.SpawnWorldY + ", " + meta.SpawnWorldZ,
                CurrentSpawnText,
                "beds: " + meta.Beds.ToString(CultureInfo.InvariantCulture),
                "Plants: " + meta.Plants.ToString(CultureInfo.InvariantCulture)
            });
            if (meta.Warnings.Count > 0)
                ExistingMetaText += "\n" + PlanPreviewFormatter.FormatList("Предупреждения мета-файлов", meta.Warnings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ExistingMetaText = "Не удалось прочитать мета-файлы: " + ex.Message;
        }
        OnPropertyChanged(nameof(HasCurrentSpawn));
        OnPropertyChanged(nameof(CurrentSpawnText));
        OnPropertyChanged(nameof(HasMeta));
        ((RelayCommand)UseCurrentSpawnCommand).NotifyCanExecuteChanged();
    }

    void ClearPreview()
    {
        previewPlan = null;
        PreviewText = string.Empty;
        OnPropertyChanged(nameof(HasPreview));
        ((AsyncRelayCommand)ApplyCommand).NotifyCanExecuteChanged();
    }

    void InvalidatePreview()
    {
        if (previewPlan is not null || previewText.Length > 0)
            ClearPreview();
    }
}
