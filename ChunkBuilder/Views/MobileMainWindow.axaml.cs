using Avalonia.Controls;
using Avalonia.Interactivity;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;

namespace ChunkBuilder.Views;

public partial class MobileMainWindow : UserControl
{
    private bool subscriptionsAttached;

    public MobileMainWindow()
    {
        InitializeComponent();
        AvaloniaDialogService.Owner = this;
        Loaded += OnLoaded;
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

        vm.WorldPickerRequested += async () =>
        {
            var dialogVm = new WorldPickerDialogViewModel(vm.SettingsPage.RecentWorlds, showFolderPicker: true);
            string? path = await ShowWorldPickerAsync(dialogVm);
            if (path is not null) vm.SetWorldPath(path);
        };

        vm.TargetWorldPickRequested += async () =>
        {
            var dialogVm = new WorldPickerDialogViewModel(vm.SettingsPage.RecentWorlds,
                "Мир-приёмник", showFolderPicker: true);
            string? path = await ShowWorldPickerAsync(dialogVm);
            if (path is not null) vm.OperationPage.SetTargetWorld(path);
        };

        vm.WorldTargetPickRequested += async () =>
        {
            var dialogVm = new WorldPickerDialogViewModel(vm.SettingsPage.RecentWorlds,
                "Мир-приёмник", showFolderPicker: true);
            string? path = await ShowWorldPickerAsync(dialogVm);
            if (path is not null) vm.WorldPage.TargetWorldPath = path;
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
}
