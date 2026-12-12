using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ChunkBuilder.Infrastructure;

/// <summary>
/// Иконки интерфейса из Assets/Icons. Ресурсы загружаются один раз и живут до конца
/// процесса: один и тот же IImage используется во всех местах без повторного декодирования.
/// </summary>
public static class AppIcons
{
    private static readonly Dictionary<string, IImage> Cache = new(StringComparer.Ordinal);
    private static readonly object Sync = new();

    public static IImage Backup => Get("backup");
    public static IImage Chest => Get("chest");
    public static IImage Create => Get("create");
    public static IImage Folder => Get("folder");
    public static IImage Generation => Get("generation");
    public static IImage Import => Get("import");
    public static IImage Pin => Get("pin");
    public static IImage Preview => Get("preview");
    public static IImage Redactor => Get("redactor");
    public static IImage Settings => Get("settings");
    public static IImage Sign => Get("sign");
    public static IImage Upload => Get("upload");
    public static IImage Warning => Get("warning");
    public static IImage World => Get("world");

    /// <summary>Получить иконку по ключу (имя файла без расширения).</summary>
    public static IImage Get(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Ключ иконки не задан.", nameof(key));

        lock (Sync)
        {
            if (Cache.TryGetValue(key, out IImage? cached)) return cached;

            string assembly = typeof(AppIcons).Assembly.GetName().Name ?? "ChunkBuilder.Ui";
            var uri = new Uri($"avares://{assembly}/Assets/Icons/{key}.png");
            using Stream stream = AssetLoader.Open(uri);
            var bitmap = new Bitmap(stream);
            Cache[key] = bitmap;
            return bitmap;
        }
    }
}
