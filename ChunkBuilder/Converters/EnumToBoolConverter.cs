using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace ChunkBuilder.Converters;

/// <summary>
/// Преобразует enum в bool для сегментных кнопок:
/// IsChecked="{Binding SelectedOperation, Converter=..., ConverterParameter=Fill}".
/// </summary>
public sealed class EnumToBoolConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null) return false;
        string current = value.ToString() ?? string.Empty;
        string expected = parameter.ToString() ?? string.Empty;
        return string.Equals(current, expected, StringComparison.OrdinalIgnoreCase);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is not null && targetType.IsEnum)
            return Enum.Parse(targetType, parameter.ToString()!, ignoreCase: true);
        return BindingOperations.DoNothing;
    }
}
