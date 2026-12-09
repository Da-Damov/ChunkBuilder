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
        => BuildOperation(worldRoot, request, preview, threads: 1, cancellationToken: default);

    /// <summary>
    /// Executable plan; with threads &gt; 1 the chunk payloads of a bounded batch are generated
    /// in parallel by workers while OperationRunner stays the only writer (P7a). The result is
    /// independent of the thread count: every chunk is a pure function of request + coordinates.
    /// </summary>
    public static OperationPlan BuildOperation(string worldRoot, GenerationRequest request, GeneratePlan preview,
        int threads, CancellationToken cancellationToken = default)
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

        int resolved = ResolveThreads(threads);
        ChunkBatch? batch = null;
        if (resolved > 1)
        {
            List<GenerateTarget> content = preview.Targets
                .Where(target => target.Action != PlanAction.Delete)
                .ToList();
            batch = new ChunkBatch(request, content, resolved, cancellationToken);
        }

        int index = 0;
        foreach (GenerateTarget target in preview.Targets)
        {
            if (target.Action == PlanAction.Delete)
            {
                plan.Files.Add(new OperationFile(target.RelativePath, PlanAction.Delete));
                continue;
            }

            int current = index++;
            int cx = target.Cx;
            int cy = target.Cy;
            int cz = target.Cz;
            plan.Files.Add(new OperationFile(target.RelativePath, target.Action,
                batch == null
                    ? () => WorldGenerator.BuildChunk(request, cx, cy, cz)
                    : () => batch.Get(current)));
        }

        return plan;
    }

    /// <summary>Upper bound of worker threads on Android (all "Авто" values are capped there).</summary>
    public const int AndroidMaxThreads = 4;

    /// <summary>
    /// "Все" = all available cores; on Android at most <see cref="AndroidMaxThreads"/>.
    /// The settings UI and the CLI use the same bound.
    /// </summary>
    public static int MaxThreads
    {
        get
        {
            int cpu = Math.Max(1, Environment.ProcessorCount);
            return OperatingSystem.IsAndroid() ? Math.Min(cpu, AndroidMaxThreads) : cpu;
        }
    }

    /// <summary>0 (or less) = "Все" = <see cref="MaxThreads"/>; explicit values are clamped 1..MaxThreads.</summary>
    public static int ResolveThreads(int threads)
    {
        int max = MaxThreads;
        if (threads <= 0)
            return max;
        return Math.Clamp(threads, 1, max);
    }

    /// <summary>
    /// Bounded look-ahead window: one batch of chunks is generated by Parallel.For on demand,
    /// cached until the next batch is requested. Memory stays at one batch, no background
    /// threads survive the operation.
    /// </summary>
    sealed class ChunkBatch
    {
        readonly GenerationRequest request;
        readonly IReadOnlyList<GenerateTarget> targets;
        readonly int threads;
        readonly int size;
        readonly CancellationToken cancellationToken;
        readonly Dictionary<int, byte[]> cache = new();
        readonly object gate = new();
        int loadedStart = -1;

        public ChunkBatch(GenerationRequest request, IReadOnlyList<GenerateTarget> targets, int threads,
            CancellationToken cancellationToken)
        {
            this.request = request;
            this.targets = targets;
            this.threads = Math.Max(1, threads);
            size = this.threads * 4;
            this.cancellationToken = cancellationToken;
        }

        public byte[] Get(int index)
        {
            lock (gate)
            {
                int start = index / size * size;
                if (start != loadedStart)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int end = Math.Min(targets.Count, start + size);
                    var results = new byte[end - start][];
                    var parallelOptions = new ParallelOptions
                    {
                        MaxDegreeOfParallelism = threads,
                        CancellationToken = cancellationToken
                    };
                    try
                    {
                        Parallel.For(start, end, parallelOptions, i =>
                        {
                            GenerateTarget target = targets[i];
                            results[i - start] = WorldGenerator.BuildChunk(request, target.Cx, target.Cy, target.Cz);
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (AggregateException exception)
                    {
                        throw exception.Flatten().InnerExceptions[0];
                    }

                    cache.Clear();
                    for (int i = start; i < end; i++)
                        cache[i] = results[i - start];
                    loadedStart = start;
                }

                return cache[index];
            }
        }
    }

    static string ModeName(GenerationMode mode) => mode switch
    {
        GenerationMode.Fields => "поля",
        GenerationMode.Beautiful => "красивый мир",
        _ => "рельеф"
    };
}
