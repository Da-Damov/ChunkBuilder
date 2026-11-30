using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Views;

/// <summary>
/// Старый экран импорта. Локальный drag&amp;drop доступен только на Desktop; на Android
/// SAF-потоки принимаются проводкой оболочки (ShellEventWiring) через IDialogService.
/// </summary>
public partial class ImportView : UserControl
{
    public ImportView()
    {
        InitializeComponent();

        DragDrop.SetAllowDrop(DropZone, !OperatingSystem.IsAndroid());
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private bool DropsEnabled => DataContext is ImportViewModel { AllowDropFiles: true };

    private void OnDropZoneTapped(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ImportViewModel vm && vm.PickFileCommand.CanExecute(null))
            vm.PickFileCommand.Execute(null);
    }

    private async void OnCopyFullSha256Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportViewModel { HasFullSha256: true } vm)
            return;
        IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;
        await clipboard.SetTextAsync(vm.PreviewFullSha256);
        vm.NotifyFullSha256Copied();
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (!DropsEnabled || e.DataTransfer.TryGetFiles() is not { Length: > 0 })
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        e.DragEffects = DragDropEffects.Copy;
        if (!DropZone.Classes.Contains("over"))
            DropZone.Classes.Add("over");
    }

    private void OnDragLeave(object? sender, DragEventArgs e) => DropZone.Classes.Remove("over");

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DropZone.Classes.Remove("over");
        if (!DropsEnabled)
            return;

        string? path = e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();
        if (path is not null && DataContext is ImportViewModel vm)
            vm.AcceptDroppedFile(path);

        e.Handled = true;
    }
}
