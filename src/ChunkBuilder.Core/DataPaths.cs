namespace ChunkBuilder;

/// <summary>
/// Permanent service files (backups, journal, locks) live outside the world folder.
/// Windows: %APPDATA%\ChunkBuilder. Linux: $XDG_DATA_HOME or ~/.local/share/ChunkBuilder.
/// The UI may override the root with --backup-root / CHUNK_BUILDER_DATA.
/// </summary>
public sealed class DataPaths
{
    public string Root { get; }

    public string BackupsDir => Path.Combine(Root, "backups");
    public string LocksDir => Path.Combine(Root, "locks");
    public string JournalFile => Path.Combine(Root, "journal.jsonl");

    /// <summary>Raw .chunk/.chest files produced by cut. Always outside the game world folder.</summary>
    public string CutDir => Path.Combine(Root, "Cut");

    /// <summary>.bsbuild archives produced by export. Always outside the game world folder.</summary>
    public string ExportDir => Path.Combine(Root, "Export");

    public DataPaths(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("Пустой каталог данных.", nameof(root));
        Root = Path.GetFullPath(root);
    }

    public static DataPaths FromEnvironment()
    {
        string? overrideRoot = Environment.GetEnvironmentVariable("CHUNK_BUILDER_DATA");
        if (!string.IsNullOrWhiteSpace(overrideRoot))
            return new DataPaths(BlockResolver.CleanPath(overrideRoot));

        string root;
        if (OperatingSystem.IsWindows())
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChunkBuilder");
        }
        else
        {
            string? xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(xdg))
            {
                root = Path.Combine(xdg, "ChunkBuilder");
            }
            else
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                root = Path.Combine(home, ".local", "share", "ChunkBuilder");
            }
        }

        return new DataPaths(root);
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(LocksDir);
        Directory.CreateDirectory(CutDir);
        Directory.CreateDirectory(ExportDir);
    }

    /// <summary>Deletes leftover .tmpwrite files under the data root (startup cleanup).</summary>
    public int CleanupStaleTemp() => AtomicFile.CleanupStale(Root);
}
