using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Views;

public partial class MainWindow : Window
{
    private bool subscriptionsAttached;

    public MainWindow()
    {
        InitializeComponent();
        using Stream iconStream = AssetLoader.Open(new Uri("avares://ChunkBuilder.Ui/Assets/Icon.png"));
        Icon = new WindowIcon(iconStream);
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
        ShellEventWiring.Attach(vm);
    }

    private void OnWindowDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnWindowDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not MainWindowViewModel vm)
            return;

        IStorageItem[]? items = e.DataTransfer.TryGetFiles();
        if (items is null)
            return;

        foreach (IStorageItem item in items)
        {
            if (item is IStorageFolder folder)
            {
                string? path = folder.TryGetLocalPath();
                if (path is not null) vm.SetWorldPath(path);
                return;
            }

            if (item is IStorageFile file && file.Name.EndsWith(".bsbuild", StringComparison.OrdinalIgnoreCase))
            {
                await using Stream stream = await file.OpenReadAsync();
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory);
                vm.HomePage.SetImportBytes(file.Name, memory.ToArray());
                vm.ShowToast("Архив добавлен: " + file.Name);
                return;
            }
        }
    }
}
