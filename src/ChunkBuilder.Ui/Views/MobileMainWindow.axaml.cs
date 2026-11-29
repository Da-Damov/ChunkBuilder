using Avalonia.Controls;
using Avalonia.Interactivity;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;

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

        // Drag&drop и «открыть папку бэкапов» на Android скрыты: SAF не гарантирует локальный путь.
        ShellEventWiring.Attach(vm);
    }
}
