using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using ChunkBuilder.Infrastructure;

namespace ChunkBuilder.Converters;

/// <summary>Ключ иконки (имя файла без расширения) → кэшированный IImage из Avalonia-ресурсов.</summary>
public sealed class IconKeyConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key && key.Length > 0 ? AppIcons.Get(key) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}
