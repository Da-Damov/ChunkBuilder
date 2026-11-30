using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Вкладка «Создать»: редактор мета-файлов мира. Генерации чанков нет.
/// Все чтения/записи идут через Core (WorldMetaService → OperationRunner); UI только
/// собирает WorldMetaEdit и показывает уже готовый OperationPlan/OperationResult.
/// Список шаблонов должен прийти из Core WorldTemplatesService; здесь нет выдуманных шаблонов.
/// </summary>
public sealed class CreateViewModel : ViewModelBase
{
    readonly AppServices services;
    readonly IDialogService dialogs;
    readonly Func<CancellationToken> tokenProvider;
    OperationRunner? attachedRunner;
    OperationResult? lastResult;
    HudPoint? currentSpawnHud;
    WorldMetaInfo? loadedMeta;
    List<TemplateInfo> coreTemplates;
    bool isBusy;
    string worldFolder = string.Empty;
    string worldName = string.Empty;
    string seed = string.Empty;
    string existingMetaText = string.Empty;
    string metaReadError = string.Empty;
    string status = string.Empty;
    // HUD-координаты спавна по умолчанию: X=0, глубина Z=0, высота Y=64 (уровень земли).
    int spawnX = 0, spawnY = 0, spawnZ = 64;
    string? templateSourceFolder;
    string templateDraftName = string.Empty;
    bool isTemplateDraft;

    public CreateViewModel(AppServices services, IDialogService dialogs, Func<CancellationToken> tokenProvider)
    {
        this.services = services;
        this.dialogs = dialogs;
        this.tokenProvider = tokenProvider;

        Modes = Enum.GetValues<WorldMode>().ToList();
        coreTemplates = services.Templates.ListTemplates();

        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => CanApply);
        CancelCommand = new RelayCommand(() => CancelRequested?.Invoke());
        OpenWorldPickerCommand = new RelayCommand(() => WorldPickerRequested?.Invoke(), () => !isBusy);
        ImportArchiveCommand = new AsyncRelayCommand(ImportArchiveAsync, () => !isBusy);
        ExportArchiveCommand = new AsyncRelayCommand(ExportArchiveAsync, () => !isBusy && HasWorldFolder);
        CopyTemplateCommand = new AsyncRelayCommand(CopyTemplateAsync, () => CanCopyTemplate);
        UseCurrentSpawnCommand = new RelayCommand(UseCurrentSpawn, () => HasCurrentSpawn && !isBusy);
        SelectModeCommand = new RelayCommand<WorldMode?>(value =>
        {
            if (value is WorldMode selected) Mode = selected;
        });

