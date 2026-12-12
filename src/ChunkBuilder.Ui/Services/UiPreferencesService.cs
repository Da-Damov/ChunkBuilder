using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>
/// UI-настройки внешнего вида (размеры иконок/шрифтов, раскладка навигации, область превью,
/// избранные и недавние пресеты). Хранятся отдельно от Core Settings в
/// config/ui-preferences.json рядом с settings.json. Запись атомарная, битый файл игнорируется.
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

    /// <summary>Допустимые области превью в чанках по стороне (ui-flow §6); 1×1 нормализуется в 2×2.</summary>
    public static readonly int[] PreviewChunkSizes = { 2, 4, 8, 16, 32 };

    /// <summary>На телефоне превью по умолчанию меньше: 2×2 чанка вместо 4×4.</summary>
    public static int DefaultPreviewChunkSize => OperatingSystem.IsAndroid() ? 2 : 4;

    /// <summary>Верхняя граница явного шага рендера превью; 0 — «Авто».</summary>
    public const int MaxPreviewStep = 1024;

    public const int MaxRecentPresets = 10;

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
    private readonly List<string> favoritePresetIds = new();
    private readonly List<string> recentPresetIds = new();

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

    /// <summary>Сторона области превью в чанках: 2/4/8/16/32.</summary>
    public int PreviewChunkSize { get; private set; } = DefaultPreviewChunkSize;

    /// <summary>Шаг рендера превью: 0 — «Авто», иначе 1..1024 (ui-flow §6).</summary>
    public int PreviewStep { get; private set; }

    /// <summary>Последний выбранный вид превью: 2D или 3D.</summary>
    public bool Preview3D { get; private set; }

    public IReadOnlyList<string> FavoritePresetIds => favoritePresetIds;
    public IReadOnlyList<string> RecentPresetIds => recentPresetIds;
    public string? LastPresetId { get; private set; }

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

    /// <summary>Область, вид и шаг превью запоминаются между сессиями (ui-flow §6).</summary>
    public void UpdatePreview(int chunkSize, bool is3D, int step)
    {
        int size = NormalizePreviewSize(chunkSize);
        int normalizedStep = NormalizePreviewStep(step);
        if (PreviewChunkSize == size && Preview3D == is3D && PreviewStep == normalizedStep)
            return;
        PreviewChunkSize = size;
        Preview3D = is3D;
        PreviewStep = normalizedStep;
        Save();
        Changed?.Invoke();
    }

    public bool IsFavoritePreset(string id) => favoritePresetIds.Contains(id, StringComparer.Ordinal);

    public void ToggleFavoritePreset(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        int index = favoritePresetIds.FindIndex(existing => string.Equals(existing, id, StringComparison.Ordinal));
        if (index >= 0)
            favoritePresetIds.RemoveAt(index);
        else
            favoritePresetIds.Add(id);
        Save();
        Changed?.Invoke();
    }

    /// <summary>Недавние пресеты: последний сверху, без дублей, не длиннее лимита.</summary>
    public void PushRecentPreset(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        recentPresetIds.RemoveAll(existing => string.Equals(existing, id, StringComparison.Ordinal));
        recentPresetIds.Insert(0, id);
        while (recentPresetIds.Count > MaxRecentPresets)
            recentPresetIds.RemoveAt(recentPresetIds.Count - 1);
        Save();
        Changed?.Invoke();
    }

    public void SetLastPreset(string? id)
    {
        string? next = string.IsNullOrWhiteSpace(id) ? null : id;
        if (string.Equals(LastPresetId, next, StringComparison.Ordinal))
            return;
        LastPresetId = next;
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

    /// <summary>Область превью приводится к одному из допустимых значений 2/4/8/16/32.</summary>
    public static int NormalizePreviewSize(int value)
    {
        int best = PreviewChunkSizes[0];
        foreach (int allowed in PreviewChunkSizes)
        {
            if (Math.Abs(allowed - value) < Math.Abs(best - value))
                best = allowed;
        }

        return best;
    }

    /// <summary>Шаг рендера: 0 — «Авто», иначе 1..1024; отрицательные значения тоже «Авто».</summary>
    public static int NormalizePreviewStep(int value)
        => value <= 0 ? 0 : Math.Clamp(value, 1, MaxPreviewStep);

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
            PreviewChunkSize = NormalizePreviewSize(doc.PreviewChunkSize ?? DefaultPreviewChunkSize);
            Preview3D = doc.Preview3D ?? false;
            PreviewStep = NormalizePreviewStep(doc.PreviewStep ?? 0);
            LastPresetId = string.IsNullOrWhiteSpace(doc.LastPresetId) ? null : doc.LastPresetId;
            if (doc.FavoritePresetIds is { } favorites)
                favoritePresetIds.AddRange(favorites.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal));
            if (doc.RecentPresetIds is { } recents)
                recentPresetIds.AddRange(recents.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal));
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
                Layout = Layout.ToString(),
                PreviewChunkSize = PreviewChunkSize,
                Preview3D = Preview3D,
                PreviewStep = PreviewStep,
                FavoritePresetIds = favoritePresetIds.ToList(),
                RecentPresetIds = recentPresetIds.ToList(),
                LastPresetId = LastPresetId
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
        public int? PreviewChunkSize { get; set; }
        public bool? Preview3D { get; set; }
        public int? PreviewStep { get; set; }
        public List<string>? FavoritePresetIds { get; set; }
        public List<string>? RecentPresetIds { get; set; }
        public string? LastPresetId { get; set; }
    }
}
