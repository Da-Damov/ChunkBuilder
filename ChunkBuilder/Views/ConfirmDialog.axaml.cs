using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ChunkBuilder.Views;

public partial class ConfirmDialog : Window
{
    bool result;

    public ConfirmDialog()
    {
        InitializeComponent();
    }

    public ConfirmDialog(string text) : this()
    {
        textBlock.Text = text;
    }

    public static Task<bool> Show(Window owner, string text)
    {
        var dialog = new ConfirmDialog(text);
        var tcs = new TaskCompletionSource<bool>();
        dialog.Closed += (_, _) => tcs.TrySetResult(dialog.result);
        dialog.Show(owner);
        return tcs.Task;
    }

    void OnYes(object? sender, RoutedEventArgs e) { result = true; Close(); }
    void OnNo(object? sender, RoutedEventArgs e) { result = false; Close(); }
}