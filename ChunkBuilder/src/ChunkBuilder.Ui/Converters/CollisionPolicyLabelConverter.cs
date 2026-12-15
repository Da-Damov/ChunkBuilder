using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using ChunkBuilder.Models;

namespace ChunkBuilder.Converters;

/// <summary>Русские подписи для списка конфликтов чанков; сохраняемые Core значения не меняются.</summary>
public sealed class CollisionPolicyLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        CollisionPolicy.Skip => "Пропустить",
        CollisionPolicy.Overwrite => "Перезаписать",
        CollisionPolicy.Ask => "Спрашивать",
        _ => value?.ToString() ?? string.Empty
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
