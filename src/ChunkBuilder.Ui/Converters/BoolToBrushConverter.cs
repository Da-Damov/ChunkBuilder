using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace ChunkBuilder.Converters;

/// <summary>Активный пункт боковой навигации: синий фон.</summary>
public sealed class ActiveBackgroundConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? ThemePaletteBrushes.Accent : Brushes.Transparent;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Активный пункт боковой навигации: белый текст на акценте.</summary>
public sealed class ActiveForegroundConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Brushes.White : ThemePaletteBrushes.Muted;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Активный пункт нижней навигации: акцентный текст на прозрачном фоне.</summary>
public sealed class ActiveTextBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? ThemePaletteBrushes.Accent : ThemePaletteBrushes.Muted;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Цвет бейджа журнала: успех / отмена / ошибка.</summary>
public sealed class StatusBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() switch
        {
            "успех" or "ok" or "dry-run" => ThemePaletteBrushes.Ok,
            "частично" or "partial" or "отмена" or "cancelled" => ThemePaletteBrushes.Warn,
            "ошибка" or "error" => ThemePaletteBrushes.Danger,
            _ => ThemePaletteBrushes.Muted
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Размер бэкапа: меньше 128 КБ — в КБ, иначе в МБ (русская локаль).</summary>
public sealed class FileSizeConverter : IValueConverter
{
    const double Kilobyte = 1024d;
    const double Megabyte = 1024d * 1024d;
    const double KilobyteThreshold = 128d;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes) return "—";
        if (bytes < KilobyteThreshold * Kilobyte)
            return (bytes / Kilobyte).ToString("0.0", CultureInfo.GetCultureInfo("ru-RU")) + " КБ";
        return (bytes / Megabyte).ToString("0.0", CultureInfo.GetCultureInfo("ru-RU")) + " МБ";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}
