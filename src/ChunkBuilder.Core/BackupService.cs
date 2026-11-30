using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder;

/// <summary>UI contract record for the backup list.</summary>
public sealed record BackupInfo(
    string OpId,
    DateTime CreatedUtc,
    string WorldName,
    string BackupPath,
    string OperationType,
    string Status,
    int FileCount);

/// <summary>Scope of a manual backup: selected chunk range or the entire world folder.</summary>
public enum BackupScope
{
    CurrentRange,
    WholeWorld
}

/// <summary>Read-only preview of a manual backup; no files are written while building it.</summary>
public sealed record BackupPlan(
    string WorldPath,
    string WorldName,
    BackupScope Scope,
    IReadOnlyList<string> Files,
    int ChunkCount,
    int ChestCount,
    long Bytes,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>Contents of operation.json inside a backup folder.</summary>
public sealed class OperationMetadata
{
    public string OpId { get; set; } = "";
    public string CreatedAtUtc { get; set; } = "";
    public string Type { get; set; } = "";
    public string WorldName { get; set; } = "";
    public string WorldPath { get; set; } = "";
    public Dictionary<string, string> Parameters { get; set; } = new();
    public List<string> Create { get; set; } = new();
    public List<string> Overwrite { get; set; } = new();
    public List<string> Delete { get; set; } = new();
    public List<string> Files { get; set; } = new();
    public BackupResultInfo Result { get; set; } = new();
}

public sealed class BackupResultInfo
{
    public string Status { get; set; } = "inProgress";
    public int Written { get; set; }
    public int Failed { get; set; }
    public int Cancelled { get; set; }
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

/// <summary>
/// Backup = zip of every existing affected file (relative paths from the world root) plus
/// operation.json. Layout: data/backups/&lt;worldName&gt;/&lt;yyyyMMdd-HHmmss&gt;-&lt;opId&gt;/
/// {snapshot.zip, operation.json}.
/// </summary>
public sealed class BackupService
{
    static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static readonly JsonSerializerOptions JsonReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    readonly DataPaths paths;

    public BackupService(DataPaths? paths = null)
    {
        this.paths = paths ?? DataPaths.FromEnvironment();
    }

    public DataPaths DataPaths => paths;

    /// <summary>
    /// Read-only plan for the manual backup dialog. CurrentRange reuses the .bsbuild export
    /// selection; WholeWorld reuses the whole-world enumeration shared with WorldTransfer.
    /// </summary>
    public BackupPlan BuildPlan(string worldPath, BackupScope scope, ChunkSpan? span = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var files = new SortedSet<string>(StringComparer.Ordinal);
        int chunkCount = 0;
        int chestCount = 0;
        long bytes = 0;

        string root = WorldPaths.NormalizeWorld(worldPath);
        if (!Directory.Exists(root))
        {
            errors.Add("Папка мира не найдена: " + root);
            return new BackupPlan(root, WorldPaths.WorldName(root), scope, Array.Empty<string>(),
                0, 0, 0, warnings, errors);
        }

        try
        {
            if (scope == BackupScope.WholeWorld)
            {
                foreach (WorldFileInfo file in WorldTransfer.ListFiles(root))
                {
                    files.Add(file.RelativePath);
                    bytes += file.Bytes;
                    if (file.RelativePath.EndsWith(".chunk", StringComparison.OrdinalIgnoreCase))
                        chunkCount++;
                    else if (file.RelativePath.EndsWith(".chest", StringComparison.OrdinalIgnoreCase))
                        chestCount++;
                }
            }
            else
            {
                if (span is null)
                {
                    errors.Add("Для бэкапа текущего диапазона нужны координаты чанков.");
                }
                else
                {
                    BsBuildPlan export = BsBuildWriter.BuildPlan(root, span.Value);
                    errors.AddRange(export.Errors);
                    warnings.AddRange(export.Warnings);
                    foreach (BsBuildEntry entry in export.Entries)
                    {
                        if (string.IsNullOrWhiteSpace(entry.SourcePath))
                            continue; // signs.json is generated, not a file in the world.
                        string? relative = WorldPaths.NormalizeRelative(
                            Path.GetRelativePath(root, Path.GetFullPath(entry.SourcePath)));
                        if (relative is null)
                        {
                            warnings.Add("Файл вне корня мира, пропущен: " + entry.SourcePath);
                            continue;
                        }
                        if (!files.Add(relative))
                            continue;
                        bytes += new FileInfo(Path.GetFullPath(entry.SourcePath)).Length;
                        if (entry.Kind == "chunk") chunkCount++;
                        else if (entry.Kind == "chest") chestCount++;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            errors.Add(ex.Message);
        }

        return new BackupPlan(root, WorldPaths.WorldName(root), scope, files.ToArray(),
            chunkCount, chestCount, bytes, warnings, errors);
    }

    /// <summary>Creates the snapshot described by a read-only plan.</summary>
    public BackupInfo CreateBackup(BackupPlan plan, string opId, string operationType = "manual",
        IDictionary<string, string>? parameters = null)
    {
        if (plan is null)
            throw new ArgumentNullException(nameof(plan));
        if (!plan.Ok)
            throw new InvalidOperationException("План бэкапа отклонён: " + string.Join("; ", plan.Errors));

        var effective = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["scope"] = plan.Scope.ToString()
        };
        if (parameters is not null)
        {
            foreach (KeyValuePair<string, string> pair in parameters)
                effective[pair.Key] = pair.Value;
        }

        return CreateBackup(plan.WorldPath, opId, operationType, Array.Empty<string>(),
            plan.Files, Array.Empty<string>(), effective);
    }

    public BackupInfo CreateBackup(
        string worldPath,
        string opId,
        string operationType,
        IEnumerable<string> create,
        IEnumerable<string> overwrite,
        IEnumerable<string> delete,
        IDictionary<string, string>? parameters = null,
        IEnumerable<string>? extraSnapshot = null)
    {
        string worldFull = WorldPaths.NormalizeWorld(worldPath);
        if (!Directory.Exists(worldFull))
            throw new DirectoryNotFoundException("Папка мира не найдена: " + worldFull);

        string worldName = WorldPaths.WorldName(worldFull);
        DateTime created = DateTime.UtcNow;
        string folderName = created.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + opId;
        string backupDir = Path.Combine(paths.BackupsDir, worldName, folderName);
        Directory.CreateDirectory(backupDir);

        var createList = NormalizeList(create);
        var overwriteList = NormalizeList(overwrite);
        var deleteList = NormalizeList(delete);
        var extraList = NormalizeList(extraSnapshot);

        // Snapshot only existing files among the affected overwrite/delete set plus explicitly
        // requested extras (files that are not modified by the operation).
        var entries = new List<(string Relative, string Full, long Length)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string relative in overwriteList.Concat(deleteList).Concat(extraList))
        {
            if (!seen.Add(relative))
                continue;
            string full = WorldPaths.ToLocal(worldFull, relative);
            if (File.Exists(full))
                entries.Add((relative, full, new FileInfo(full).Length));
        }

        entries.Sort((a, b) => string.CompareOrdinal(a.Relative, b.Relative));
        string snapshot = Path.Combine(backupDir, "snapshot.zip");
        string temp = snapshot + AtomicFile.TempSuffix;
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach ((string relative, string full, _) in entries)
                {
                    ZipArchiveEntry entry = archive.CreateEntry(relative, CompressionLevel.Optimal);
                    using Stream target = entry.Open();
                    using var source = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
                    source.CopyTo(target);
                }
            }

            File.Move(temp, snapshot, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }

        var metadata = new OperationMetadata
        {
            OpId = opId,
            CreatedAtUtc = created.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            Type = operationType,
            WorldName = worldName,
            WorldPath = worldFull,
            Parameters = parameters == null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string>(parameters),
            Create = createList,
            Overwrite = overwriteList,
            Delete = deleteList,
            Files = entries.Select(e => e.Relative).ToList(),
            Result = new BackupResultInfo { Status = "inProgress" }
        };
        WriteMetadata(backupDir, metadata);

        return new BackupInfo(opId, created, worldName, backupDir, operationType, metadata.Result.Status, metadata.Files.Count);
    }

    public void UpdateResult(string backupPath, OperationResult result)
    {
        string dir = ResolveBackupDir(backupPath);
        string jsonPath = Path.Combine(dir, "operation.json");
        if (!File.Exists(jsonPath))
            return;

        OperationMetadata? metadata = ReadMetadata(jsonPath);
        if (metadata == null)
            return;

        metadata.Result = new BackupResultInfo
        {
            Status = result.Status,
            Written = result.Written,
            Failed = result.Failed,
            Cancelled = result.Cancelled,
            Errors = new List<string>(result.Errors),
            Warnings = new List<string>(result.Warnings)
        };
        WriteMetadata(dir, metadata);
    }

    public void UpdateResult(string backupPath, string status, int written, int failed, int cancelled,
        IEnumerable<string>? errors = null, IEnumerable<string>? warnings = null)
    {
        string dir = ResolveBackupDir(backupPath);
        string jsonPath = Path.Combine(dir, "operation.json");
        OperationMetadata? metadata = ReadMetadata(jsonPath);
        if (metadata == null)
            return;
        metadata.Result = new BackupResultInfo
        {
            Status = status,
            Written = written,
            Failed = failed,
            Cancelled = cancelled,
            Errors = errors?.ToList() ?? new List<string>(),
            Warnings = warnings?.ToList() ?? new List<string>()
        };
        WriteMetadata(dir, metadata);
    }

    public List<BackupInfo> ListBackups(string worldName)
    {
        var result = new List<BackupInfo>();
        if (string.IsNullOrWhiteSpace(worldName))
            return result;

        string worldDir = Path.Combine(paths.BackupsDir, worldName);
        if (!Directory.Exists(worldDir))
            return result;

        foreach (string dir in Directory.EnumerateDirectories(worldDir))
        {
            BackupInfo? info = ReadBackupInfo(dir);
            if (info != null)
                result.Add(info);
        }

        result.Sort((a, b) => b.CreatedUtc.CompareTo(a.CreatedUtc));
        return result;
    }

    public List<BackupInfo> ListBackupsForWorld(string worldPath)
        => ListBackups(WorldPaths.WorldName(worldPath));

    public List<BackupInfo> ListAllBackups()
    {
        var result = new List<BackupInfo>();
        if (!Directory.Exists(paths.BackupsDir))
            return result;

        foreach (string dir in Directory.EnumerateDirectories(paths.BackupsDir))
        {
            foreach (string backupDir in Directory.EnumerateDirectories(dir))
            {
                BackupInfo? info = ReadBackupInfo(backupDir);
                if (info != null)
                    result.Add(info);
            }
        }

        result.Sort((a, b) => b.CreatedUtc.CompareTo(a.CreatedUtc));
        return result;
    }

    public BackupInfo? GetBackup(string opId)
    {
        if (string.IsNullOrWhiteSpace(opId) || !Directory.Exists(paths.BackupsDir))
            return null;

        foreach (string file in Directory.EnumerateFiles(paths.BackupsDir, "operation.json", SearchOption.AllDirectories))
        {
            OperationMetadata? metadata = ReadMetadata(file);
            if (metadata == null || !string.Equals(metadata.OpId, opId, StringComparison.Ordinal))
                continue;

            return ToInfo(metadata, Path.GetDirectoryName(file)!, metadata.Files.Count);
        }

        return null;
    }

    public string ReadOperationJson(string backupPath)
    {
        string dir = ResolveBackupDir(backupPath);
        string jsonPath = Path.Combine(dir, "operation.json");
        return File.Exists(jsonPath) ? File.ReadAllText(jsonPath) : "";
    }

    public OperationMetadata? ReadOperationMetadata(string backupPath)
    {
        string dir = ResolveBackupDir(backupPath);
        string jsonPath = Path.Combine(dir, "operation.json");
        return File.Exists(jsonPath) ? ReadMetadata(jsonPath) : null;
    }

    public static string ResolveBackupDir(string backupPath)
    {
        if (Directory.Exists(backupPath))
            return Path.GetFullPath(backupPath);
        return Path.GetDirectoryName(Path.GetFullPath(backupPath)) ?? Path.GetFullPath(backupPath);
    }

    BackupInfo? ReadBackupInfo(string dir)
    {
        string jsonPath = Path.Combine(dir, "operation.json");
        if (!File.Exists(jsonPath))
            return null;
        OperationMetadata? metadata = ReadMetadata(jsonPath);
        if (metadata == null)
            return null;
        return ToInfo(metadata, dir, metadata.Files.Count);
    }

    static BackupInfo ToInfo(OperationMetadata metadata, string dir, int fileCount)
    {
        DateTime created = DateTime.TryParse(metadata.CreatedAtUtc,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out DateTime parsed)
            ? parsed.ToUniversalTime()
            : DateTime.MinValue;
        return new BackupInfo(metadata.OpId, created, metadata.WorldName, dir, metadata.Type,
            metadata.Result.Status, fileCount);
    }

    static List<string> NormalizeList(IEnumerable<string>? source)
    {
        var list = new List<string>();
        if (source == null)
            return list;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string relative in source)
        {
            string? safe = WorldPaths.NormalizeRelative(relative);
            if (safe != null && seen.Add(safe))
                list.Add(safe);
        }

        return list;
    }

    void WriteMetadata(string backupDir, OperationMetadata metadata)
    {
        string json = JsonSerializer.Serialize(metadata, JsonWriteOptions);
        AtomicFile.WriteAllBytes(Path.Combine(backupDir, "operation.json"), Encoding.UTF8.GetBytes(json));
    }

    static OperationMetadata? ReadMetadata(string jsonPath)
    {
        try
        {
            if (!File.Exists(jsonPath))
                return null;
            string json = File.ReadAllText(jsonPath);
            return JsonSerializer.Deserialize<OperationMetadata>(json, JsonReadOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
