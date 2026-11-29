using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;
using ChunkBuilder.Views.Dialogs;

namespace ChunkBuilder.Views;

public partial class MainWindow : Window
{
    private bool subscriptionsAttached;

    public MainWindow()
    {
        InitializeComponent();
        AvaloniaDialogService.Owner = this;
        Loaded += OnLoaded;
        KeyDown += OnKeyDown;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;

        if (e.Key == Key.O)
        {
            vm.OpenWorldPickerCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.B)
        {
            NavigationItem? backups = vm.NavigationItems.FirstOrDefault(i => i.Key == "backups");
            if (backups is not null) vm.NavigateCommand.Execute(backups);
            e.Handled = true;
        }
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (subscriptionsAttached || DataContext is not MainWindowViewModel vm) return;
        subscriptionsAttached = true;

        vm.FilePickRequested += async kind =>
        {
            string? path = kind switch
            {
                "output" => await FolderPickerHelper.PickFileAsync(this, "Сохранить .bsbuild", "*.bsbuild"),
                "import" => await FolderPickerHelper.PickFileAsync(this, "Открыть .bsbuild", "*.bsbuild"),
                _ => null
            };
            if (path is null) return;
            if (kind == "output") vm.OperationPage.SetOutputFile(path);
            else vm.OperationPage.SetImportFile(path);
        };

        vm.ImportFilePickRequested += async () =>
        {
            string? path = await FolderPickerHelper.PickFileAsync(this, "Открыть .bsbuild", "*.bsbuild");
            if (path is not null) vm.ImportPage.SetFile(path);
        };

        vm.TargetWorldPickRequested += async () =>
        {
            string? path = await FolderPickerHelper.PickFolderAsync(this, "Выбрать мир-приёмник");
            if (path is not null)
            {
                vm.WorldPage.TargetWorldPath = path;
                vm.OperationPage.SetTargetWorld(path);
            }
        };

        vm.SettingsPage.BackupDirectoryPickRequested += async () =>
        {
            string? path = await FolderPickerHelper.PickFolderAsync(this, "Папка бэкапов");
            if (path is not null) vm.SettingsPage.BackupDirectory = path;
        };

        vm.CreatePage.ImportFilePickRequested += async () =>
        {
            string? path = await FolderPickerHelper.PickFileAsync(this, "Импорт после создания", "*.bsbuild");
            if (path is not null) vm.CreatePage.SetImportFile(path);
        };

        vm.CreatePage.ParentDirectoryPickRequested += async () =>
        {
            string? path = await FolderPickerHelper.PickFolderAsync(this, "Родительская папка для нового мира");
            if (path is not null) vm.CreatePage.SetParentDirectory(path);
        };

        vm.WorldPickerRequested += async () =>
        {
            var dialogVm = new WorldPickerDialogViewModel(vm.SettingsPage.RecentWorlds, showFolderPicker: true);
            string? path = await ShowWorldPickerAsync(dialogVm);
            if (path is not null) vm.SetWorldPath(path);
        };

        vm.WorldTargetPickRequested += async () =>
        {
            var dialogVm = new WorldPickerDialogViewModel(vm.SettingsPage.RecentWorlds,
                "Мир-приёмник", showFolderPicker: true);
            string? path = await ShowWorldPickerAsync(dialogVm);
            if (path is not null) vm.WorldPage.TargetWorldPath = path;
        };

        vm.ContainerEditRequested += async entry =>
        {
            var editorVm = new ContainerEditorDialogViewModel(entry, entry.Items, entry.Lines);
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            editorVm.Saved += () => result.TrySetResult(true);
            editorVm.Cancelled += () => result.TrySetResult(false);

            AvaloniaDialogService.ShowOverlay(editorVm);
            bool saved;
            try
            {
                saved = await result.Task;
            }
            finally
            {
                AvaloniaDialogService.CloseOverlay();
            }

            if (!saved) return;

            entry.Items.Clear();
            foreach (ChestItem item in editorVm.Items) entry.Items.Add(item);
            entry.Lines.Clear();
            foreach (string line in editorVm.SignLines) entry.Lines.Add(line);
            vm.ShowToast("Сохранено: " + entry.Title);
        };
    }

    private async Task<string?> ShowWorldPickerAsync(WorldPickerDialogViewModel dialogVm)
    {
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        dialogVm.Selected += world => result.TrySetResult(world.Path);
        dialogVm.Cancelled += () => result.TrySetResult(null);
        dialogVm.FolderPickRequested += async () =>
        {
            string? path = await FolderPickerHelper.PickFolderAsync(this, dialogVm.Title);
            if (path is not null) result.TrySetResult(path);
        };

        AvaloniaDialogService.ShowOverlay(dialogVm);
        try
        {
            return await result.Task;
        }
        finally
        {
            AvaloniaDialogService.CloseOverlay();
        }
    }

    private async void OnPickWorld(object? sender, RoutedEventArgs e)
    {
        string? path = await FolderPickerHelper.PickFolderAsync(this, "Выбрать папку мира");
        if (DataContext is MainWindowViewModel vm && path is not null)
            vm.SetWorldPath(path);
    }
}

/// <summary>
/// Общий хелпер пикеров. Использует StorageProvider — платформо-независимый API Avalonia.
/// </summary>
internal static class FolderPickerHelper
{
    public static async Task<string?> PickFolderAsync(Control owner, string title)
    {
        TopLevel? topLevel = TopLevel.GetTopLevel(owner);
        if (topLevel?.StorageProvider is not { CanOpen: true } storage) return null;

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });

        if (folders.Count == 0) return null;
        return folders[0].TryGetLocalPath() ?? folders[0].Path.ToString();
    }

    public static async Task<string?> PickFileAsync(Control owner, string title, string pattern)
    {
        TopLevel? topLevel = TopLevel.GetTopLevel(owner);
        if (topLevel?.StorageProvider is not { CanOpen: true } storage) return null;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Файлы построек") { Patterns = new[] { pattern } }
            }
        });

        if (files.Count == 0) return null;
        return files[0].TryGetLocalPath() ?? files[0].Path.ToString();
    }
}
