using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using ChunkBuilder.Models;

namespace ChunkBuilder.Converters;

/// <summary>Русские подписи режимов раскладки интерфейса; сохраняется имя enum.</summary>
public sealed class ShellLayoutModeLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ShellLayoutMode.HorizontalStart => "Горизонтальный · сверху",
        ShellLayoutMode.HorizontalEnd => "Горизонтальный · снизу",
        ShellLayoutMode.VerticalStart => "Вертикальный · слева",
        ShellLayoutMode.VerticalEnd => "Вертикальный · справа",
        _ => value?.ToString() ?? string.Empty
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}
