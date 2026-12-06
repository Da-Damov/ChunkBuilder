namespace ChunkBuilder;

/// <summary>One chunk selected for relight.</summary>
public readonly record struct RelightTarget(int Cx, int Cy, int Cz, string RelativePath);

/// <summary>
/// Read-only preview of relight: only existing chunks in the span, only bs-code-5 bodies.
/// md-4/unknown files and runs with blockId &gt; 500 are skipped with a warning and never rewritten.
/// </summary>
public sealed class RelightPlan
{
    public string WorldPath { get; init; } = "";
    public ChunkSpan Span { get; init; }
    public int Sun { get; init; }
    public string Description { get; set; } = "";

    public List<string> Overwrite { get; } = new();
    public List<string> Skip { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Errors { get; } = new();
    public List<RelightTarget> Targets { get; } = new();

    public bool Limited { get; set; }
    public long Limit { get; set; }
    public long Planned { get; set; }
    public long Processed { get; set; }

    public bool NeedsBackup => Overwrite.Count > 0;
    public bool Ok => Errors.Count == 0;
    public int ChunkCount => (int)Math.Min(int.MaxValue, Processed);
}

/// <summary>
/// Relight is one of the two places allowed to touch individual blocks: it unpacks an existing
/// chunk, sets data = (id == Water) ? 0 : Sun, keeps every id and packs 5-byte runs again.
/// </summary>
public static class RelightOperation
{
    public static RelightPlan BuildPlan(string worldRoot, ChunkSpan span, int sun, long? limit = null)
    {
        var plan = new RelightPlan
        {
            WorldPath = worldRoot,
            Span = span,
            Sun = sun,
            Description = "Освещение: data = Water ? 0 : " + sun
        };

        if (string.IsNullOrWhiteSpace(worldRoot) || !Directory.Exists(worldRoot))
        {
            plan.Errors.Add("Папка мира не найдена: " + worldRoot);
            return plan;
        }

        if (sun < 0 || sun > 15)
        {
            plan.Errors.Add("--sun должно быть 0..15.");
            return plan;
        }

        long planned = span.Count;
        long processCount = planned;
        if (limit is { } cap && cap >= 0 && planned > cap)
        {
            processCount = cap;
            plan.Limited = true;
            plan.Limit = cap;
            plan.Warnings.Add("Диапазон " + planned + " чанков больше мягкого лимита " + cap
                              + ": обрабатываются первые " + cap + " в порядке X→Z→Y.");
        }

        plan.Planned = planned;

        long processed = 0;
        foreach ((int cx, int cy, int cz) in span.Enumerate())
        {
            if (processed >= processCount)
                break;
            processed++;

            string relative = ChunkFiles.RegionName(cx, cy, cz) + "/" + ChunkFiles.ChunkName(cx, cy, cz);
            string full = ChunkFiles.ChunkPath(worldRoot, cx, cy, cz);
            if (!File.Exists(full))
            {
                plan.Skip.Add(relative);
                continue;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(full);
            }
            catch (IOException ex)
            {
                plan.Skip.Add(relative);
                plan.Warnings.Add(relative + ": не читается (" + ex.Message + "), файл не изменён.");
                continue;
            }

            if (!ChunkRle.TryValidate(bytes, out string error))
            {
                plan.Skip.Add(relative);
                plan.Warnings.Add(relative + ": " + error + " Файл не изменён.");
                continue;
            }

            plan.Overwrite.Add(relative);
            plan.Targets.Add(new RelightTarget(cx, cy, cz, relative));
        }

        plan.Processed = processed;
        return plan;
    }

    public static OperationPlan BuildOperation(string worldRoot, ChunkSpan span, int sun, long? limit = null)
        => BuildOperation(worldRoot, span, sun, BuildPlan(worldRoot, span, sun, limit));

    public static OperationPlan BuildOperation(string worldRoot, ChunkSpan span, int sun, RelightPlan preview)
    {
        if (preview is null)
            throw new ArgumentNullException(nameof(preview));

        var plan = new OperationPlan
        {
            Type = OperationType.Relight,
            WorldPath = worldRoot,
            Description = preview.Description,
            NeedsBackup = preview.NeedsBackup,
            ChunkCount = preview.ChunkCount,
            Span = span
        };
        plan.Warnings.AddRange(preview.Warnings);
        plan.Errors.AddRange(preview.Errors);

        byte level = (byte)sun;
        foreach (RelightTarget target in preview.Targets)
        {
            string full = ChunkFiles.ChunkPath(worldRoot, target.Cx, target.Cy, target.Cz);
            string relative = target.RelativePath;
            plan.Files.Add(new OperationFile(relative, PlanAction.Overwrite, () => RelightPayload(full, level)));
        }

        return plan;
    }

    /// <summary>Reads, re-lights and re-packs one chunk: ids are preserved, water data stays 0.</summary>
    static byte[] RelightPayload(string fullPath, byte sun)
    {
        byte[] bytes = File.ReadAllBytes(fullPath);
        if (!ChunkRle.TryUnpack(bytes, out (ushort Id, byte Data)[] blocks, out string error))
            throw new InvalidOperationException(error);

        for (int i = 0; i < blocks.Length; i++)
            blocks[i].Data = blocks[i].Id == WorldGenerator.Water ? (byte)0 : sun;

        return ChunkRle.Pack(blocks);
    }
}
