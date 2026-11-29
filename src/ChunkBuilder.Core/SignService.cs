using System.Globalization;

namespace ChunkBuilder;

public sealed record SignInfo(int WorldX, int WorldY, int WorldZ, string Text);

public enum SignEditKind
{
    SetText,
    Add,
    Remove,
    Move
}

public sealed class SignEditPlan
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public SignEditKind Kind { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int Z { get; init; }
    public int? NewX { get; init; }
    public int? NewY { get; init; }
    public int? NewZ { get; init; }
    public string FilePath { get; init; } = "Sign";
    public string FullPath { get; init; } = "";
    public bool RawCopy { get; init; }
    public OperationPlan? Operation { get; init; }
    public SignDiff? FirstDiff { get; init; }
    public List<string> Warnings { get; } = new();
}

public sealed record SignEditResult(bool Ok, string? Error, SignEditKind Kind, string FilePath,
    bool RawCopy, IReadOnlyList<string> Warnings, SignDiff? FirstDiff, OperationResult? Operation)
{
    public string Status => Operation?.Status ?? (Ok ? "ok" : "error");
    public string BackupPath => Operation?.BackupPath ?? "";
    public string OperationId => Operation?.OpId ?? "";
}

/// <summary>
/// UI/Core contract: list signs in world coordinates. Optional span filter is by chunk (>>5).
/// Edit operations only touch the Sign file (no chunk/block writes).
/// </summary>
public static class SignService
{
    public static List<SignInfo> ListSigns(string worldRoot, ChunkSpan? filter = null)
    {
        string path = SignFile.SignPath(worldRoot);
        if (!File.Exists(path))
            return new List<SignInfo>();

        SignReadResult read = SignFile.ReadFile(path);
        IEnumerable<SignEntry> entries = read.Signs;
        if (filter.HasValue)
        {
            ChunkSpan span = filter.Value;
            entries = entries.Where(e => SignFile.IsInsideSpan(e, span));
        }

        return entries
            .OrderBy(e => e.X).ThenBy(e => e.Y).ThenBy(e => e.Z).ThenBy(e => e.Text, StringComparer.Ordinal)
            .Select(e => new SignInfo(e.X, e.Y, e.Z, e.Text))
            .ToList();
    }

    public static SignReadResult Verify(string worldRoot)
    {
        string path = SignFile.SignPath(worldRoot);
        if (!File.Exists(path))
            return new SignReadResult(new List<SignEntry>(), false, null, "Файл не найден: " + path);
        return SignFile.ReadFile(path);
    }

    public static SignEditPlan BuildSetText(string worldRoot, int x, int y, int z, string text)
        => BuildEdit(worldRoot, SignEditKind.SetText, x, y, z, text, null, null, null);

    public static SignEditPlan BuildAdd(string worldRoot, int x, int y, int z, string text)
        => BuildEdit(worldRoot, SignEditKind.Add, x, y, z, text, null, null, null);

    public static SignEditPlan BuildRemove(string worldRoot, int x, int y, int z)
        => BuildEdit(worldRoot, SignEditKind.Remove, x, y, z, null, null, null, null);

    public static SignEditPlan BuildMove(string worldRoot, int x, int y, int z, int newX, int newY, int newZ)
        => BuildEdit(worldRoot, SignEditKind.Move, x, y, z, null, newX, newY, newZ);

