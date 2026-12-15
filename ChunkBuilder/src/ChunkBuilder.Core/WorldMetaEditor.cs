using System.Buffers.Binary;
using System.Text;

namespace ChunkBuilder;

/// <summary>
/// Explicit meta edit: every nullable member is "not requested". Only mode, seed.txt and
/// last.pos are editable. last.pos is always HUD input and is converted to world XYZ on write.
/// version, time.dat, beds and Plants are read-only and have no edit fields at all.
/// Unknown size of a meta file blocks the edit unless ForceUnknownMeta is set.
/// </summary>
public sealed record WorldMetaEdit
{
    public string? Mode { get; init; }
    public string? Seed { get; init; }
    public HudPoint? SpawnHud { get; init; }
    public bool ForceUnknownMeta { get; init; }

    public bool IsEmpty => Mode == null && Seed == null && SpawnHud == null;
}

/// <summary>
/// Writes only mode, seed.txt and last.pos through plan → BackupService/OperationRunner →
/// post-write read-back. version, time.dat, beds, Plants, chunks, chests, Sign and region folders
/// are never in the plan.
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

        if (plan.Errors.Count > 0)
            return plan;

        if (edit.Mode != null)
            Add(WorldMetaNames.Mode, Utf8NoBom.GetBytes(edit.Mode), read);

        if (edit.Seed != null)
            Add(WorldMetaNames.Seed, Utf8NoBom.GetBytes(edit.Seed), read);

        if (edit.SpawnHud is { } hud)
        {
            // HUD (X, Z, Y) → world (X, Y, Z); HudPoint holds the conversion.
            Add(WorldMetaNames.Spawn, SpawnBytes(hud.WorldX, hud.WorldY, hud.WorldZ), read);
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
        CheckValue(edit.Mode != null, after.Mode == edit.Mode, WorldMetaNames.Mode, mismatches);
        CheckValue(edit.Seed != null, after.Seed == edit.Seed, WorldMetaNames.Seed, mismatches);
        if (edit.SpawnHud is { } hud)
        {
            bool same = after.SpawnWorldX == hud.WorldX && after.SpawnWorldY == hud.WorldY
                        && after.SpawnWorldZ == hud.WorldZ;
            CheckValue(true, same, WorldMetaNames.Spawn, mismatches);
        }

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
        if (edit.Mode != null) fields.Add(WorldMetaNames.Mode);
        if (edit.Seed != null) fields.Add(WorldMetaNames.Seed);
        if (edit.SpawnHud.HasValue) fields.Add(WorldMetaNames.Spawn);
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
