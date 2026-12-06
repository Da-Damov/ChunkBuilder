namespace ChunkBuilder;

/// <summary>One chunk slot of a generation plan with its resolved action.</summary>
public readonly record struct GenerateTarget(int Cx, int Cy, int Cz, string RelativePath, PlanAction Action);

/// <summary>
/// Read-only preview of a generate run. Existing chunks are skipped by default, overwritten
/// with <see cref="GenerationRequest.OverwriteExisting"/> or deleted+created with
/// <see cref="GenerationRequest.DeleteExisting"/>. Only .chunk files are in scope: chests and
/// Sign are never touched. <see cref="Limited"/> marks the soft 8192 limit ("Ограничить").
/// </summary>
public sealed class GeneratePlan
{
    public string WorldPath { get; init; } = "";
    public ChunkSpan Span { get; init; }
    public GenerationRequest Request { get; init; } = null!;
    public string Description { get; set; } = "";

    public List<string> Create { get; } = new();
    public List<string> Overwrite { get; } = new();
    public List<string> Delete { get; } = new();
    public List<string> Skip { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Errors { get; } = new();

    /// <summary>Actions in execution order: deletes first (rebuild), then creates/overwrites.</summary>
    public List<GenerateTarget> Targets { get; } = new();

    public bool Limited { get; set; }
    public long Limit { get; set; }
    public long Planned { get; set; }
    public long Processed { get; set; }

    public bool NeedsBackup => Overwrite.Count > 0 || Delete.Count > 0;
    public bool Ok => Errors.Count == 0;
    public int ChunkCount => (int)Math.Min(int.MaxValue, Processed);
}

public static class GenerateOperation
{
    /// <summary>Soft limit of generate/relight (same 8192 as every other operation).</summary>
    public static bool ExceedsSoftLimit(ChunkSpan span) => span.Count > ChunkSpan.MaxChunks;

    /// <summary>
    /// Read-only plan: checks the world folder, validates the request, applies the soft limit and
    /// resolves skip/overwrite/delete/create. Never writes a file.
    /// </summary>
    public static GeneratePlan BuildPlan(string worldRoot, GenerationRequest request, long? limit = null)
    {
        var plan = new GeneratePlan
        {
            WorldPath = worldRoot,
            Span = request.Span,
            Request = request,
            Description = "Генерация (" + ModeName(request.Mode) + ")"
        };

        if (string.IsNullOrWhiteSpace(worldRoot) || !Directory.Exists(worldRoot))
        {
            plan.Errors.Add("Папка мира не найдена: " + worldRoot);
            return plan;
        }

        request.Validate(plan.Errors, plan.Warnings);
        if (!File.Exists(Path.Combine(worldRoot, "seed.txt")))
            plan.Warnings.Add("В папке мира нет seed.txt: похоже, это не папка мира.");
        if (plan.Errors.Count > 0)
            return plan;

        ChunkSpan span = request.Span;
        long planned = span.Count;
        long processCount = planned;
        if (limit is { } cap && cap >= 0 && planned > cap)
        {
            processCount = cap;
            plan.Limited = true;
            plan.Limit = cap;
            plan.Warnings.Add("Диапазон " + planned + " чанков больше мягкого лимита " + cap
                              + ": обрабатываются первые " + cap + " в порядке X→Z→Y, Span для fade остаётся исходным.");
        }

        plan.Planned = planned;

        var deleteTargets = new List<GenerateTarget>();
        var createTargets = new List<GenerateTarget>();
        long processed = 0;
        foreach ((int cx, int cy, int cz) in span.Enumerate())
        {
            if (processed >= processCount)
                break;
            processed++;

            string relative = ChunkFiles.RegionName(cx, cy, cz) + "/" + ChunkFiles.ChunkName(cx, cy, cz);
            bool exists = File.Exists(ChunkFiles.ChunkPath(worldRoot, cx, cy, cz));

            if (!exists)
            {
                plan.Create.Add(relative);
                createTargets.Add(new GenerateTarget(cx, cy, cz, relative, PlanAction.Create));
            }
            else if (request.DeleteExisting)
            {
                plan.Delete.Add(relative);
                plan.Create.Add(relative);
                deleteTargets.Add(new GenerateTarget(cx, cy, cz, relative, PlanAction.Delete));
                createTargets.Add(new GenerateTarget(cx, cy, cz, relative, PlanAction.Create));
            }
            else if (request.OverwriteExisting)
            {
                plan.Overwrite.Add(relative);
                createTargets.Add(new GenerateTarget(cx, cy, cz, relative, PlanAction.Overwrite));
            }
            else
            {
                plan.Skip.Add(relative);
            }
        }

        plan.Processed = processed;
        plan.Targets.AddRange(deleteTargets);
        plan.Targets.AddRange(createTargets);
        return plan;
    }

    public static OperationPlan BuildOperation(string worldRoot, GenerationRequest request, long? limit = null)
        => BuildOperation(worldRoot, request, BuildPlan(worldRoot, request, limit));

    /// <summary>Executable plan with lazily generated payloads (one chunk at a time).</summary>
    public static OperationPlan BuildOperation(string worldRoot, GenerationRequest request, GeneratePlan preview)
    {
        if (preview is null)
            throw new ArgumentNullException(nameof(preview));

        var plan = new OperationPlan
        {
            Type = OperationType.Generate,
            WorldPath = worldRoot,
            Description = preview.Description,
            NeedsBackup = preview.NeedsBackup,
            ChunkCount = preview.ChunkCount,
            Span = request.Span
        };
        plan.Warnings.AddRange(preview.Warnings);
        plan.Errors.AddRange(preview.Errors);

        foreach (GenerateTarget target in preview.Targets)
        {
            if (target.Action == PlanAction.Delete)
            {
                plan.Files.Add(new OperationFile(target.RelativePath, PlanAction.Delete));
                continue;
            }

            int cx = target.Cx;
            int cy = target.Cy;
            int cz = target.Cz;
            plan.Files.Add(new OperationFile(target.RelativePath, target.Action,
                () => WorldGenerator.BuildChunk(request, cx, cy, cz)));
        }

        return plan;
    }

    static string ModeName(GenerationMode mode) => mode switch
    {
        GenerationMode.Fields => "поля",
        GenerationMode.Beautiful => "красивый мир",
        _ => "рельеф"
    };
}
