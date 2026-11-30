using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Platform;
using Avalonia.Styling;
using ChunkBuilder.Converters;
using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>
/// UI-настройка темы. Core не хранит тему, поэтому выбор лежит в config/theme.json
/// рядом с settings.json (вне папки мира). Системная тема читается только один раз —
/// при старте или по нажатию «Авто»; ручной выбор Light/Dark перекрывает её до «Авто».
/// </summary>
public sealed class ThemeService
{
    static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string file;
    private bool appliedDark;

    public ThemeService(ConfigPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        file = Path.Combine(paths.ConfigDir, "theme.json");
        Mode = Read();
    }

    public event Action? ThemeChanged;

    public ThemeMode Mode { get; private set; }

    /// <summary>Тема, реально применённая в этом запуске.</summary>
    public bool IsDark => appliedDark;

    /// <summary>Приложить тему при старте: авто — по системе, иначе сохранённый ручной выбор.</summary>
    public void ApplyStartupTheme() =>
        Apply(Mode == ThemeMode.Auto ? SystemPrefersDark() : Mode == ThemeMode.Dark);

    /// <summary>Ручной переключатель «Светлая / Темная»: система больше не опрашивается.</summary>
    public void SetManual(bool dark)
    {
        Mode = dark ? ThemeMode.Dark : ThemeMode.Light;
        Save();
        Apply(dark);
    }

    /// <summary>Кнопка «Авто»: снова включить одноразовое определение темы системы.</summary>
    public void UseAuto()
    {
        Mode = ThemeMode.Auto;
        Save();
        Apply(SystemPrefersDark());
    }

    private void Apply(bool dark)
    {
        appliedDark = dark;
        ThemeVariant variant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        if (Avalonia.Application.Current is not null)
            Avalonia.Application.Current.RequestedThemeVariant = variant;

        ThemePaletteBrushes.Refresh(variant);
        ThemeChanged?.Invoke();
    }

    private bool SystemPrefersDark()
    {
        try
        {
            PlatformColorValues? values = Avalonia.Application.Current?.PlatformSettings?.GetColorValues();
            return values?.ThemeVariant == PlatformThemeVariant.Dark;
        }
        catch (Exception)
        {
            // Платформа может не сообщать системную тему — остаёмся на светлой.
            return false;
        }
    }

    private ThemeMode Read()
    {
        try
        {
            if (!File.Exists(file))
                return ThemeMode.Auto;

            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                (document.RootElement.TryGetProperty("mode", out JsonElement stored) ||
                 document.RootElement.TryGetProperty("Mode", out stored)) &&
                Enum.TryParse(stored.GetString(), ignoreCase: true, out ThemeMode parsed) &&
                Enum.IsDefined(parsed))
                return parsed;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            // Битый или недоступный файл не должен мешать запуску: считаем режим авто.
        }

        return ThemeMode.Auto;
    }

    private void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(new ThemeDocument { Mode = Mode.ToString() }, WriteOptions);
            AtomicFile.WriteAllBytes(file, new UTF8Encoding(false).GetBytes(json));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Тема применяется в памяти даже если записать настройку не удалось.
        }
    }

    private sealed class ThemeDocument
    {
        public string Mode { get; set; } = nameof(ThemeMode.Auto);
    }
}
