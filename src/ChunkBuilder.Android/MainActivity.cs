using Android.App;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Avalonia.Android;

namespace ChunkBuilder.Android;

[Activity(
    Label = "ChunkBuilder",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    /// <summary>Корень распакованных встроенных пресетов и шаблонов для UI-сервисов.</summary>
    public const string BundledRootVariable = "CHUNK_BUILDER_BUNDLED_ROOT";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        ExtractBundledAssets();
        base.OnCreate(savedInstanceState);
    }

    /// <summary>
    /// APK-assets нельзя читать как обычные файлы: при первом старте (и после обновления)
    /// Presets/ и Template/ копируются в приватный каталог данных, путь передаётся через
    /// переменную окружения. Повторный старт использует маркер версии.
    /// </summary>
    void ExtractBundledAssets()
    {
        string? files = FilesDir?.AbsolutePath;
        AssetManager? assets = Assets;
        if (string.IsNullOrWhiteSpace(files) || assets == null)
            return;

        string target = Path.Combine(files, "bundled");
        string version = typeof(MainActivity).Assembly.GetName().Version?.ToString() ?? "1";
        string marker = Path.Combine(target, ".version");
        try
        {
            bool ready = File.Exists(marker)
                         && string.Equals(File.ReadAllText(marker), version, StringComparison.Ordinal)
                         && Directory.Exists(Path.Combine(target, "Presets"))
                         && Directory.Exists(Path.Combine(target, "Template"));
            if (!ready)
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
                Directory.CreateDirectory(target);
                CopyAssetTree(assets, "Presets", Path.Combine(target, "Presets"));
                CopyAssetTree(assets, "Template", Path.Combine(target, "Template"));
                File.WriteAllText(marker, version);
            }

            System.Environment.SetEnvironmentVariable(BundledRootVariable, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or Java.IO.IOException)
        {
            // Без встроенных пресетов приложение всё равно работает на пользовательском каталоге.
        }
    }

    static void CopyAssetTree(AssetManager assets, string assetPath, string destination)
    {
        string[]? children = assets.List(assetPath);
        if (children == null || children.Length == 0)
        {
            // Файл (или пустая папка): копируем потоком.
            string? directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            using Stream? input = assets.Open(assetPath);
            if (input == null)
                return;
            using var output = File.Create(destination);
            input.CopyTo(output);
            return;
        }

        Directory.CreateDirectory(destination);
        foreach (string child in children)
            CopyAssetTree(assets, assetPath + "/" + child, Path.Combine(destination, child));
    }
}
