using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder;

/// <summary>UI-facing snapshot of one recent world (path existence is checked on read).</summary>
public sealed record WorldInfo(string Name, string FullPath, DateTime LastOpenedUtc, bool Exists);

internal sealed record RecentWorldDocument(
    string FullPath,
    string Name,
    DateTime LastOpenedUtc);

/// <summary>
/// Recent worlds stored at config/recent-worlds.json, outside the world folder.
/// Behavior: deduplicate by path (case-insensitive on Windows), move to the top on re-add, keep LRU, max 10.
/// </summary>
public sealed class RecentWorldsService
{
    public const int DefaultMaxCount = 10;

    static readonly object Sync = new();

    static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    readonly ConfigPaths paths;
    readonly SettingsService? settings;
    List<RecentWorldDocument>? entries;
    string stamp = "";

    public event Action<List<WorldInfo>>? RecentWorldsChanged;

    public RecentWorldsService(ConfigPaths? paths = null, SettingsService? settings = null)
    {
        this.settings = settings;
        this.paths = paths ?? settings?.ConfigPaths ?? ConfigPaths.FromEnvironment();
    }

    public ConfigPaths ConfigPaths => paths;

    public List<WorldInfo> GetRecentWorlds(int maxCount = DefaultMaxCount)
    {
        lock (Sync)
        {
            RefreshLocked();
            return BuildInfosLocked(maxCount);
        }
    }

    /// <summary>Add or move a world to the top (deduplicated). Missing paths are reported via Exists=false and never re-searched automatically.</summary>
    public List<WorldInfo> Add(string worldPath, int maxCount = DefaultMaxCount, DateTime? openedUtc = null)
        => Touch(worldPath, maxCount, openedUtc);

    /// <summary>Mark the world as opened now (or at the supplied UTC time) and move it to the top.</summary>
    public List<WorldInfo> Touch(string worldPath, int maxCount = DefaultMaxCount, DateTime? openedUtc = null)
    {
        if (string.IsNullOrWhiteSpace(worldPath))
            return GetRecentWorlds(maxCount);

        string full = Path.GetFullPath(BlockResolver.CleanPath(worldPath));
        string name = SafeName(full);
        DateTime opened = openedUtc?.ToUniversalTime() ?? DateTime.UtcNow;
        List<WorldInfo> result;

        lock (Sync)
        {
            RefreshLocked();
            entries ??= new List<RecentWorldDocument>();

            // Deduplicate: a repeated path replaces its old record and becomes the newest one.
            entries.RemoveAll(e => PathIdentity.Same(e.FullPath, full));
            entries.Insert(0, new RecentWorldDocument(full, name, opened));
            entries.Sort((a, b) => b.LastOpenedUtc.CompareTo(a.LastOpenedUtc));
            TrimLocked(maxCount);
            WriteLocked();
            result = BuildInfosLocked(maxCount);
        }

        RecentWorldsChanged?.Invoke(result);
        return result;
    }

    public List<WorldInfo> Remove(string worldPath, int maxCount = DefaultMaxCount)
    {
        if (string.IsNullOrWhiteSpace(worldPath))
            return GetRecentWorlds(maxCount);

        string full = Path.GetFullPath(BlockResolver.CleanPath(worldPath));
        List<WorldInfo> result;

        lock (Sync)
        {
            RefreshLocked();
            entries ??= new List<RecentWorldDocument>();
            int before = entries.Count;
            entries.RemoveAll(e => PathIdentity.Same(e.FullPath, full));
            if (entries.Count == before)
                return BuildInfosLocked(maxCount);
            WriteLocked();
            result = BuildInfosLocked(maxCount);
        }

        RecentWorldsChanged?.Invoke(result);
        return result;
    }

    public List<WorldInfo> Clear(int maxCount = DefaultMaxCount)
    {
        List<WorldInfo> result;
        lock (Sync)
        {
            entries = new List<RecentWorldDocument>();
            WriteLocked();
            result = BuildInfosLocked(maxCount);
        }

        RecentWorldsChanged?.Invoke(result);
        return result;
    }

    void RefreshLocked()
    {
        if (entries != null)
        {
            string actual = StampLocked();
            if (string.Equals(actual, stamp, StringComparison.Ordinal))
                return;
        }

        entries = ReadOrRecoverLocked();
        stamp = StampLocked();
    }

    List<RecentWorldDocument> ReadOrRecoverLocked()
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(paths.RecentWorldsFile);
        }
        catch (FileNotFoundException)
        {
            return new List<RecentWorldDocument>();
        }
        catch (DirectoryNotFoundException)
        {
            return new List<RecentWorldDocument>();
        }

        List<RecentWorldDocument>? list;
        try
        {
            list = JsonSerializer.Deserialize<List<RecentWorldDocument>>(bytes, ReadOptions);
        }
        catch (JsonException)
        {
            list = null;
        }

        if (list == null)
        {
            AtomicFile.WriteAllBytes(paths.BadRecentWorldsFile, bytes);
            return new List<RecentWorldDocument>();
        }

        // Normalize: drop empty paths, deduplicate, sort by LRU (newest first), trim.
        var seen = new HashSet<string>(PathIdentity.Comparer);
        var normalized = new List<RecentWorldDocument>();
        foreach (RecentWorldDocument item in list.OrderByDescending(x => x.LastOpenedUtc))
        {
            if (string.IsNullOrWhiteSpace(item.FullPath))
                continue;
            string full = Path.GetFullPath(BlockResolver.CleanPath(item.FullPath));
            if (!seen.Add(full))
                continue;
            normalized.Add(new RecentWorldDocument(full, SafeName(full, item.Name), item.LastOpenedUtc));
        }

        return normalized;
    }

    void WriteLocked()
    {
        List<RecentWorldDocument> snapshot = entries ?? new List<RecentWorldDocument>();
        string json = JsonSerializer.Serialize(snapshot, WriteOptions);
        AtomicFile.WriteAllBytes(paths.RecentWorldsFile, new UTF8Encoding(false).GetBytes(json));
        stamp = StampLocked();

        // The Settings contract also exposes RecentWorlds; keep both in sync (one writer here).
        settings?.Update(s => s with { RecentWorlds = snapshot.Select(x => x.FullPath).ToList() });
    }

    string StampLocked()
    {
        if (!File.Exists(paths.RecentWorldsFile))
            return "missing";
        var info = new FileInfo(paths.RecentWorldsFile);
        return info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + info.LastWriteTimeUtc.Ticks;
    }

    void TrimLocked(int maxCount)
    {
        int limit = maxCount <= 0 ? DefaultMaxCount : maxCount;
        if (entries == null || entries.Count <= limit)
            return;
        entries.RemoveRange(limit, entries.Count - limit);
    }

    List<WorldInfo> BuildInfosLocked(int maxCount)
    {
        var result = new List<WorldInfo>();
        if (entries == null)
            return result;
        int limit = maxCount <= 0 ? DefaultMaxCount : maxCount;
        foreach (RecentWorldDocument item in entries.Take(limit))
        {
            bool exists = Directory.Exists(item.FullPath);
            result.Add(new WorldInfo(item.Name, item.FullPath, item.LastOpenedUtc, exists));
        }

        return result;
    }

    static string SafeName(string fullPath, string? hint = null)
    {
        if (!string.IsNullOrWhiteSpace(hint))
            return hint.Trim();
        string name = WorldPaths.WorldName(fullPath);
        return string.IsNullOrWhiteSpace(name) ? fullPath : name;
    }
}
