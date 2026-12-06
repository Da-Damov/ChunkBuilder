using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>
/// UI-настройки внешнего вида (размеры иконок/шрифтов, раскладка навигации). Хранятся
/// отдельно от Core Settings в config/ui-preferences.json рядом с settings.json.
/// Запись атомарная, битый файл игнорируется.
/// </summary>
public sealed class UiPreferencesService
{
    // Desktop: иконки 28, шрифты 16/12; Android сохраняет прежние компактные значения.
    public const double DesktopDefaultSidebarIconSize = 28;
    public const double DesktopDefaultSidebarFontSize = 16;
    public const double DesktopDefaultSectionIconSize = 28;
    public const double DesktopDefaultSectionFontSize = 12;

    public const double AndroidDefaultSidebarIconSize = 18;
    public const double AndroidDefaultSidebarFontSize = 12.5;
    public const double AndroidDefaultSectionIconSize = 18;
    public const double AndroidDefaultSectionFontSize = 12.5;

    public static double DefaultSidebarIconSize => OperatingSystem.IsAndroid()
        ? AndroidDefaultSidebarIconSize
        : DesktopDefaultSidebarIconSize;

    public static double DefaultSidebarFontSize => OperatingSystem.IsAndroid()
        ? AndroidDefaultSidebarFontSize
        : DesktopDefaultSidebarFontSize;

    public static double DefaultSectionIconSize => OperatingSystem.IsAndroid()
        ? AndroidDefaultSectionIconSize
        : DesktopDefaultSectionIconSize;

    public static double DefaultSectionFontSize => OperatingSystem.IsAndroid()
        ? AndroidDefaultSectionFontSize
        : DesktopDefaultSectionFontSize;

    public const double MinSize = 10;
    public const double MaxSize = 28;

    /// <summary>ПК по умолчанию — вертикальная навигация слева, Android — горизонтальная снизу.</summary>
    public static ShellLayoutMode DefaultLayout => OperatingSystem.IsAndroid()
        ? ShellLayoutMode.HorizontalEnd
        : ShellLayoutMode.VerticalStart;

    static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string file;

    public UiPreferencesService(ConfigPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        file = Path.Combine(paths.ConfigDir, "ui-preferences.json");
        Load();
    }

    public event Action? Changed;

    public double SidebarIconSize { get; private set; } = DefaultSidebarIconSize;
    public double SidebarFontSize { get; private set; } = DefaultSidebarFontSize;
    public double SectionIconSize { get; private set; } = DefaultSectionIconSize;
    public double SectionFontSize { get; private set; } = DefaultSectionFontSize;
    public ShellLayoutMode Layout { get; private set; } = DefaultLayout;

    public void Update(double sidebarIconSize, double sidebarFontSize, double sectionIconSize, double sectionFontSize)
    {
        SidebarIconSize = Clamp(sidebarIconSize);
        SidebarFontSize = Clamp(sidebarFontSize);
        SectionIconSize = Clamp(sectionIconSize);
        SectionFontSize = Clamp(sectionFontSize);
        Save();
        ApplyResources();
        Changed?.Invoke();
    }

    /// <summary>Раскладка навигации: перестраивается оболочкой, ресурсы не меняются.</summary>
    public void UpdateLayout(ShellLayoutMode layout)
    {
        if (Layout == layout)
            return;
        Layout = layout;
        Save();
        Changed?.Invoke();
    }

    public void ApplyResources()
    {
        if (Avalonia.Application.Current is not { } app) return;
        app.Resources["SidebarNavIconSize"] = SidebarIconSize;
        app.Resources["SidebarNavFontSize"] = SidebarFontSize;
        app.Resources["SectionItemIconSize"] = SectionIconSize;
        app.Resources["SectionItemFontSize"] = SectionFontSize;
    }

    private static double Clamp(double value)
        => double.IsFinite(value) ? Math.Clamp(Math.Round(value), MinSize, MaxSize) : DefaultSidebarFontSize;

    private static ShellLayoutMode? ParseLayout(string? value)
        => Enum.TryParse(value, ignoreCase: true, out ShellLayoutMode mode) && Enum.IsDefined(mode)
            ? mode
            : null;

    private void Load()
    {
        try
        {
            if (!File.Exists(file)) return;
            UiPreferencesDocument? doc = JsonSerializer.Deserialize<UiPreferencesDocument>(File.ReadAllBytes(file), ReadOptions);
            if (doc is null) return;
            SidebarIconSize = Clamp(doc.SidebarIconSize ?? DefaultSidebarIconSize);
            SidebarFontSize = Clamp(doc.SidebarFontSize ?? DefaultSidebarFontSize);
            SectionIconSize = Clamp(doc.SectionIconSize ?? DefaultSectionIconSize);
            SectionFontSize = Clamp(doc.SectionFontSize ?? DefaultSectionFontSize);
            Layout = ParseLayout(doc.Layout) ?? DefaultLayout;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Битый файл не должен ломать запуск UI.
        }
    }

    private void Save()
    {
        try
        {
            var doc = new UiPreferencesDocument
            {
                SidebarIconSize = SidebarIconSize,
                SidebarFontSize = SidebarFontSize,
                SectionIconSize = SectionIconSize,
                SectionFontSize = SectionFontSize,
                Layout = Layout.ToString()
            };
            string json = JsonSerializer.Serialize(doc, WriteOptions);
            AtomicFile.WriteAllBytes(file, new UTF8Encoding(false).GetBytes(json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Настройка уже применена в памяти.
        }
    }

    private sealed class UiPreferencesDocument
    {
        public double? SidebarIconSize { get; set; }
        public double? SidebarFontSize { get; set; }
        public double? SectionIconSize { get; set; }
        public double? SectionFontSize { get; set; }
        public string? Layout { get; set; }
    }
}
