using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder;

/// <summary>
/// UI settings contract. SettingsService hands out a copy and normalizes every write, so
/// callers cannot mutate stored state; a record keeps value semantics for comparisons.
/// </summary>
public sealed record Settings
{
    public List<string> RecentWorlds { get; set; } = new();
    public string? LastWorld { get; set; }
    public string? BackupRoot { get; set; }
    public int BackupLimitPerWorld { get; set; } = 20;
    public string DefaultLighting { get; set; } = "SUN";
    public string DefaultChunkConflict { get; set; } = "replace";
    public string DefaultChestConflict { get; set; } = "skip";
    public int BufferChunks { get; set; } = 5;
    public bool KillLayerEnabled { get; set; }
    public ushort? LastBlockId { get; set; }
    public byte? LastData { get; set; }
    public string Language { get; set; } = "ru";
    public int ScriptChunkWarningThreshold { get; set; } = 8192;
    public string ScriptBackupMode { get; set; } = "touched";
    public int ScriptDefaultLight { get; set; } = 1;

    /// <summary>Generation threads: 0 = «Все» (all cores, Android ≤ 4), otherwise 1..CPU.</summary>
    public int GenerationThreads { get; set; }

    public static Settings CreateDefault() => new();

    /// <summary>Independent copy for callers and for modifiers.</summary>
    public Settings Copy() => this with { RecentWorlds = new List<string>(RecentWorlds) };
}

/// <summary>
/// Settings stored at config/settings.json. Writes are atomic; a torn or invalid JSON document
/// is preserved as settings.json.bad and replaced with defaults.
/// </summary>
public sealed class SettingsService
{
    static readonly object Sync = new();

    static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    readonly ConfigPaths paths;
    Settings? current;
    string stamp = "";

    public event Action<Settings>? SettingsChanged;

    public SettingsService(ConfigPaths? paths = null)
    {
        this.paths = paths ?? ConfigPaths.FromEnvironment();
    }

    public ConfigPaths ConfigPaths => paths;

    public Settings GetCurrent()
    {
        lock (Sync)
        {
            RefreshLocked();
            return current!.Copy();
        }
    }

    /// <summary>Contract overload: the modifier receives an independent copy.</summary>
    public void Update(Action<Settings> modifier)
    {
        if (modifier is null)
            throw new ArgumentNullException(nameof(modifier));

        Commit(source =>
        {
            modifier(source);
            return source;
        });
    }

    /// <summary>Functional overload for record-style updates.</summary>
    public void Update(Func<Settings, Settings> modifier)
    {
        if (modifier is null)
            throw new ArgumentNullException(nameof(modifier));

        Commit(modifier);
    }

    void Commit(Func<Settings, Settings> modifier)
    {
        Settings updated;
        lock (Sync)
        {
            RefreshLocked();
            updated = Normalize(modifier(current!.Copy()) ?? throw new InvalidOperationException("Настройки не могут быть null."));
            WriteLocked(updated);
            current = updated;
        }

        SettingsChanged?.Invoke(updated.Copy());
    }

    /// <summary>Re-reads the file (for a UI that shares settings with a CLI process).</summary>
    public void Reload()
    {
        lock (Sync)
        {
            current = ReadOrRecoverLocked();
        }
    }

    void RefreshLocked()
    {
        if (current == null)
        {
            if (!File.Exists(paths.SettingsFile))
            {
                Settings defaults = Settings.CreateDefault();
                WriteLocked(defaults);
                current = defaults;
                return;
            }

            current = ReadOrRecoverLocked();
            return;
        }

        string actual = StampLocked();
        if (!string.Equals(actual, stamp, StringComparison.Ordinal))
            current = ReadOrRecoverLocked();
    }