        AttachRunner();
        services.Templates.TemplatesChanged += OnTemplatesChanged;
        status = "Укажите папку мира; пустой seed оставляет прежний. Затем нажмите «Записать мета-файлы».";
    }

    public event Action? WorldPickerRequested;
    public event Action? CancelRequested;
    public event Action<string, int>? ProgressStarted;
    public event Action<double, int, int>? ProgressChanged;
    public event Action? ProgressFinished;
    public event Action? OperationCompleted;
    public event Action<string>? ToastRequested;
    public event Action? TemplatesChanged;

    public ICommand ApplyCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand OpenWorldPickerCommand { get; }
    public ICommand ImportArchiveCommand { get; }
    public ICommand ExportArchiveCommand { get; }
    public ICommand CopyTemplateCommand { get; }
    public ICommand UseCurrentSpawnCommand { get; }
    public ICommand SelectModeCommand { get; }

    public IReadOnlyList<WorldMode> Modes { get; }

    /// <summary>Каталог шаблонов Core; служебный пункт «Свой» добавляет представление.</summary>
    public IReadOnlyList<TemplateInfo> CoreTemplates => coreTemplates;

    public string WorldFolder
    {
        get => worldFolder;
        set => SetWorldFolder(value);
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
                NotifyInputChanged();
        }
    }

    public WorldMode Mode
    {
        get => mode;
        set
        {
            if (SetProperty(ref mode, value))
                NotifyInputChanged();
        }
    }
    WorldMode mode = WorldMode.Story;

    public int SpawnX
    {
        get => spawnX;
        set { if (SetProperty(ref spawnX, value)) NotifyInputChanged(); }
    }

    public int SpawnY
    {
        get => spawnY;
        set { if (SetProperty(ref spawnY, value)) NotifyInputChanged(); }
    }

    public int SpawnZ
    {
        get => spawnZ;
        set { if (SetProperty(ref spawnZ, value)) NotifyInputChanged(); }
    }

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
        ? $"HUD (X, Z, Y): {hud.ScreenX}, {hud.ScreenY}, {hud.ScreenZ}"
        : string.Empty;

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
                return;
            ((AsyncRelayCommand)ApplyCommand).NotifyCanExecuteChanged();
            ((AsyncRelayCommand)ImportArchiveCommand).NotifyCanExecuteChanged();
            ((AsyncRelayCommand)ExportArchiveCommand).NotifyCanExecuteChanged();
            ((AsyncRelayCommand)CopyTemplateCommand).NotifyCanExecuteChanged();
            ((AsyncRelayCommand)OpenWorldPickerCommand).NotifyCanExecuteChanged();
            ((RelayCommand)UseCurrentSpawnCommand).NotifyCanExecuteChanged();
        }
    }

    public bool CanApply => !isBusy && HasWorldFolder;

    public bool IsAndroid => OperatingSystem.IsAndroid();

    /// <summary>True, когда редактируется черновик шаблона, а не сам шаблон из Template/.</summary>
    public bool IsTemplateDraft => isTemplateDraft;

    public string TemplateDraftName => templateDraftName;

    public bool CanCopyTemplate => isTemplateDraft && !isBusy && Directory.Exists(worldFolder);

    public void SetWorldFolder(string path)
    {
        if (IsTemplateSourcePath(path))
        {
            TemplateInfo? template = coreTemplates.FirstOrDefault(t =>
                string.Equals(t.Name, WorldPaths.WorldName(path), StringComparison.OrdinalIgnoreCase));
            if (template is not null)
            {
                ApplyTemplate(template);
                return;
            }
        }

        ClearTemplateDraft();
        SetWorldFolderInternal(path);
        WorldName = string.IsNullOrWhiteSpace(path) ? string.Empty : WorldPaths.WorldName(path);
    }

    /// <summary>
    /// Шаблон из Template/ открывается как черновик в приватном каталоге: original не меняется.
    /// Буфер и kill-layer на этом экране не настраиваются.
    /// </summary>
    public void ApplyTemplate(TemplateInfo? template)
    {
        if (template is null)
        {
            ClearTemplateDraft();
            Seed = string.Empty;
            Status = string.Empty;
            return;
        }

        string? source = FindTemplateFolder(template);
        if (source is null)
        {
            ClearTemplateDraft();
            Seed = string.Empty;
            ApplyMode(template.Mode);
            Status = "У шаблона «" + template.Name + "» нет папки в Template: доступен только режим, копирование отредактированного шаблона недоступно.";
            return;
        }

        if (string.Equals(templateSourceFolder, source, StringComparison.Ordinal))
            return;

        try
        {
            string draft = WorldWorkspace.CreateTemplateDraftRoot(template.Name);
            CopyDirectoryTree(source, draft);
            templateSourceFolder = source;
            templateDraftName = template.Name;
            isTemplateDraft = true;
            SetWorldFolderInternal(draft);
            WorldName = template.Name;

            WorldMetaInfo meta = services.Meta.ReadMeta(draft);
            ApplyMode(string.IsNullOrWhiteSpace(meta.Mode) ? template.Mode : meta.Mode);
            LoadMeta();
            OnPropertyChanged(nameof(IsTemplateDraft));
            OnPropertyChanged(nameof(TemplateDraftName));
            ((AsyncRelayCommand)CopyTemplateCommand).NotifyCanExecuteChanged();
            Status = "Шаблон «" + template.Name + "» открыт как черновик. Оригинал в Template/ не меняется; правки копируются командой «Сохранить шаблон как…».";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ClearTemplateDraft();
            Status = "Не удалось подготовить черновик шаблона: " + ex.Message;
        }
    }

    public void UseCurrentSpawn()
    {
        if (currentSpawnHud is not { } hud)
            return;
        SpawnX = hud.ScreenX;
        SpawnY = hud.ScreenY;
        SpawnZ = hud.ScreenZ;
    }

    /// <summary>Перечитать каталог шаблонов и мета-файлы после смены мира/операции.</summary>
    public void Refresh()
    {
        services.Templates.Refresh();
        AttachRunner();
        LoadMeta();
    }

    async Task ApplyAsync()
    {
        if (isBusy)
            return;
        if (!TryBuildEdit(out WorldMetaEdit edit, out string error))
        {
            Status = error;
            ToastRequested?.Invoke(error);
            return;
        }

        CancellationToken preCt = tokenProvider();
        if (!await TryRenameWorldIfNeededAsync(preCt))
            return;

        OperationPlan plan;
        try
        {
            plan = services.Meta.PlanMetaEdit(worldFolder, edit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Не удалось построить план: " + ex.Message;
            ToastRequested?.Invoke(Status);
            return;
        }
        if (plan.Errors.Count > 0)
        {
            Status = "План отклонён: " + string.Join("; ", plan.Errors);
            ToastRequested?.Invoke(Status);
            return;
        }

        string planText = PlanPreviewFormatter.Format(plan.ToDto());
        string warning = Directory.Exists(worldFolder)
                         && Directory.EnumerateFileSystemEntries(worldFolder).Any()
            ? "\n\nПапка не пуста: существующие файлы будут перезаписаны. Перед записью будет создан бэкап."
            : string.Empty;
        bool confirmed = await dialogs.ConfirmAsync(
            "Запись мета-файлов",
            planText + warning + "\n\nПродолжить?",
            CancellationToken.None,
            "Записать",
            danger: true);
        if (!confirmed)
        {
            Status = "Запись отменена пользователем.";
            return;
        }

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
        // Пустое поле seed означает «не трогать seed.txt»: Core получает Seed = null.
        // version, time.dat, beds и Plants не редактируются: Core пишет только явно заданные поля.
        // HUD (X, Z, Y) передаётся в Core; перевод в мировые оси делает WorldMetaEdit.
        edit = new WorldMetaEdit
        {
            Mode = Mode.ToString(),
            Seed = string.IsNullOrWhiteSpace(seed) ? null : seed.Trim(),
            SpawnHud = new HudPoint(spawnX, spawnY, spawnZ)
        };
        return true;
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

    void LoadMeta()
    {
        loadedMeta = null;
        metaReadError = string.Empty;
        currentSpawnHud = null;
        Seed = string.Empty;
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
            loadedMeta = meta;
            SpawnX = currentSpawnHud.Value.ScreenX;
            SpawnY = currentSpawnHud.Value.ScreenY;
            SpawnZ = currentSpawnHud.Value.ScreenZ;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            metaReadError = "Не удалось прочитать мета-файлы: " + ex.Message;
        }
        UpdateMetaPreview();
        OnPropertyChanged(nameof(HasCurrentSpawn));
        OnPropertyChanged(nameof(CurrentSpawnText));
        OnPropertyChanged(nameof(HasMeta));
        ((RelayCommand)UseCurrentSpawnCommand).NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Текущие значения Core + то, что UI собирается записать. seed.txt без ввода остаётся прежним.
    /// </summary>
    void UpdateMetaPreview()
    {
        if (metaReadError.Length > 0)
        {
            ExistingMetaText = metaReadError;
            return;
        }
        if (loadedMeta is null)
        {
            ExistingMetaText = string.Empty;
            return;
        }

        WorldMetaInfo meta = loadedMeta;
        string currentSeed = string.IsNullOrEmpty(meta.Seed) ? "—" : meta.Seed;
        string seedText = string.IsNullOrWhiteSpace(seed)
            ? " (оставить прежний)"
            : Replacement(meta.Seed, seed.Trim());
        string currentSpawn = FormatWorld(meta.SpawnWorldX, meta.SpawnWorldY, meta.SpawnWorldZ);
        HudPoint requested = new(spawnX, spawnY, spawnZ);
        string nextSpawn = FormatWorld(requested.WorldX, requested.WorldY, requested.WorldZ);

        string text = string.Join("\n", new[]
        {
            "version: " + meta.Version,
            "mode: " + meta.Mode + Replacement(meta.Mode, Mode.ToString()),
            "seed: " + currentSeed + seedText,
            "last.pos: " + currentSpawn + Replacement(currentSpawn, nextSpawn)
        });
        if (meta.Warnings.Count > 0)
            text += "\n" + PlanPreviewFormatter.FormatList("Предупреждения мета-файлов", meta.Warnings);
        ExistingMetaText = text;
    }

    static string Replacement(string current, string next)
        => string.Equals(current, next, StringComparison.Ordinal)
            ? " (без замены)"
            : " (замена: " + next + ")";

    static string FormatWorld(int x, int y, int z)
        => string.Join(", ", x.ToString(CultureInfo.InvariantCulture),
            y.ToString(CultureInfo.InvariantCulture), z.ToString(CultureInfo.InvariantCulture));

    void SetWorldFolderInternal(string? path)
    {
        string normalized = path?.Trim() ?? string.Empty;
        if (!SetProperty(ref worldFolder, normalized))
            return;
        OnPropertyChanged(nameof(HasWorldFolder));
        ((AsyncRelayCommand)ExportArchiveCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)OpenWorldPickerCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)CopyTemplateCommand).NotifyCanExecuteChanged();
        NotifyInputChanged();
        LoadMeta();
    }

    void ClearTemplateDraft()
    {
        templateSourceFolder = null;
        templateDraftName = string.Empty;
        if (!isTemplateDraft)
            return;
        isTemplateDraft = false;
        OnPropertyChanged(nameof(IsTemplateDraft));
        OnPropertyChanged(nameof(TemplateDraftName));
        ((AsyncRelayCommand)CopyTemplateCommand).NotifyCanExecuteChanged();
    }

    bool IsTemplateSourcePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return false;

        string root = Path.GetFullPath(services.Templates.TemplatesRoot);
        string full = Path.GetFullPath(path);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return full.Equals(root, comparison)
               || full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)
                                  + Path.DirectorySeparatorChar, comparison);
    }

    string? FindTemplateFolder(TemplateInfo template)
    {
        if (!string.IsNullOrWhiteSpace(template.SourcePath) && Directory.Exists(template.SourcePath))
            return Path.GetFullPath(template.SourcePath);

        string root = services.Templates.TemplatesRoot;
        string name = Path.GetFileName(template.Name.Trim());
        if (name.Length == 0 || name is "." or "..")
            return null;
        string direct = Path.Combine(root, name);
        if (Directory.Exists(direct))
            return Path.GetFullPath(direct);

        try
        {
            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                if (string.Equals(Path.GetFileName(dir), name, StringComparison.OrdinalIgnoreCase))
                    return Path.GetFullPath(dir);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Не удалось прочитать каталог шаблонов: " + ex.Message;
        }

        return null;
    }

    static void CopyDirectoryTree(string source, string destination)
    {
        foreach (string dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, dir);
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }

        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            string target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: false);
        }
    }

    void ApplyMode(string mode)
    {
        if (WorldMetaReader.IsValidMode(mode)
            && Enum.TryParse(mode, ignoreCase: true, out WorldMode parsed))
            Mode = parsed;
    }

    async Task<bool> TryRenameWorldIfNeededAsync(CancellationToken ct)
    {
        if (isTemplateDraft || !Directory.Exists(worldFolder))
            return true;

        string desired = WorldName.Trim();
        string current = WorldPaths.WorldName(worldFolder);
        if (desired.Length == 0 || string.Equals(desired, current, StringComparison.Ordinal))
            return true;

        WorldRenamePlan plan = services.WorldRename.BuildPlan(worldFolder, desired);
        if (plan.Warnings.Count > 0)
            Status = "Предупреждения переименования:\n" + string.Join("\n", plan.Warnings);
        if (!plan.Ok)
        {
            Status = "Переименование отклонено: " + string.Join("; ", plan.Errors);
            ToastRequested?.Invoke(Status);
            return false;
        }

        string preview = "Переименовать мир:\n" + plan.OldName + " → " + plan.NewName
                         + "\n\nФайлов в бэкапе: " + plan.Files.Count.ToString(CultureInfo.InvariantCulture);
        if (plan.Warnings.Count > 0)
            preview += "\n\n" + PlanPreviewFormatter.FormatList("Предупреждения", plan.Warnings);
        bool confirmed = await dialogs.ConfirmAsync(
            "Переименование мира",
            preview + "\n\nПродолжить?",
            CancellationToken.None,
            "Переименовать",
            danger: true);
        if (!confirmed)
        {
            Status = "Переименование отменено пользователем.";
            return false;
        }

        WorldRenameResult result = await Task.Run(
            () => services.WorldRename.Rename(plan, ct), ct);
        if (!result.Ok)
        {
            Status = "Ошибка переименования: " + string.Join("; ", result.Errors);
            ToastRequested?.Invoke(Status);
            return false;
        }

        SetWorldFolderInternal(result.NewPath);
        Status = "Мир переименован: " + WorldPaths.WorldName(result.NewPath) + ".";
        ToastRequested?.Invoke(Status);
        return true;
    }

    async Task<string?> PickTemplateDestinationAsync(CancellationToken ct)
    {
        string suggested = WorldName;
        if (string.IsNullOrWhiteSpace(suggested))
            suggested = templateDraftName;
        if (string.IsNullOrWhiteSpace(suggested))
            suggested = "template";

        if (OperatingSystem.IsAndroid())
        {
            Stream? stream = await dialogs.SaveWorldArchiveStreamAsync(suggested + ".zip", ct);
            if (stream is null)
                return null;

            await using (stream)
            {
                TemplateInfo draftTemplate = new(templateDraftName, string.Empty, Mode.ToString(), false, 0, worldFolder);
                await Task.Run(() => services.TemplateCopy.CopyToStream(draftTemplate, stream, null, ct), ct);
            }
            return suggested + ".zip";
        }

        string? folder = await dialogs.PickFolderAsync("Папка назначения шаблона", ct);
        if (string.IsNullOrWhiteSpace(folder))
            return null;

        string name = Path.GetFileName(suggested.Trim());
        if (name.Length == 0)
            name = "template";
        return Path.Combine(folder, name);
    }

    async Task CopyTemplateAsync()
    {
        if (isBusy || !isTemplateDraft || !Directory.Exists(worldFolder))
            return;
        if (!TryBuildEdit(out WorldMetaEdit edit, out string error))
        {
            Status = error;
            ToastRequested?.Invoke(error);
            return;
        }

        IsBusy = true;
        Status = "Подготовка копии шаблона…";
        CancellationToken ct = tokenProvider();
        try
        {
            OperationPlan plan = services.Meta.PlanMetaEdit(worldFolder, edit);
            if (plan.Errors.Count > 0)
            {
                Status = "План правки черновика отклонён: " + string.Join("; ", plan.Errors);
                ToastRequested?.Invoke(Status);
                return;
            }

            if (plan.Files.Count > 0)
            {
                OperationResult applied = await Task.Run(
                    () => services.Meta.ApplyMetaEdit(plan, edit, ct), ct);
                if (applied.Status != "ok")
                {
                    Status = "Не удалось применить правки шаблона: " + string.Join("; ", applied.Errors);
                    ToastRequested?.Invoke(Status);
                    return;
                }
            }

            string? target = await PickTemplateDestinationAsync(ct);
            if (string.IsNullOrWhiteSpace(target))
            {
                Status = "Копирование шаблона отменено.";
                return;
            }

            TemplateInfo? sourceTemplate = coreTemplates.FirstOrDefault(t =>
                string.Equals(t.Name, templateDraftName, StringComparison.OrdinalIgnoreCase));
            TemplateInfo draftTemplate = sourceTemplate is null
                ? new TemplateInfo(templateDraftName, string.Empty, Mode.ToString(), false, 0, worldFolder)
                : sourceTemplate with { SourcePath = worldFolder };

            OperationPlan copyPlan = services.TemplateCopy.BuildPlan(draftTemplate, target, overwrite: false);
            if (copyPlan.Errors.Count > 0)
            {
                Status = "План копирования шаблона отклонён: " + string.Join("; ", copyPlan.Errors);
                ToastRequested?.Invoke(Status);
                return;
            }

            bool confirmed = await dialogs.ConfirmAsync(
                "Сохранить шаблон как…",
                PlanPreviewFormatter.Format(copyPlan.ToDto()) + "\n\nПродолжить?",
                CancellationToken.None,
                "Скопировать");
            if (!confirmed)
            {
                Status = "Копирование шаблона отменено.";
                return;
            }

            OperationResult copied = await Task.Run(
                () => services.TemplateCopy.CopyTo(draftTemplate, target, overwrite: false, ct), ct);
            if (!copied.Ok)
            {
                Status = "Ошибка копирования шаблона: " + string.Join("; ", copied.Errors);
                ToastRequested?.Invoke(Status);
                return;
            }

            Status = "Отредактированный шаблон скопирован: " + target + ". Оригинал в Template/ не изменён.";
            ToastRequested?.Invoke("Шаблон скопирован.");
            OperationCompleted?.Invoke();
        }
        catch (OperationCanceledException)
        {
            Status = "Копирование шаблона отменено.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Ошибка копирования шаблона: " + ex.Message;
            ToastRequested?.Invoke(Status);
        }
        finally
        {
            IsBusy = false;
        }
    }

    void NotifyInputChanged()
    {
        OnPropertyChanged(nameof(CanApply));
        UpdateMetaPreview();
        ((AsyncRelayCommand)ApplyCommand).NotifyCanExecuteChanged();
    }
}
