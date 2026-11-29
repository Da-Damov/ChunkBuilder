using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ChunkBuilder;

/// <summary>
/// Explicit meta edit: every nullable member is "not requested". last.pos is always HUD input
/// and is converted to world XYZ on write. Unknown-size files block the edit unless forced.
/// </summary>
public sealed record WorldMetaEdit
{
    public string? Mode { get; init; }
    public string? Seed { get; init; }
    public float? Time { get; init; }
    public HudPoint? SpawnHud { get; init; }
    public bool SetVersion { get; init; }
    public int? Beds { get; init; }
    public int? Plants { get; init; }
    public bool ForceUnknownMeta { get; init; }

    public bool IsEmpty => Mode == null && Seed == null && Time == null && SpawnHud == null
                           && !SetVersion && Beds == null && Plants == null;
}

/// <summary>
/// Writes only the requested meta files through plan → BackupService/OperationRunner →
/// post-write read-back. Chunks, chests, Sign and region folders are never in the plan.
/// </summary>
public sealed class WorldMetaEditor
{
    static readonly UTF8Encoding Utf8NoBom = new(false);

    readonly DataPaths paths;

    public WorldMetaEditor(DataPaths? paths = null)
    {
        this.paths = paths ?? DataPaths.FromEnvironment();
    }

    public OperationPlan PlanMetaEdit(string worldRoot, WorldMetaEdit edit)
    {
        if (edit is null)
            throw new ArgumentNullException(nameof(edit));

        string root = WorldPaths.NormalizeWorld(worldRoot);
        var plan = new OperationPlan
        {
            Type = OperationType.Meta,
            WorldPath = root,
            NeedsBackup = true,
            Description = Describe(edit)
        };

        if (!Directory.Exists(root))
        {
            plan.Errors.Add("Папка мира не найдена: " + root);
            return plan;
        }

        WorldMetaReadResult read = WorldMetaReader.Read(root);
        plan.Warnings.AddRange(read.Info.Warnings);

        if (read.Info.InvalidFields.Count > 0 && !edit.ForceUnknownMeta)
        {
            plan.Errors.Add("Неизвестный размер мета-файлов, запись отклонена без --force-unknown-meta: "
                            + string.Join(", ", read.Info.InvalidFields));
            return plan;
        }

        if (edit.Mode != null && !WorldMetaReader.IsValidMode(edit.Mode))
            plan.Errors.Add("mode: только Story | Survival | Hardcore | Exploring.");
        if (edit.Time.HasValue && !float.IsFinite(edit.Time.Value))
            plan.Errors.Add("time: нужно конечное число.");
        if (edit.SetVersion && WorldMetaReader.DefaultVersion != "2")
            plan.Errors.Add("version: поддерживается только \"2\".");

        if (plan.Errors.Count > 0)
            return plan;

        var requested = new List<string>();
        if (edit.SetVersion)
        {
            Add(WorldMetaNames.Version, Utf8NoBom.GetBytes("2"), read);
            requested.Add(WorldMetaNames.Version);
        }

        if (edit.Mode != null)
        {
            Add(WorldMetaNames.Mode, Utf8NoBom.GetBytes(edit.Mode), read);
            requested.Add(WorldMetaNames.Mode);
        }

        if (edit.Seed != null)
        {
            Add(WorldMetaNames.Seed, Utf8NoBom.GetBytes(edit.Seed), read);
            requested.Add(WorldMetaNames.Seed);
        }

        if (edit.Time.HasValue)
        {
            Add(WorldMetaNames.Time, SingleBytes(edit.Time.Value), read);
            requested.Add(WorldMetaNames.Time);
        }

        if (edit.SpawnHud is { } hud)
        {
            // HUD (screen X, Y, Z) = world (X, Z, Y).
            Add(WorldMetaNames.Spawn, SpawnBytes(hud.WorldX, hud.WorldY, hud.WorldZ), read);
            requested.Add(WorldMetaNames.Spawn);
        }

        if (edit.Beds.HasValue)
        {
            Add(WorldMetaNames.Beds, Int32Bytes(edit.Beds.Value), read);
            requested.Add(WorldMetaNames.Beds);
        }

        if (edit.Plants.HasValue)
        {
            Add(WorldMetaNames.Plants, Int32Bytes(edit.Plants.Value), read);
            requested.Add(WorldMetaNames.Plants);
        }

        return plan;

        void Add(string name, byte[] bytes, WorldMetaReadResult current)
        {
            bool exists = current.File(name)?.Exists == true;
            plan.Files.Add(new OperationFile(name, exists ? PlanAction.Overwrite : PlanAction.Create, () => bytes));
        }
    }

