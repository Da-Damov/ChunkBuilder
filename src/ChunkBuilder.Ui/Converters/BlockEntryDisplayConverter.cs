using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace ChunkBuilder.Converters;

/// <summary>
/// Подпись блока из Core: «Русское (Name: …) (Type: …) (ID: …)».
/// Для имён из .chest, которых нет в каталоге, показываем только имя без фиктивного ID.
/// </summary>
public sealed class BlockEntryDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is BlockEntry block
            ? string.IsNullOrEmpty(block.Field) ? block.Name : block.ToString()
            : value?.ToString() ?? string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
