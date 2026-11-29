using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ChunkBuilder.Models;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;
using ChunkBuilder.Views;

namespace ChunkBuilder.Services;

/// <summary>
/// Диалоги в стиле прототипа: модальный оверлей внутри оболочки. Если оверлей не подключён,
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
            string? path = await PickFolderAsync(title, ct);
            if (path is not null) result.TrySetResult(path);
        };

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

        // Android SAF: локальный путь не гарантирован. Для импорта мира нужен WorldTransfer
        // (копирование в приватный каталог), которого пока нет в Core.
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

    public async Task<Stream?> PickFileStreamAsync(string title, CancellationToken ct)
    {
        IStorageFile? file = await PickStorageFileAsync(title, "*.bsbuild");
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

    private static IStorageProvider? GetStorage() =>
        Owner is null ? null : TopLevel.GetTopLevel(Owner)?.StorageProvider;

    private async Task<IStorageFile?> PickStorageFileAsync(string title, string filterPattern)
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
                new FilePickerFileType("Архив построек") { Patterns = new[] { filterPattern } }
            }
        });

        return files.Count == 0 ? null : files[0];
    }
}
