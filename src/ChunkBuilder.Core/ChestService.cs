using System.Globalization;

namespace ChunkBuilder;

/// <summary>UI contract: one .chest file. FilePath is relative to the world root ('/').</summary>
public sealed record ChestInfo(string FilePath, int GlobalX, int GlobalY, int GlobalZ, int ItemCount, bool Valid);

public sealed record ChestDetail(string FilePath, int GlobalX, int GlobalY, int GlobalZ,
    bool Valid, IReadOnlyList<ChestItem> Items, IReadOnlyList<string> Warnings, string? Error);

public sealed record ChestVerifyFailure(string File, string Reason, int Offset, string WindowHex);

public sealed record ChestVerifyResult(bool Ok, int Files,
    IReadOnlyList<ChestVerifyFailure> Failed, IReadOnlyList<string> Warnings);

public enum ChestEditKind
{
    Create,
    Set,
    Add,
    Remove
}

/// <summary>Read-only preview of a chest edit; building it never writes.</summary>
public sealed class ChestEditPlan
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public ChestEditKind Kind { get; init; }
    public HudPoint Point { get; init; }
    public int GlobalX { get; init; }
    public int GlobalY { get; init; }
    public int GlobalZ { get; init; }
    public string FilePath { get; init; } = "";
    public string FullPath { get; init; } = "";
    public bool RawCopy { get; init; }
    public OperationPlan? Operation { get; init; }
    public List<string> Warnings { get; } = new();
}

public sealed record ChestEditResult(bool Ok, string? Error, ChestEditKind Kind, string FilePath,
    bool RawCopy, IReadOnlyList<string> Warnings, OperationResult? Operation)
{
    public string Status => Operation?.Status ?? (Ok ? "ok" : "error");
    public string BackupPath => Operation?.BackupPath ?? "";
    public string OperationId => Operation?.OpId ?? "";
}

/// <summary>
/// Chest list/show/edit/verify. Coordinates accepted here are HUD (screen) coordinates;
/// file names and regions always use global block coordinates (X, Z, Y -> X, Y, Z).
/// The "chest without chunk" check is a plain File.Exists on the chunk file, nothing more.
/// </summary>
public static class ChestService
{
    public static List<ChestInfo> ListChests(string worldRoot, ChunkSpan? filter = null)
    {
        var result = new List<ChestInfo>();
        if (!Directory.Exists(worldRoot))
            return result;

        foreach ((string relative, string full, int gx, int gy, int gz) in Enumerate(worldRoot))
        {
            if (filter.HasValue && !ChestFile.IsInsideSpan(gx, gy, gz, filter.Value))
                continue;
            ChestReadResult read = ChestFile.ReadFile(full);
            result.Add(new ChestInfo(relative, gx, gy, gz, read.Items.Count, read.CanRewrite));
        }

        return result
            .OrderBy(c => c.GlobalX).ThenBy(c => c.GlobalY).ThenBy(c => c.GlobalZ)
            .ThenBy(c => c.FilePath, StringComparer.Ordinal)
            .ToList();
    }

    public static ChestDetail ShowChest(string worldRoot, HudPoint point)
    {
        (int gx, int gy, int gz) = ToGlobal(point);
        string full = ChestFile.ChestPath(worldRoot, gx, gy, gz);
        string relative = ChestFile.ChestRelativePath(gx, gy, gz);
        if (!File.Exists(full))
            return new ChestDetail(relative, gx, gy, gz, false, Array.Empty<ChestItem>(),
                WarningsForNoChunk(worldRoot, gx, gy, gz), "Файл сундука не найден: " + relative);

        ChestReadResult read = ChestFile.ReadFile(full);
        var warnings = WarningsForNoChunk(worldRoot, gx, gy, gz);
        if (!read.CanRewrite)
            warnings.Add("round-trip gate не пройден: файл оставлен как есть (raw-copy). "
                         + (read.Error ?? "несовпадение при пересборке."));
        return new ChestDetail(relative, gx, gy, gz, read.CanRewrite, read.Items, warnings, read.Error);
    }