    Settings ReadOrRecoverLocked()
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(paths.SettingsFile);
        }
        catch (FileNotFoundException)
        {
            Settings defaults = Settings.CreateDefault();
            WriteLocked(defaults);
            return defaults;
        }
        catch (DirectoryNotFoundException)
        {
            Settings defaults = Settings.CreateDefault();
            WriteLocked(defaults);
            return defaults;
        }

        SettingsDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<SettingsDocument>(bytes, ReadOptions);
        }
        catch (JsonException)
        {
            document = null;
        }

        if (document == null)
        {
            AtomicFile.WriteAllBytes(paths.BadSettingsFile, bytes);
            Settings defaults = Settings.CreateDefault();
            WriteLocked(defaults);
            return defaults;
        }

        return Normalize(document.ToSettings());
    }

    void WriteLocked(Settings settings)
    {
        string json = JsonSerializer.Serialize(SettingsDocument.From(settings), WriteOptions);
        AtomicFile.WriteAllBytes(paths.SettingsFile, new UTF8Encoding(false).GetBytes(json));
        stamp = StampLocked();
    }

    string StampLocked()
    {
        if (!File.Exists(paths.SettingsFile))
            return "missing";
        var info = new FileInfo(paths.SettingsFile);
        return info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + info.LastWriteTimeUtc.Ticks;
    }

    static Settings Normalize(Settings source)
    {
        var seen = new HashSet<string>(PathIdentity.Comparer);
        var recent = new List<string>();
        foreach (string? item in source.RecentWorlds ?? new List<string>())
        {
            if (string.IsNullOrWhiteSpace(item))
                continue;
            string path = item.Trim();
            if (seen.Add(path))
                recent.Add(path);
        }

        return new Settings
        {
            RecentWorlds = recent,
            LastWorld = TrimToNull(source.LastWorld),
            BackupRoot = TrimToNull(source.BackupRoot),
            BackupLimitPerWorld = Math.Max(0, source.BackupLimitPerWorld),
            DefaultLighting = BlankTo(source.DefaultLighting, "SUN"),
            DefaultChunkConflict = BlankTo(source.DefaultChunkConflict, "replace"),
            DefaultChestConflict = BlankTo(source.DefaultChestConflict, "skip"),
            BufferChunks = Math.Max(0, source.BufferChunks),
            KillLayerEnabled = source.KillLayerEnabled,
            LastBlockId = source.LastBlockId,
            LastData = source.LastData,
            Language = BlankTo(source.Language, "ru"),
            ScriptChunkWarningThreshold = Math.Max(0, source.ScriptChunkWarningThreshold),
            ScriptBackupMode = NormalizeScriptBackupMode(source.ScriptBackupMode),
            ScriptDefaultLight = Math.Clamp(source.ScriptDefaultLight, 0, 15),
            GenerationThreads = Math.Clamp(source.GenerationThreads, 0, GenerateOperation.MaxThreads)
        };
    }

    static string NormalizeScriptBackupMode(string? value)
        => string.Equals(value?.Trim(), "none", StringComparison.OrdinalIgnoreCase) ? "none" : "touched";

    static string? TrimToNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    static string BlankTo(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    sealed class SettingsDocument
    {
        public List<string>? RecentWorlds { get; set; } = new();
        public string? LastWorld { get; set; }
        public string? BackupRoot { get; set; }
        public int BackupLimitPerWorld { get; set; } = 20;
        public string? DefaultLighting { get; set; } = "SUN";
        public string? DefaultChunkConflict { get; set; } = "replace";
        public string? DefaultChestConflict { get; set; } = "skip";
        public int BufferChunks { get; set; } = 5;
        public bool KillLayerEnabled { get; set; }
        public ushort? LastBlockId { get; set; }
        public byte? LastData { get; set; }
        public string? Language { get; set; } = "ru";
        public int ScriptChunkWarningThreshold { get; set; } = 8192;
        public string? ScriptBackupMode { get; set; } = "touched";
        public int ScriptDefaultLight { get; set; } = 1;
        public int GenerationThreads { get; set; }

        public static SettingsDocument From(Settings settings) => new()
        {
            RecentWorlds = new List<string>(settings.RecentWorlds),
            LastWorld = settings.LastWorld,
            BackupRoot = settings.BackupRoot,
            BackupLimitPerWorld = settings.BackupLimitPerWorld,
            DefaultLighting = settings.DefaultLighting,
            DefaultChunkConflict = settings.DefaultChunkConflict,
            DefaultChestConflict = settings.DefaultChestConflict,
            BufferChunks = settings.BufferChunks,
            KillLayerEnabled = settings.KillLayerEnabled,
            LastBlockId = settings.LastBlockId,
            LastData = settings.LastData,
            Language = settings.Language,
            ScriptChunkWarningThreshold = settings.ScriptChunkWarningThreshold,
            ScriptBackupMode = settings.ScriptBackupMode,
            ScriptDefaultLight = settings.ScriptDefaultLight,
            GenerationThreads = settings.GenerationThreads
        };

        public Settings ToSettings() => new()
        {
            RecentWorlds = new List<string>(RecentWorlds ?? new List<string>()),
            LastWorld = LastWorld,
            BackupRoot = BackupRoot,
            BackupLimitPerWorld = BackupLimitPerWorld,
            DefaultLighting = DefaultLighting ?? "SUN",
            DefaultChunkConflict = DefaultChunkConflict ?? "replace",
            DefaultChestConflict = DefaultChestConflict ?? "skip",
            BufferChunks = BufferChunks,
            KillLayerEnabled = KillLayerEnabled,
            LastBlockId = LastBlockId,
            LastData = LastData,
            Language = Language ?? "ru",
            ScriptChunkWarningThreshold = ScriptChunkWarningThreshold,
            ScriptBackupMode = ScriptBackupMode ?? "touched",
            ScriptDefaultLight = ScriptDefaultLight,
            GenerationThreads = GenerationThreads
        };
    }
}
