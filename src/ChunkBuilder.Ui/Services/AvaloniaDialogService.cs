using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;
using ChunkBuilder.Views;

namespace ChunkBuilder.Services;

/// <summary>
/// Диалоги: модальный оверлей внутри оболочки. Если оверлей не подключён,
/// используется собственный модальный Window — MessageBox в Avalonia отсутствует.
/// Все файловые диалоги идут через TopLevel.StorageProvider.
/// </summary>
public sealed class AvaloniaDialogService : IDialogService
{
    public static Control? Owner { get; set; }

    /// <summary>Оболочка подключает показ/скрытие оверлея.</summary>
    public static Action<ViewModelBase?>? DialogHost { get; set; }

    private static Window? OwnerWindow =>
        Owner as Window ?? (Owner is null ? null : TopLevel.GetTopLevel(Owner) as Window);

    public static void ShowOverlay(ViewModelBase dialog) => DialogHost?.Invoke(dialog);
    public static void CloseOverlay() => DialogHost?.Invoke(null);

    public async Task<LimitChoice?> ConfirmLimitAsync(long planned, long limit, CancellationToken ct)
    {
        var vm = new LimitDialogViewModel(planned, limit);
        var result = new TaskCompletionSource<LimitChoice?>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Closed += choice => result.TrySetResult(choice);
        return await ShowAsync(vm, result.Task, ct);
    }

    public async Task<bool> ConfirmAsync(string title, string message, CancellationToken ct,
        string confirmLabel = "Продолжить", bool danger = false)
    {
        var vm = new ConfirmationDialogViewModel(title, message, confirmLabel, danger);
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Confirmed += () => result.TrySetResult(true);
        vm.Cancelled += () => result.TrySetResult(false);
        return await ShowAsync(vm, result.Task, ct);
    }

    public async Task ShowReportAsync(OperationReportUi report, CancellationToken ct)
    {
        var vm = new ReportDialogViewModel(report);
        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Closed += () => closed.TrySetResult(true);
        await ShowAsync(vm, closed.Task, ct);
    }

    public async Task<string?> PickWorldAsync(string title, IReadOnlyList<RecentWorldRow> recents,
        CancellationToken ct)
    {
        var vm = new WorldPickerDialogViewModel(recents, title, true);
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Selected += world => result.TrySetResult(world.Path);
        vm.Cancelled += () => result.TrySetResult(null);
        vm.FolderPickRequested += async () =>
        {
            if (vm.IsImporting)
                return;
            vm.IsImporting = true;
            try
            {
                // На Android SAF не отдаёт локальный путь папки мира: дерево копируется
                // во внутреннее хранилище приложения через IStorageFolder/IStorageFile.
                string? path = await ImportWorldFolderAsync(title, ct);
                if (path is not null) result.TrySetResult(path);
            }
            finally
            {
                vm.IsImporting = false;
            }
        };

        return await ShowAsync(vm, result.Task, ct);
    }

    public async Task<BsBuildConflictOptions> ConfirmCopyConflictsAsync(CopyConflictReport report,
        BsBuildConflictOptions current, CancellationToken ct)
    {
        var vm = new CopyConflictDialogViewModel(report, current);
        var result = new TaskCompletionSource<BsBuildConflictOptions>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Confirmed += options => result.TrySetResult(options);
        vm.Cancelled += () => result.TrySetResult(current);
        return await ShowAsync(vm, result.Task, ct);
    }

    public async Task<BackupScopeChoice?> ConfirmBackupScopeAsync(string worldName, string rangeText,
        int rangeChunks, CancellationToken ct)
    {
        var vm = new BackupScopeDialogViewModel(worldName, rangeText, rangeChunks);
        var result = new TaskCompletionSource<BackupScopeChoice?>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.RequestClose += confirmed =>
            result.TrySetResult(confirmed ? vm.SelectedScope : null);
        return await ShowAsync(vm, result.Task, ct);
    }

    public async Task<BackupScopeChoice?> ConfirmBackupScopeAsync(string worldName, string rangeText,
        int rangeChunks, BackupScopeSelection? selection, IReadOnlyList<RecentWorldRow>? recents,
        string? currentWorldPath, CancellationToken ct)
    {
        var vm = new BackupScopeDialogViewModel(worldName, rangeText, rangeChunks, selection, recents, currentWorldPath);
        var result = new TaskCompletionSource<BackupScopeChoice?>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.RequestClose += confirmed =>
            result.TrySetResult(confirmed ? vm.SelectedScope : null);
        return await ShowAsync(vm, result.Task, ct);
    }

