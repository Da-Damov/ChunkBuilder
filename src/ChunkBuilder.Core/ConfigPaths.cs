namespace ChunkBuilder;

/// <summary>
/// Permanent UI settings live outside the world folder.
/// Windows: %APPDATA%\ChunkBuilder. Linux: $XDG_CONFIG_HOME or ~/.config/ChunkBuilder.
/// CHUNK_BUILDER_CONFIG overrides the root (the same way CHUNK_BUILDER_DATA overrides data paths).
/// </summary>
public sealed class ConfigPaths
{
    public string Root { get; }

    public string ConfigDir => Path.Combine(Root, "config");
    public string SettingsFile => Path.Combine(ConfigDir, "settings.json");
    public string BadSettingsFile => SettingsFile + ".bad";
    public string RecentWorldsFile => Path.Combine(ConfigDir, "recent-worlds.json");
    public string BadRecentWorldsFile => RecentWorldsFile + ".bad";

    public ConfigPaths(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("Пустой каталог настроек.", nameof(root));
        Root = Path.GetFullPath(root);
    }

    public static ConfigPaths FromEnvironment()
    {
        string? overrideRoot = Environment.GetEnvironmentVariable("CHUNK_BUILDER_CONFIG");
        if (!string.IsNullOrWhiteSpace(overrideRoot))
            return new ConfigPaths(BlockResolver.CleanPath(overrideRoot));

        string root;
        if (OperatingSystem.IsWindows())
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChunkBuilder");
        }
        else
        {
            string? xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            root = string.IsNullOrWhiteSpace(xdg)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ChunkBuilder")
                : Path.Combine(xdg, "ChunkBuilder");
        }

        return new ConfigPaths(root);
    }

    public void EnsureCreated() => Directory.CreateDirectory(ConfigDir);
}
