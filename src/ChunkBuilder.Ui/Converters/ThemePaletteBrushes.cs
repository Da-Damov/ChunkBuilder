using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace ChunkBuilder.Converters;

/// <summary>
/// Общие кисти конвертеров. Значения берутся из палитры App.axaml для текущего
/// ThemeVariant; при смене темы цвета меняются на месте, поэтому уже показанные
/// биндинги обновляются без повторного срабатывания конвертера.
/// </summary>
internal static class ThemePaletteBrushes
{
    internal static readonly SolidColorBrush Accent = new();
    internal static readonly SolidColorBrush Text = new();
    internal static readonly SolidColorBrush Muted = new();
    internal static readonly SolidColorBrush Ok = new();
    internal static readonly SolidColorBrush Warn = new();
    internal static readonly SolidColorBrush Danger = new();

    static ThemePaletteBrushes() => Refresh(ThemeVariant.Light);

    internal static void Refresh(ThemeVariant variant)
    {
        Accent.Color = Resolve("AccentBrush", variant, Color.Parse("#0F62FE"));
        Text.Color = Resolve("TextBrush", variant, Color.Parse("#101418"));
        Muted.Color = Resolve("MutedBrush", variant, Color.Parse("#5A6472"));
        Ok.Color = Resolve("OkBrush", variant, Color.Parse("#198038"));
        Warn.Color = Resolve("WarnBrush", variant, Color.Parse("#B98900"));
        Danger.Color = Resolve("DangerBrush", variant, Color.Parse("#DA1E28"));
    }

    private static Color Resolve(string key, ThemeVariant variant, Color fallback) =>
        Avalonia.Application.Current is { } app &&
        app.TryGetResource(key, variant, out object? resource) &&
        resource is ISolidColorBrush brush
            ? brush.Color
            : fallback;
}
