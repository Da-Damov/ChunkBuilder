using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace ChunkBuilder.Converters;

/// <summary>Активный пункт боковой навигации: синий фон.</summary>
public sealed class ActiveBackgroundConverter : IValueConverter
{
    private static readonly SolidColorBrush Active = new(Color.Parse("#0F62FE"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Active : Brushes.Transparent;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Активный пункт боковой навигации: белый текст.</summary>
public sealed class ActiveForegroundConverter : IValueConverter
{
    private static readonly IBrush Active = Brushes.White;
    private static readonly IBrush Inactive = new SolidColorBrush(Color.Parse("#5A6472"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Active : Inactive;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Активный пункт нижней навигации: синий текст на прозрачном фоне.</summary>
public sealed class ActiveTextBrushConverter : IValueConverter
{
    private static readonly IBrush Active = new SolidColorBrush(Color.Parse("#0F62FE"));
    private static readonly IBrush Inactive = new SolidColorBrush(Color.Parse("#5A6472"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Active : Inactive;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Цвет бейджа журнала: успех / отмена / ошибка.</summary>
public sealed class StatusBrushConverter : IValueConverter
{
    private static readonly IBrush Ok = new SolidColorBrush(Color.Parse("#198038"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#B98900"));
    private static readonly IBrush Danger = new SolidColorBrush(Color.Parse("#DA1E28"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#5A6472"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() switch
        {
            "успех" or "ok" or "dry-run" => Ok,
            "частично" or "partial" or "отмена" or "cancelled" => Warn,
            "ошибка" or "error" => Danger,
            _ => Muted
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Размер бэкапа в МБ с русской десятичной запятой.</summary>
public sealed class FileSizeConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes) return "—";
        double mb = bytes / 1024d / 1024d;
        return mb.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU")) + " МБ";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}
