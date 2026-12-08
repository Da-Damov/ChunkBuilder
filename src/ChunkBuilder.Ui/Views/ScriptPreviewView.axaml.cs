using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ChunkBuilder.Views;

public partial class ScriptPreviewView : UserControl
{
    public ScriptPreviewView() => InitializeComponent();

    private void OnZoomIn(object? sender, RoutedEventArgs e) => Preview.ZoomIn();

    private void OnZoomOut(object? sender, RoutedEventArgs e) => Preview.ZoomOut();

    private void OnResetView(object? sender, RoutedEventArgs e) => Preview.ResetView();
}
