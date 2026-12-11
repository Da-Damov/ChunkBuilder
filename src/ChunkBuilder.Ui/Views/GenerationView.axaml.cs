using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace ChunkBuilder.Views;

public partial class GenerationView : UserControl
{
    private double? savedOffset;

    public GenerationView() => InitializeComponent();

    private void OnScrollViewerLayoutUpdated(object? sender, EventArgs e)
    {
        if (sender is ScrollViewer scrollViewer)
        {
            // Сохраняем текущий Offset при изменении макета (добавление/развертывание элементов)
            savedOffset = scrollViewer.Bounds.Y > 0 ? scrollViewer.Offset.Y : (double?)null;
        }
    }

    private void OnScrollViewerSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is ScrollViewer scrollViewer && savedOffset.HasValue)
        {
            // При изменении размера пытаемся сохранить пропорциональный Offset
            // (упрощенная логика — сохраняем сохраненное значение, если оно всё ещё допустимо)
            scrollViewer.Offset = new Vector(savedOffset.Value, scrollViewer.Offset.Y);
        }
    }
}