    public OperationResult ApplyMetaEdit(string worldRoot, WorldMetaEdit edit,
        CancellationToken ct, IProgress<OperationProgress>? progress = null, bool dryRun = false)
    {
        OperationPlan plan = PlanMetaEdit(worldRoot, edit);
        return ApplyMetaEdit(plan, edit, ct, progress, dryRun);
    }

    public OperationResult ApplyMetaEdit(OperationPlan plan, WorldMetaEdit edit,
        CancellationToken ct, IProgress<OperationProgress>? progress = null, bool dryRun = false)
    {
        if (plan is null)
            throw new ArgumentNullException(nameof(plan));
        if (edit is null)
            throw new ArgumentNullException(nameof(edit));

        if (plan.Errors.Count > 0)
            return Rejected(plan);

        if (plan.ActionableCount == 0)
        {
            return new OperationResult(NewOpId(), dryRun ? "dry-run" : "ok", "",
                new List<string>(), new List<string>(plan.Warnings))
            {
                WorldPath = plan.WorldPath,
                OperationType = "meta"
            };
        }

        var result = new OperationRunner(paths).Run(plan, new OperationOptions
        {
            DryRun = dryRun,
            CancellationToken = ct,
            Progress = progress
        });

        if (result.Status != "ok" || dryRun)
            return result;

        // Repeat-read validation: the bytes on disk and the parsed DTO must match the request.
        var mismatches = new List<string>();
        foreach (OperationFile file in plan.Files)
        {
            if (file.Action == PlanAction.Skip || file.Content == null)
                continue;
            byte[] expected = file.Content();
            string path = WorldPaths.ToLocal(plan.WorldPath, file.RelativePath);
            if (!File.Exists(path))
            {
                mismatches.Add(file.RelativePath + ": файл не найден после записи.");
                continue;
            }

            byte[] actual = File.ReadAllBytes(path);
            if (!actual.AsSpan().SequenceEqual(expected))
                mismatches.Add(file.RelativePath + ": байты после записи не совпадают.");
        }

        WorldMetaInfo after = WorldMetaReader.ReadInfo(plan.WorldPath);
        CheckValue(edit.SetVersion, after.Version == WorldMetaReader.DefaultVersion, WorldMetaNames.Version, mismatches);
        CheckValue(edit.Mode != null, after.Mode == edit.Mode, WorldMetaNames.Mode, mismatches);
        CheckValue(edit.Seed != null, after.Seed == edit.Seed, WorldMetaNames.Seed, mismatches);
        CheckValue(edit.Time.HasValue, after.Time == edit.Time, WorldMetaNames.Time, mismatches);
        if (edit.SpawnHud is { } hud)
        {
            bool same = after.SpawnWorldX == hud.WorldX && after.SpawnWorldY == hud.WorldY
                        && after.SpawnWorldZ == hud.WorldZ;
            CheckValue(true, same, WorldMetaNames.Spawn, mismatches);
        }

        CheckValue(edit.Beds.HasValue, after.Beds == edit.Beds, WorldMetaNames.Beds, mismatches);
        CheckValue(edit.Plants.HasValue, after.Plants == edit.Plants, WorldMetaNames.Plants, mismatches);

        if (mismatches.Count == 0)
            return result with { Warnings = result.Warnings.Concat(after.Warnings).Distinct(StringComparer.Ordinal).ToList() };

        var failed = result with
        {
            Status = "error",
            Errors = result.Errors.Concat(mismatches).ToList(),
            Warnings = result.Warnings.Concat(after.Warnings).Distinct(StringComparer.Ordinal).ToList()
        };
        if (!string.IsNullOrEmpty(result.BackupPath))
            new BackupService(paths).UpdateResult(result.BackupPath, failed);
        return failed;
    }