    public static ChestEditPlan BuildEdit(string worldRoot, HudPoint point, ChestEditKind kind,
        int slot = 0, ChestItem? item = null)
    {
        (int gx, int gy, int gz) = ToGlobal(point);
        string full = ChestFile.ChestPath(worldRoot, gx, gy, gz);
        string relative = ChestFile.ChestRelativePath(gx, gy, gz);
        var warnings = WarningsForNoChunk(worldRoot, gx, gy, gz);

        static ChestEditPlan Fail(string error, ChestEditKind kind, HudPoint point, int gx, int gy, int gz,
            string relative, string full, List<string> warnings)
        {
            return new ChestEditPlan
            {
                Ok = false, Error = error, Kind = kind, Point = point,
                GlobalX = gx, GlobalY = gy, GlobalZ = gz, FilePath = relative, FullPath = full
            }.WithWarnings(warnings);
        }

        if (kind is ChestEditKind.Set or ChestEditKind.Add && item == null)
            return Fail("Нужен предмет: --name, --data, --count.", kind, point, gx, gy, gz, relative, full, warnings);
        if (kind is ChestEditKind.Set or ChestEditKind.Remove && slot < 0)
            return Fail("Нужен неотрицательный --slot (индекс с нуля).", kind, point, gx, gy, gz, relative, full, warnings);

        bool exists = File.Exists(full);
        if (kind == ChestEditKind.Create && exists)
        {
            warnings.Add("Сундук уже существует: raw-copy без изменений (chest-conflict=skip).");
            return RawCopyPlan(worldRoot, kind, point, gx, gy, gz, relative, full, warnings);
        }

        if (kind != ChestEditKind.Create && !exists)
            return Fail("Сундук не найден: " + relative, kind, point, gx, gy, gz, relative, full, warnings);

        List<ChestItem> items;
        if (kind == ChestEditKind.Create)
        {
            items = item == null ? new List<ChestItem>() : new List<ChestItem> { item };
        }
        else
        {
            ChestReadResult read = ChestFile.ReadFile(full);
            if (!read.CanRewrite)
            {
                warnings.Add("round-trip gate не пройден, сундук не изменён: raw-copy. "
                             + (read.Error ?? "несовпадение при пересборке."));
                return RawCopyPlan(worldRoot, kind, point, gx, gy, gz, relative, full, warnings);
            }

            items = read.Items.ToList();
            if (kind == ChestEditKind.Add)
                items.Add(item!);
            else if (kind == ChestEditKind.Set)
            {
                if (slot >= items.Count)
                    return Fail("Слот " + slot.ToString(CultureInfo.InvariantCulture) + " вне диапазона: предметов "
                                + items.Count.ToString(CultureInfo.InvariantCulture) + ".", kind, point, gx, gy, gz, relative, full, warnings);
                items[slot] = item!;
            }
            else
            {
                if (slot >= items.Count)
                    return Fail("Слот " + slot.ToString(CultureInfo.InvariantCulture) + " вне диапазона: предметов "
                                + items.Count.ToString(CultureInfo.InvariantCulture) + ".", kind, point, gx, gy, gz, relative, full, warnings);
                items.RemoveAt(slot);
            }
        }

        byte[] bytes;
        try
        {
            bytes = ChestFile.Build(items);
        }
        catch (ChestFormatException ex)
        {
            return Fail(ex.Message, kind, point, gx, gy, gz, relative, full, warnings);
        }

        var operation = new OperationPlan
        {
            Type = OperationType.Chest,
            WorldPath = worldRoot,
            Description = kind + " " + relative,
            NeedsBackup = true
        };
        operation.Files.Add(new OperationFile(relative, kind == ChestEditKind.Create ? PlanAction.Create : PlanAction.Overwrite, () => bytes));
        return new ChestEditPlan
        {
            Ok = true, Kind = kind, Point = point, GlobalX = gx, GlobalY = gy, GlobalZ = gz,
            FilePath = relative, FullPath = full, Operation = operation
        }.WithWarnings(warnings);
    }

    public static ChestEditResult RunEdit(ChestEditPlan plan, DataPaths? paths = null, OperationOptions? options = null)
    {
        if (!plan.Ok || plan.Operation == null)
            return new ChestEditResult(false, plan.Error ?? "План правки сундука не построен.", plan.Kind,
                plan.FilePath, plan.RawCopy, plan.Warnings, null);

        OperationResult operation = new OperationRunner(paths).Run(plan.Operation, options);
        var warnings = new List<string>(plan.Warnings);
        warnings.AddRange(operation.Warnings);
        return new ChestEditResult(operation.Ok, operation.Errors.Count > 0 ? string.Join("; ", operation.Errors) : null,
            plan.Kind, plan.FilePath, plan.RawCopy, warnings, operation);
    }

