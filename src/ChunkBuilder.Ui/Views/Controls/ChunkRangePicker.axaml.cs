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
        WireImmediateRefresh(FromXBox, nameof(WorldPickerViewModel.FromXText));
        WireImmediateRefresh(FromYBox, nameof(WorldPickerViewModel.FromYText));
        WireImmediateRefresh(FromZBox, nameof(WorldPickerViewModel.FromZText));
        WireImmediateRefresh(ToXBox, nameof(WorldPickerViewModel.ToXText));
        WireImmediateRefresh(ToYBox, nameof(WorldPickerViewModel.ToYText));
        WireImmediateRefresh(ToZBox, nameof(WorldPickerViewModel.ToZText));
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
        if (DataContext is not WorldPickerViewModel vm)
            return;

        string text = box.Text ?? string.Empty;
        switch (propertyName)
        {
            case nameof(WorldPickerViewModel.FromXText):
                if (!string.Equals(vm.FromXText, text, StringComparison.Ordinal)) vm.FromXText = text;
                break;
            case nameof(WorldPickerViewModel.FromYText):
                if (!string.Equals(vm.FromYText, text, StringComparison.Ordinal)) vm.FromYText = text;
                break;
            case nameof(WorldPickerViewModel.FromZText):
                if (!string.Equals(vm.FromZText, text, StringComparison.Ordinal)) vm.FromZText = text;
                break;
            case nameof(WorldPickerViewModel.ToXText):
                if (!string.Equals(vm.ToXText, text, StringComparison.Ordinal)) vm.ToXText = text;
                break;
            case nameof(WorldPickerViewModel.ToYText):
                if (!string.Equals(vm.ToYText, text, StringComparison.Ordinal)) vm.ToYText = text;
                break;
            case nameof(WorldPickerViewModel.ToZText):
                if (!string.Equals(vm.ToZText, text, StringComparison.Ordinal)) vm.ToZText = text;
                break;
        }
    }
}