    public WorldMetaInfo ReadMeta(string worldRoot) => WorldMetaReader.ReadInfo(worldRoot);

    static string Describe(WorldMetaEdit edit)
    {
        var fields = new List<string>();
        if (edit.SetVersion) fields.Add(WorldMetaNames.Version);
        if (edit.Mode != null) fields.Add(WorldMetaNames.Mode);
        if (edit.Seed != null) fields.Add(WorldMetaNames.Seed);
        if (edit.Time.HasValue) fields.Add(WorldMetaNames.Time);
        if (edit.SpawnHud.HasValue) fields.Add(WorldMetaNames.Spawn);
        if (edit.Beds.HasValue) fields.Add(WorldMetaNames.Beds);
        if (edit.Plants.HasValue) fields.Add(WorldMetaNames.Plants);
        return fields.Count == 0 ? "Мета мира: нет изменений." : "Мета мира: " + string.Join(", ", fields);
    }

    static void CheckValue(bool requested, bool same, string field, List<string> mismatches)
    {
        if (requested && !same)
            mismatches.Add(field + ": проверка после записи не прошла.");
    }

    static OperationResult Rejected(OperationPlan plan)
        => new(NewOpId(), "error", "", new List<string>(plan.Errors), new List<string>(plan.Warnings))
        {
            WorldPath = plan.WorldPath,
            OperationType = "meta"
        };

    static string NewOpId() => "op-" + Guid.NewGuid().ToString("N")[..12];

    static byte[] SingleBytes(float value)
    {
        byte[] bytes = new byte[WorldMetaReader.BinarySize];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));
        return bytes;
    }

    static byte[] Int32Bytes(int value)
    {
        byte[] bytes = new byte[WorldMetaReader.BinarySize];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    static byte[] SpawnBytes(int worldX, int worldY, int worldZ)
    {
        byte[] bytes = new byte[WorldMetaReader.SpawnSize];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0, 4), BitConverter.SingleToInt32Bits(worldX));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4, 4), BitConverter.SingleToInt32Bits(worldY));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8, 4), BitConverter.SingleToInt32Bits(worldZ));
        return bytes;
    }
}

/// <summary>UI-facing facade for meta reads, previews and confirmed edits.</summary>
public sealed class WorldMetaService
{
    readonly WorldMetaEditor editor;

    public WorldMetaService(DataPaths? paths = null)
    {
        editor = new WorldMetaEditor(paths);
    }

    public WorldMetaInfo ReadMeta(string worldRoot) => editor.ReadMeta(worldRoot);

    public WorldMetaReadResult Read(string worldRoot) => WorldMetaReader.Read(worldRoot);

    public OperationPlan PlanMetaEdit(string worldRoot, WorldMetaEdit edit)
        => editor.PlanMetaEdit(worldRoot, edit);

    public OperationResult ApplyMetaEdit(string worldRoot, WorldMetaEdit edit, CancellationToken ct,
        IProgress<OperationProgress>? progress = null, bool dryRun = false)
        => editor.ApplyMetaEdit(worldRoot, edit, ct, progress, dryRun);

    /// <summary>Applies an already built plan without asking the UI to rebuild it from strings.</summary>
    public OperationResult ApplyMetaEdit(OperationPlan plan, WorldMetaEdit edit, CancellationToken ct,
        IProgress<OperationProgress>? progress = null, bool dryRun = false)
        => editor.ApplyMetaEdit(plan, edit, ct, progress, dryRun);
}
