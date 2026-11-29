using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Views;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    MainViewModel? Vm => DataContext as MainViewModel;

    async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || TopLevel.GetTopLevel(this) is not { } top) return;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Папка мира, в которой лежит seed.txt",
            AllowMultiple = false
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is string path)
            vm.SetWorld(path);
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (Vm is { } vm && files is { Length: > 0 } && files[0].TryGetLocalPath() is string path)
            vm.SetWorld(path);
    }

    async void OnGenerate(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        string? confirm = vm.Prepare();
        if (confirm is null) return;
        if (TopLevel.GetTopLevel(this) is Window owner && await ConfirmDialog.Show(owner, confirm))
            await vm.ExecuteAsync();
    }
}
