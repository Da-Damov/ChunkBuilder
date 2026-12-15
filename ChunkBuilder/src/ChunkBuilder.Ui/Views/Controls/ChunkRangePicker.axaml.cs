using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ChunkBuilder.ViewModels;

namespace ChunkBuilder.Views.Controls;

public partial class ChunkRangePicker : UserControl
{
    public ChunkRangePicker()
    {
        InitializeComponent();
        WireImmediateRefresh(FromXBox, nameof(IChunkRangeEditor.FromXText));
        WireImmediateRefresh(FromYBox, nameof(IChunkRangeEditor.FromYText));
        WireImmediateRefresh(FromZBox, nameof(IChunkRangeEditor.FromZText));
        WireImmediateRefresh(ToXBox, nameof(IChunkRangeEditor.ToXText));
        WireImmediateRefresh(ToYBox, nameof(IChunkRangeEditor.ToYText));
        WireImmediateRefresh(ToZBox, nameof(IChunkRangeEditor.ToZText));
    }

    private void WireImmediateRefresh(TextBox box, string propertyName)
    {
        box.LostFocus += (_, _) => Push(box, propertyName);
        box.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Enter)
                Push(box, propertyName);
        }, RoutingStrategies.Tunnel);
    }

    private void Push(TextBox box, string propertyName)
    {
        if (DataContext is not IChunkRangeEditor vm)
            return;

        string text = box.Text ?? string.Empty;
        switch (propertyName)
        {
            case nameof(IChunkRangeEditor.FromXText):
                if (!string.Equals(vm.FromXText, text, StringComparison.Ordinal)) vm.FromXText = text;
                break;
            case nameof(IChunkRangeEditor.FromYText):
                if (!string.Equals(vm.FromYText, text, StringComparison.Ordinal)) vm.FromYText = text;
                break;
            case nameof(IChunkRangeEditor.FromZText):
                if (!string.Equals(vm.FromZText, text, StringComparison.Ordinal)) vm.FromZText = text;
                break;
            case nameof(IChunkRangeEditor.ToXText):
                if (!string.Equals(vm.ToXText, text, StringComparison.Ordinal)) vm.ToXText = text;
                break;
            case nameof(IChunkRangeEditor.ToYText):
                if (!string.Equals(vm.ToYText, text, StringComparison.Ordinal)) vm.ToYText = text;
                break;
            case nameof(IChunkRangeEditor.ToZText):
                if (!string.Equals(vm.ToZText, text, StringComparison.Ordinal)) vm.ToZText = text;
                break;
        }
    }
}