    private static async Task<T> ShowAsync<T>(ViewModelBase vm, Task<T> completion, CancellationToken ct)
    {
        if (DialogHost is not null)
        {
            DialogHost(vm);
            try
            {
                return await completion.WaitAsync(ct);
            }
            finally
            {
                DialogHost(null);
            }
        }

        // Фолбэк — собственный модальный Window, MessageBox в Avalonia отсутствует.
        Window? owner = OwnerWindow;
        if (owner is null)
            return default!;

        var dialog = new DialogWindow(vm) { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        try
        {
            await dialog.ShowDialog(owner);
            return await completion.WaitAsync(ct);
        }
        finally
        {
            dialog.Close();
        }
    }

    public async Task<string?> PickFolderAsync(string title, CancellationToken ct)
    {
        IStorageProvider? storage = GetStorage();
        if (storage is not { CanOpen: true })
            return null;

        IReadOnlyList<IStorageFolder> folders = await storage.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title, AllowMultiple = false });

        if (folders.Count == 0)
            return null;

        // Для локальных путей возвращаем путь как есть. Для SAF используйте
        // ImportWorldFolderAsync: он копирует дерево в приватный каталог через потоки.
        return folders[0].TryGetLocalPath();
    }

    public async Task<string?> PickFileAsync(string title, string filterPattern, CancellationToken ct)
    {
        IStorageFile? file = await PickStorageFileAsync(title, filterPattern);
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken ct)
    {
        IStorageProvider? storage = GetStorage();
        if (storage is not { CanSave: true })
            return null;

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить .bsbuild",
            SuggestedFileName = suggestedName,
            DefaultExtension = "bsbuild",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Архив построек") { Patterns = new[] { "*.bsbuild" } }
            }
        });

        return file?.TryGetLocalPath();
    }

    public Task<Stream?> PickFileStreamAsync(string title, CancellationToken ct)
        => PickFileStreamAsync(title, "*.bsbuild", "Архив построек", ct);

    public async Task<Stream?> PickFileStreamAsync(string title, string filterPattern, CancellationToken ct)
        => await PickFileStreamAsync(title, filterPattern, "Архив", ct);

    async Task<Stream?> PickFileStreamAsync(string title, string filterPattern, string typeName,
        CancellationToken ct)
    {
        IStorageFile? file = await PickStorageFileAsync(title, filterPattern, typeName);
        if (file is null)
            return null;

        string? local = file.TryGetLocalPath();
        if (local is not null && File.Exists(local))
            return new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await file.OpenReadAsync();
    }

    public async Task<Stream?> SaveFileStreamAsync(string suggestedName, CancellationToken ct)
    {
        IStorageProvider? storage = GetStorage();
        if (storage is not { CanSave: true })
            return null;

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить .bsbuild",
            SuggestedFileName = suggestedName,
            DefaultExtension = "bsbuild",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Архив построек") { Patterns = new[] { "*.bsbuild" } }
            }
        });
        if (file is null)
            return null;

        string? local = file.TryGetLocalPath();
        if (local is not null)
            return new FileStream(local, FileMode.Create, FileAccess.Write, FileShare.None);
        return await file.OpenWriteAsync();
    }

    public async Task<Stream?> SaveWorldArchiveStreamAsync(string suggestedName, CancellationToken ct)
    {
        IStorageProvider? storage = GetStorage();
        if (storage is not { CanSave: true })
            return null;

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт мира в архив",
            SuggestedFileName = suggestedName,
            DefaultExtension = "zip",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Архив мира") { Patterns = new[] { "*.zip" } }
            }
        });
        if (file is null)
            return null;

        string? local = file.TryGetLocalPath();
        return local is not null
            ? new FileStream(local, FileMode.Create, FileAccess.Write, FileShare.None)
            : await file.OpenWriteAsync();
    }

    public async Task<string?> ImportWorldFolderAsync(string title, CancellationToken ct)
        => await ImportFolderAsync(title, WorldWorkspace.CreateImportRoot, ct);

    public async Task<string?> ImportScriptsFolderAsync(string title, CancellationToken ct)
        => await ImportFolderAsync(title, WorldWorkspace.CreateScriptsRoot, ct);

    public async Task<string?> PickScriptFileAsync(string title, CancellationToken ct)
    {
        IStorageFile? file = await PickStorageFileAsync(title, "*.cubic", "Скрипт");
        if (file is null)
            return null;

        string? local = file.TryGetLocalPath();
        if (local is not null && File.Exists(local))
            return local;

        // SAF: локального пути нет. Копируем файл в приватный каталог, чтобы компилятор
        // и прогон работали с обычным локальным путём.
        string name = SafeName(file.Name);
        if (name.Length == 0 || !name.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
            name = "скрипт.cubic";
        string root = WorldWorkspace.CreateScriptsRoot("Entry");
        string target = Path.Combine(root, name);
        Stream? input = await file.OpenReadAsync();
        if (input is null)
            return null;
        await using (input)
        await using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            await input.CopyToAsync(output, ct);
        return target;
    }

    public async Task<ScriptBackupMode?> ConfirmScriptBackupAsync(long plannedChunks, int threshold,
        CancellationToken ct)
    {
        var vm = new ScriptBackupDialogViewModel(plannedChunks, threshold);
        var result = new TaskCompletionSource<ScriptBackupMode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Closed += choice => result.TrySetResult(choice);
        return await ShowAsync(vm, result.Task, ct);
    }

    public async Task<string?> ImportPresetFolderAsync(string title, CancellationToken ct)
        => await ImportFolderAsync(title, WorldWorkspace.CreatePresetImportRoot, ct);

    public async Task<Stream?> PickPresetArchiveAsync(CancellationToken ct)
        => await PickFileStreamAsync("Архив пресета", "*.zip", "Архив пресета (.zip)", ct);

    public async Task<Stream?> SavePresetArchiveStreamAsync(string suggestedName, CancellationToken ct)
    {
        IStorageProvider? storage = GetStorage();
        if (storage is not { CanSave: true })
            return null;

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт пресета",
            SuggestedFileName = suggestedName,
            DefaultExtension = "zip",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Архив пресета") { Patterns = new[] { "*.zip" } }
            }
        });
        if (file is null)
            return null;

        string? local = file.TryGetLocalPath();
        return local is not null
            ? new FileStream(local, FileMode.Create, FileAccess.Write, FileShare.None)
            : await file.OpenWriteAsync();
    }

    public async Task<string?> PickBuildFileAsync(CancellationToken ct)
        => await PickLocalAssetAsync("Файл постройки .bsbuild", "*.bsbuild", "Постройка",
            WorldWorkspace.CreatePresetImportRoot, "постройка.bsbuild", ct);

    public async Task<string?> PickCubicFileAsync(CancellationToken ct)
        => await PickLocalAssetAsync("Файл скрипта .cubic", "*.cubic", "Скрипт",
            WorldWorkspace.CreateScriptsRoot, "скрипт.cubic", ct);

    public async Task<PresetConflictChoice> ConfirmPresetConflictAsync(string presetId, CancellationToken ct)
    {
        var vm = new PresetConflictDialogViewModel(presetId);
        var result = new TaskCompletionSource<PresetConflictChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.Closed += choice => result.TrySetResult(choice);
        return await ShowAsync(vm, result.Task, ct);
    }

    /// <summary>
    /// Выбор файла-ассета пресета: локальный путь как есть, иначе копия через потоки в приватный
    /// каталог (Android SAF не отдаёт локальный путь).
    /// </summary>
    async Task<string?> PickLocalAssetAsync(string title, string filterPattern, string typeName,
        Func<string, string> createRoot, string fallbackName, CancellationToken ct)
    {
        IStorageFile? file = await PickStorageFileAsync(title, filterPattern, typeName);
        if (file is null)
            return null;

        string? local = file.TryGetLocalPath();
        if (local is not null && File.Exists(local))
            return local;

        string name = SafeName(file.Name);
        if (name.Length == 0)
            name = fallbackName;
        string root = createRoot("Asset");
        string target = Path.Combine(root, name);
        Stream? input = await file.OpenReadAsync();
        if (input is null)
            return null;
        await using (input)
        await using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            await input.CopyToAsync(output, ct);
        return target;
    }

    private static async Task<string?> ImportFolderAsync(string title, Func<string, string> createRoot,
        CancellationToken ct)
    {
        IStorageProvider? storage = GetStorage();
        if (storage is not { CanOpen: true })
            return null;

        IReadOnlyList<IStorageFolder> folders = await storage.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        if (folders.Count == 0)
            return null;

        IStorageFolder folder = folders[0];
        string? local = folder.TryGetLocalPath();
        if (local is not null && Directory.Exists(local))
            return local;

        // SAF: локального пути нет. Копируем дерево в приватный каталог через потоки,
        // после чего с папкой можно работать как с обычным локальным путём.
        string root = createRoot(folder.Name);
        await CopyFolderAsync(folder, root, ct);
        return root;
    }

    public async Task<string?> CopyFolderToPickedDestinationAsync(string sourceFolder,
        string suggestedName, CancellationToken ct)
    {
        if (!Directory.Exists(sourceFolder))
            return null;

        IStorageProvider? storage = GetStorage();
        if (storage is not { CanOpen: true })
            return null;

        IReadOnlyList<IStorageFolder> folders = await storage.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Папка для копирования шаблона", AllowMultiple = false });
        if (folders.Count == 0)
            return null;

        string desired = SafeName(suggestedName);
        if (desired.Length == 0)
            desired = "world";

        IStorageFolder parent = folders[0];
        string? localParent = parent.TryGetLocalPath();
        if (localParent is not null && Directory.Exists(localParent))
        {
            string name = FreeLocalName(localParent, desired);
            string target = Path.Combine(localParent, name);
            Directory.CreateDirectory(target);
            CopyLocalTree(sourceFolder, target, ct);
            return target;
        }

        // SAF: TryGetLocalPath() == null, поэтому пишем через IStorageFolder/IStorageFile.
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (IStorageItem item in parent.GetItemsAsync())
            existing.Add(SafeName(item.Name));
        string safeName = desired;
        for (int i = 2; existing.Contains(safeName); i++)
            safeName = desired + "-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);

        IStorageFolder? destination = await parent.CreateFolderAsync(safeName);
        if (destination is null)
            return null;
        await CopyLocalTreeToStorageAsync(sourceFolder, destination, ct);
        return parent.Name + "/" + safeName;
    }

    static string FreeLocalName(string parent, string desired)
    {
        string candidate = desired;
        for (int i = 2; Directory.Exists(Path.Combine(parent, candidate)); i++)
            candidate = desired + "-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return candidate;
    }

    static void CopyLocalTree(string source, string destination, CancellationToken ct)
    {
        foreach (string dir in Directory.EnumerateDirectories(source))
        {
            ct.ThrowIfCancellationRequested();
            string name = SafeName(Path.GetFileName(dir));
            if (name.Length == 0)
                continue;
            string target = Path.Combine(destination, name);
            Directory.CreateDirectory(target);
            CopyLocalTree(dir, target, ct);
        }

        foreach (string file in Directory.EnumerateFiles(source))
        {
            ct.ThrowIfCancellationRequested();
            string name = SafeName(Path.GetFileName(file));
            if (name.Length == 0)
                continue;
            File.Copy(file, Path.Combine(destination, name), overwrite: false);
        }
    }

    static async Task CopyLocalTreeToStorageAsync(string source, IStorageFolder destination,
        CancellationToken ct)
    {
        foreach (string dir in Directory.EnumerateDirectories(source))
        {
            ct.ThrowIfCancellationRequested();
            string name = SafeName(Path.GetFileName(dir));
            if (name.Length == 0)
                continue;
            IStorageFolder? subfolder = await destination.CreateFolderAsync(name);
            if (subfolder is null)
                continue;
            await CopyLocalTreeToStorageAsync(dir, subfolder, ct);
        }

        foreach (string file in Directory.EnumerateFiles(source))
        {
            ct.ThrowIfCancellationRequested();
            string name = SafeName(Path.GetFileName(file));
            if (name.Length == 0)
                continue;
            IStorageFile? storageFile = await destination.CreateFileAsync(name);
            if (storageFile is null)
                continue;
            Stream? output = await storageFile.OpenWriteAsync();
            if (output is null)
                continue;
            await using (output)
            {
                await using Stream input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                await input.CopyToAsync(output, ct);
            }
        }
    }

    static async Task CopyFolderAsync(IStorageFolder source, string destination, CancellationToken ct)
    {
        await foreach (IStorageItem item in source.GetItemsAsync())
        {
            ct.ThrowIfCancellationRequested();
            string name = SafeName(item.Name);
            if (name.Length == 0)
                continue;

            string target = Path.Combine(destination, name);
            if (item is IStorageFolder subfolder)
            {
                Directory.CreateDirectory(target);
                await CopyFolderAsync(subfolder, target, ct);
                continue;
            }

            if (item is IStorageFile file)
            {
                await using Stream input = await file.OpenReadAsync();
                await using var output = new FileStream(target, FileMode.CreateNew,
                    FileAccess.Write, FileShare.None);
                await input.CopyToAsync(output, ct);
            }
        }
    }

    static string SafeName(string name)
    {
        string trimmed = Path.GetFileName(name?.Trim() ?? string.Empty);
        return trimmed is "." or ".." ? string.Empty : trimmed;
    }

    private static IStorageProvider? GetStorage() =>
        Owner is null ? null : TopLevel.GetTopLevel(Owner)?.StorageProvider;

    private async Task<IStorageFile?> PickStorageFileAsync(string title, string filterPattern,
        string typeName = "Архив построек")
    {
        IStorageProvider? storage = GetStorage();
        if (storage is not { CanOpen: true })
            return null;

        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(typeName) { Patterns = new[] { filterPattern } }
            }
        });

        return files.Count == 0 ? null : files[0];
    }
}