    /// <summary>Read-only verification for a real world. Gate failures are reported, files are untouched.</summary>
    public static ChestVerifyResult Verify(string worldRoot)
    {
        var failures = new List<ChestVerifyFailure>();
        var warnings = new List<string>();
        int files = 0;
        if (!Directory.Exists(worldRoot))
            return new ChestVerifyResult(false, 0, failures, new[] { "Папка мира не найдена: " + worldRoot });

        foreach ((string relative, string full, int gx, int gy, int gz) in Enumerate(worldRoot))
        {
            files++;
            ChestReadResult read = ChestFile.ReadFile(full);
            if (!read.CanRewrite)
                failures.Add(new ChestVerifyFailure(relative, read.Error ?? "round-trip gate не пройден.",
                    read.FirstDiff?.Offset ?? -1, read.FirstDiff?.WindowHex ?? ""));
            warnings.AddRange(WarningsForNoChunk(worldRoot, gx, gy, gz));
        }

        return new ChestVerifyResult(failures.Count == 0, files, failures, warnings);
    }

    /// <summary>Only the presence of the chunk file is checked; chunk contents are never parsed.</summary>
    public static List<ChestInfo> WithoutChunk(string worldRoot, ChunkSpan? filter = null)
        => ListChests(worldRoot, filter)
            .Where(c => !File.Exists(ChunkFiles.ChunkPath(worldRoot,
                ChunkFiles.ChunkIndex(c.GlobalX), ChunkFiles.ChunkIndex(c.GlobalY), ChunkFiles.ChunkIndex(c.GlobalZ))))
            .ToList();

    public static (int gx, int gy, int gz) ToGlobal(HudPoint point)
        => (point.WorldX, point.WorldY, point.WorldZ);

    static List<string> WarningsForNoChunk(string worldRoot, int gx, int gy, int gz)
    {
        string chunk = ChunkFiles.ChunkPath(worldRoot, ChunkFiles.ChunkIndex(gx), ChunkFiles.ChunkIndex(gy), ChunkFiles.ChunkIndex(gz));
        if (File.Exists(chunk))
            return new List<string>();
        return new List<string> { "Сундук без чанка: файл чанка отсутствует (" + ChestFile.ChestName(gx, gy, gz) + " -> " + Path.GetFileName(chunk) + ")." };
    }

    static ChestEditPlan RawCopyPlan(string worldRoot, ChestEditKind kind, HudPoint point, int gx, int gy, int gz,
        string relative, string full, List<string> warnings)
    {
        var operation = new OperationPlan
        {
            Type = OperationType.Chest,
            WorldPath = worldRoot,
            Description = "raw-copy " + relative,
            NeedsBackup = false
        };
        operation.Files.Add(new OperationFile(relative, PlanAction.Skip));
        return new ChestEditPlan
        {
            Ok = true, Kind = kind, Point = point, GlobalX = gx, GlobalY = gy, GlobalZ = gz,
            FilePath = relative, FullPath = full, RawCopy = true, Operation = operation
        }.WithWarnings(warnings);
    }

    static ChestEditPlan WithWarnings(this ChestEditPlan plan, List<string> warnings)
    {
        plan.Warnings.AddRange(warnings);
        return plan;
    }

    static IEnumerable<(string relative, string full, int gx, int gy, int gz)> Enumerate(string worldRoot)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string directory in Directory.EnumerateDirectories(worldRoot))
        {
            string region = Path.GetFileName(directory);
            foreach (string full in Directory.EnumerateFiles(directory, "*.chest", SearchOption.TopDirectoryOnly))
            {
                if (!ChestFile.TryParseChestName(full, out int gx, out int gy, out int gz))
                    continue;
                if (!string.Equals(region, ChunkFiles.RegionName(ChunkFiles.ChunkIndex(gx), ChunkFiles.ChunkIndex(gy), ChunkFiles.ChunkIndex(gz)), StringComparison.Ordinal))
                    continue;
                string relative = region + "/" + Path.GetFileName(full);
                if (seen.Add(relative))
                    yield return (relative, full, gx, gy, gz);
            }
        }
    }
}
