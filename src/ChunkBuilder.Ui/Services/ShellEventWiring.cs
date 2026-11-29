using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Services;

/// <summary>
/// Общая проводка событий оболочки для Desktop и Android. Все пикеры идут через
/// IDialogService → TopLevel.StorageProvider; на Android работаем через потоки, а не локальные пути.
/// </summary>
public static class ShellEventWiring
{
    public static void Attach(MainWindowViewModel shell)
    {
        shell.WorldPickerRequested += () => _ = PickWorldAsync(shell, "Выбрать папку мира",
            path => shell.SetWorldPath(path));
        shell.WorldTargetPickRequested += () => _ = PickWorldAsync(shell, "Мир-приёмник",
            path => shell.HomePage.SetTargetWorld(path));

        shell.ImportFilePickRequested += () => _ = PickImportAsync(shell);
        shell.ExportFilePickRequested += () => _ = PickExportAsync(shell);

        shell.BackupDirectoryPickRequested += () => _ = PickFolderAsync(shell, "Папка бэкапов",
            path => shell.SettingsPage.BackupDirectory = path);
        shell.CreateWorldFolderPickRequested += () => _ = PickWorldFolderAsync(shell);
    }

    private static async Task PickWorldAsync(MainWindowViewModel shell, string title, Action<string> apply)
    {
        string? path = await shell.Dialogs.PickWorldAsync(title, shell.SettingsPage.RecentWorlds,
            CancellationToken.None);
        if (path is not null)
            apply(path);
        else if (OperatingSystem.IsAndroid())
            shell.ShowToast("Локальный путь недоступен: выберите папку через SAF или архив .zip.");
    }

    private static async Task PickImportAsync(MainWindowViewModel shell)
    {
        if (OperatingSystem.IsAndroid())
        {
            Stream? stream = await shell.Dialogs.PickFileStreamAsync("Открыть .bsbuild",
                CancellationToken.None);
            if (stream is null)
                return;

            await using (stream)
            {
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory);
                shell.HomePage.SetImportBytes("Архив из хранилища", memory.ToArray());
            }
            shell.ShowToast("Архив прочитан из хранилища через поток.");
            return;
        }

        string? path = await shell.Dialogs.PickFileAsync("Открыть .bsbuild", "*.bsbuild",
            CancellationToken.None);
        if (path is not null)
            shell.HomePage.SetImportPath(path);
    }

    private static async Task PickExportAsync(MainWindowViewModel shell)
    {
        if (OperatingSystem.IsAndroid())
        {
            shell.ShowToast("На Android файл сохранится через системный диалог при запуске экспорта.");
            return;
        }

        string? path = await shell.Dialogs.PickSaveFileAsync("chunks.bsbuild", CancellationToken.None);
        if (path is not null)
            shell.HomePage.SetExportPath(path);
    }

    private static async Task PickFolderAsync(MainWindowViewModel shell, string title, Action<string> apply)
    {
        string? path = await shell.Dialogs.PickFolderAsync(title, CancellationToken.None);
        if (path is not null)
            apply(path);
        else if (OperatingSystem.IsAndroid())
            shell.ShowToast("Локальный путь недоступен: выберите папку через SAF или архив .zip.");
    }

    private static async Task PickWorldFolderAsync(MainWindowViewModel shell)
    {
        // ImportWorldFolderAsync возвращает локальный путь и на Desktop, и на Android:
        // SAF-дерево копируется в приватный каталог через IStorageFile/OpenReadAsync.
        string? path = await shell.Dialogs.ImportWorldFolderAsync("Папка мира", CancellationToken.None);
        if (path is not null)
            shell.CreatePage.SetWorldFolder(path);
    }
}
