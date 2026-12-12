using Avalonia.Controls;
using Avalonia.Input;
using ChunkBuilder.Models;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Views;

public partial class PresetEditorView : UserControl
{
    public PresetEditorView() => InitializeComponent();

    /// <summary>Двойной клик по строке раскрывает настройки слоя/узла или предпросмотр постройки.</summary>
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control control)
            return;

        switch (control.DataContext)
        {
            case PresetLayerItem layer:
                layer.ToggleExpandCommand.Execute(null);
                e.Handled = true;
                break;
            case PresetNodeItem node:
                node.ToggleExpandCommand.Execute(null);
                e.Handled = true;
                break;
            case PresetBuildPoolRow build:
                build.TogglePreviewCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }
}