    static SignEditPlan BuildEdit(string worldRoot, SignEditKind kind, int x, int y, int z, string? text,
        int? newX, int? newY, int? newZ)
    {
        string full = SignFile.SignPath(worldRoot);
        var warnings = new List<string>();

        SignEditPlan Fail(string error, SignDiff? diff = null)
        {
            var p = new SignEditPlan
            {
                Ok = false, Error = error, Kind = kind, X = x, Y = y, Z = z,
                NewX = newX, NewY = newY, NewZ = newZ, FilePath = "Sign", FullPath = full, FirstDiff = diff
            };
            p.Warnings.AddRange(warnings);
            return p;
        }

        bool exists = File.Exists(full);
        if (!exists)
        {
            if (kind == SignEditKind.Add)
            {
                // Creating first Sign file is allowed (empty world = valid Sign with n=0 in spec; but file may be absent).
                var signs = new List<SignEntry> { new SignEntry(x, y, z, text ?? "") };
                return BuildWritePlan(worldRoot, kind, x, y, z, newX, newY, newZ, signs, exists: false, warnings);
            }
            return Fail("Файл Sign не найден: " + full);
        }

        byte[] data;
        try
        {
            data = File.ReadAllBytes(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(ex.Message);
        }

        SignReadResult read = SignFile.Verify(data);
        if (!read.CanRewrite)
        {
            warnings.Add("Sign round-trip gate не пройден, файл не изменён: "
                         + (read.FirstDiff == null
                             ? (read.Error ?? "ошибка")
                             : "offset=" + read.FirstDiff.Offset.ToString(CultureInfo.InvariantCulture)
                               + " expected=" + read.FirstDiff.Expected.ToString(CultureInfo.InvariantCulture)
                               + " actual=" + read.FirstDiff.Actual.ToString(CultureInfo.InvariantCulture)
                               + " windowHex=" + read.FirstDiff.WindowHex));
            return RawCopyPlan(worldRoot, kind, x, y, z, newX, newY, newZ, full, warnings, read.FirstDiff);
        }

        List<SignEntry> signsList = read.Signs.ToList();
        if (kind == SignEditKind.SetText)
        {
            int idx = signsList.FindIndex(s => s.X == x && s.Y == y && s.Z == z);
            if (idx < 0)
                return Fail("Табличка не найдена: " + Coord(x, y, z) + ".");
            string newText = text ?? "";
            if (string.Equals(signsList[idx].Text, newText, StringComparison.Ordinal))
            {
                var noOp = new OperationPlan
                {
                    Type = OperationType.Meta, WorldPath = worldRoot,
                    Description = "sign/set no-op " + Coord(x, y, z), NeedsBackup = false
                };
                noOp.Files.Add(new OperationFile("Sign", PlanAction.Skip));
                var p = new SignEditPlan
                {
                    Ok = true, Kind = kind, X = x, Y = y, Z = z, FilePath = "Sign", FullPath = full, Operation = noOp
                };
                p.Warnings.AddRange(warnings);
                return p;
            }

            // Strategy A preferred for point text change on gate-pass file.
            if (SignFile.TryReplaceText(data, x, y, z, newText, out byte[]? spliced, out string? spliceError) && spliced != null)
            {
                SignReadResult spliceVerify = SignFile.Verify(spliced);
                if (spliceVerify.CanRewrite)
                    return BuildWritePlan(worldRoot, kind, x, y, z, newX, newY, newZ, null, exists: true, warnings, splicedBytes: spliced);
                warnings.Add("Strategy A splice не прошёл gate, используется полная пересборка: " + (spliceVerify.Error ?? "diff"));
            }
            else if (!string.IsNullOrEmpty(spliceError))
            {
                warnings.Add("Strategy A недоступна, используется полная пересборка: " + spliceError);
            }

            signsList[idx] = new SignEntry(x, y, z, newText);
            return BuildWritePlan(worldRoot, kind, x, y, z, newX, newY, newZ, signsList, exists: true, warnings);
        }

        if (kind == SignEditKind.Add)
        {
            if (signsList.Any(s => s.X == x && s.Y == y && s.Z == z))
                return Fail("Табличка уже существует: " + Coord(x, y, z) + ".");
            signsList.Add(new SignEntry(x, y, z, text ?? ""));
            return BuildWritePlan(worldRoot, kind, x, y, z, newX, newY, newZ, signsList, exists: true, warnings);
        }

        if (kind == SignEditKind.Remove)
        {
            int removed = signsList.RemoveAll(s => s.X == x && s.Y == y && s.Z == z);
            if (removed == 0)
                return Fail("Табличка не найдена: " + Coord(x, y, z) + ".");
            return BuildWritePlan(worldRoot, kind, x, y, z, newX, newY, newZ, signsList, exists: true, warnings);
        }

        // Move
        int srcIdx = signsList.FindIndex(s => s.X == x && s.Y == y && s.Z == z);
        if (srcIdx < 0)
            return Fail("Табличка не найдена: " + Coord(x, y, z) + ".");
        int nx = newX ?? x;
        int ny = newY ?? y;
        int nz = newZ ?? z;
        for (int i = 0; i < signsList.Count; i++)
        {
            if (i == srcIdx) continue;
            SignEntry s = signsList[i];
            if (s.X == nx && s.Y == ny && s.Z == nz)
                return Fail("В точке назначения уже есть табличка: " + Coord(nx, ny, nz) + ".");
        }
        SignEntry src = signsList[srcIdx];
        signsList[srcIdx] = new SignEntry(nx, ny, nz, src.Text);
        return BuildWritePlan(worldRoot, kind, x, y, z, nx, ny, nz, signsList, exists: true, warnings);
    }

    static SignEditPlan BuildWritePlan(string worldRoot, SignEditKind kind, int x, int y, int z,
        int? newX, int? newY, int? newZ, List<SignEntry>? signs, bool exists, List<string> warnings, byte[]? splicedBytes = null)
    {
        byte[] bytes;
        if (splicedBytes != null)
        {
            bytes = splicedBytes;
        }
        else
        {
            var ordered = (signs ?? new List<SignEntry>())
                .OrderBy(e => e.X).ThenBy(e => e.Y).ThenBy(e => e.Z).ThenBy(e => e.Text, StringComparer.Ordinal)
                .ToList();
            if (HasDuplicateCoords(ordered))
            {
                var p = new SignEditPlan
                {
                    Ok = false, Error = "Дублирующиеся координаты табличек недопустимы.", Kind = kind,
                    X = x, Y = y, Z = z, NewX = newX, NewY = newY, NewZ = newZ, FilePath = "Sign",
                    FullPath = SignFile.SignPath(worldRoot)
                };
                p.Warnings.AddRange(warnings);
                return p;
            }
            bytes = SignFile.Build(ordered);
        }

        var operation = new OperationPlan
        {
            Type = OperationType.Meta,
            WorldPath = worldRoot,
            Description = "sign/" + kind.ToString().ToLowerInvariant() + " " + Coord(x, y, z),
            NeedsBackup = exists
        };
        operation.Files.Add(new OperationFile("Sign", exists ? PlanAction.Overwrite : PlanAction.Create, () => bytes));
        var plan = new SignEditPlan
        {
            Ok = true, Kind = kind, X = x, Y = y, Z = z, NewX = newX, NewY = newY, NewZ = newZ,
            FilePath = "Sign", FullPath = SignFile.SignPath(worldRoot), Operation = operation
        };
        plan.Warnings.AddRange(warnings);
        return plan;
    }

    public static SignEditResult RunEdit(SignEditPlan plan, DataPaths? paths = null, OperationOptions? options = null)
    {
        if (!plan.Ok || plan.Operation == null)
        {
            return new SignEditResult(false, plan.Error ?? "План правки Sign не построен.", plan.Kind,
                plan.FilePath, plan.RawCopy, plan.Warnings, plan.FirstDiff, null);
        }

        OperationResult operation = new OperationRunner(paths).Run(plan.Operation, options);
        var warnings = new List<string>(plan.Warnings);
        warnings.AddRange(operation.Warnings);
        return new SignEditResult(operation.Ok, operation.Errors.Count > 0 ? string.Join("; ", operation.Errors) : null,
            plan.Kind, plan.FilePath, plan.RawCopy, warnings, plan.FirstDiff, operation);
    }

    static SignEditPlan RawCopyPlan(string worldRoot, SignEditKind kind, int x, int y, int z,
        int? newX, int? newY, int? newZ, string full, List<string> warnings, SignDiff? diff)
    {
        var operation = new OperationPlan
        {
            Type = OperationType.Meta, WorldPath = worldRoot,
            Description = "raw-copy Sign", NeedsBackup = false
        };
        operation.Files.Add(new OperationFile("Sign", PlanAction.Skip));
        var plan = new SignEditPlan
        {
            Ok = true, Kind = kind, X = x, Y = y, Z = z, NewX = newX, NewY = newY, NewZ = newZ,
            FilePath = "Sign", FullPath = full, RawCopy = true, Operation = operation, FirstDiff = diff
        };
        plan.Warnings.AddRange(warnings);
        return plan;
    }

    static bool HasDuplicateCoords(List<SignEntry> signs)
    {
        var seen = new HashSet<(int, int, int)>();
        foreach (SignEntry s in signs)
            if (!seen.Add((s.X, s.Y, s.Z)))
                return true;
        return false;
    }

    static string Coord(int x, int y, int z)
        => x.ToString(CultureInfo.InvariantCulture) + "," + y.ToString(CultureInfo.InvariantCulture) + "," + z.ToString(CultureInfo.InvariantCulture);
}
