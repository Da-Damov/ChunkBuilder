using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
    }

    private MainWindowViewModel? Shell =>
        TopLevel.GetTopLevel(this) is Window window ? window.DataContext as MainWindowViewModel : null;

    private void OnWorldPathLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is HomeViewModel home)
            Shell?.SetWorldPath(home.WorldPath);
    }

    private void OnDropZoneDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDropZoneDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not HomeViewModel home)
            return;

        IStorageItem[]? items = e.DataTransfer.TryGetFiles();
        if (items is null)
            return;

        foreach (IStorageItem item in items)
        {
            if (item is not IStorageFile file ||
                !file.Name.EndsWith(".bsbuild", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                await using Stream stream = await file.OpenReadAsync();
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory);
                home.SetImportBytes(file.Name, memory.ToArray());
            }
            catch (IOException)
            {
                // Файл мог исчезнуть между перетаскиванием и чтением — пользователь повторит выбор.
            }
            return;
        }
    }

    private void OnDropZoneTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is HomeViewModel home)
            home.PickImportFileCommand.Execute(null);
    }
}
