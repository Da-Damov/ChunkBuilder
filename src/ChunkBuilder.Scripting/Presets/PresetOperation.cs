using ChunkBuilder;

namespace ChunkBuilder.Scripting;

/// <summary>Inputs of a preset run (preset-format.md §9).</summary>
public sealed class PresetRunOptions
{
    public string PresetRoot { get; init; } = "";
    public PresetManifest Manifest { get; init; } = null!;
    public string WorldPath { get; init; } = "";
    public ChunkSpan Span { get; init; }

    /// <summary>Explicit seed override; null uses the preset (terrain.seed for terrain, manifest.seed for scripts).</summary>
    public int? Seed { get; init; }

    /// <summary>Explicit light override; null uses the preset (terrain.sunLevel / manifest.defaultLight).</summary>
    public int? DefaultLight { get; init; }

    /// <summary>Soft chunk limit of the terrain path (null = all chunks of the span).</summary>
    public long? Limit { get; init; }

    /// <summary>Worker threads; 0 = «Все» = all cores (Android ≤ 4), explicit 1..CPU.</summary>
    public int Threads { get; init; }

    public bool OverwriteExisting { get; init; }

    /// <summary>«Пересоздать»: delete existing chunks and create them again (terrain only, wins over overwrite).</summary>
    public bool DeleteExisting { get; init; }

    public ScriptBackupMode Backup { get; init; } = ScriptBackupMode.Touched;
    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
    public bool DryRun { get; init; }
    public DataPaths? DataPaths { get; init; }
}

/// <summary>Read-only estimate of a preset run: chunk counts plus layers/instances or terrain request.</summary>
public sealed class PresetPlan
{
    public string PresetRoot { get; init; } = "";
    public string PresetId { get; init; } = "";
    public PresetRuntime Runtime { get; init; }
    public ChunkSpan Span { get; init; }
    public long TotalChunks { get; init; }
    public long CreateChunks { get; init; }
    public long OverwriteChunks { get; init; }
    public long DeleteChunks { get; init; }
    public long SkipChunks { get; init; }

    /// <summary>True when the terrain soft limit cut the plan (same meaning as GeneratePlan.Limited).</summary>
    public bool Limited { get; init; }

    public long Limit { get; init; }
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
    public PresetCompileResult? Compile { get; init; }
    public GenerationRequest? TerrainRequest { get; init; }
    public bool Ok => Diagnostics.All(d => d.Severity != PresetSeverity.Error);

    /// <summary>
    /// Scripts can touch fewer chunks than the span: create/skip/overwrite are an upper bound.
    /// The exact plan is a dry run. Terrain counts are exact.
    /// </summary>
    public bool CountsAreUpperBound => Runtime == PresetRuntime.Scripts;
}

/// <summary>
/// Runs a preset through the normal operation pipeline: scripts through <see cref="ScriptRunner"/>,
/// terrain through <see cref="GenerateOperation"/>; both end in <see cref="OperationRunner"/>
/// (lock, journal, backup, atomic writes).
/// </summary>
public static class PresetOperation
{
    /// <summary>
    /// Terrain settings of a preset: the terrain node of an enabled layer first, then the legacy
    /// <see cref="PresetManifest.Terrain"/> fallback; null when the preset has neither.
    /// </summary>
    public static TerrainPresetSettings? ResolveTerrain(PresetManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        foreach (PresetLayer layer in manifest.Layers)
        {
            if (!layer.Enabled)
                continue;
            foreach (PresetNode node in layer.Nodes)
            {
                if (node.Kind == PresetNodeKind.Terrain && node.Enabled && node.Terrain != null)
                    return node.Terrain;
            }
        }

        return manifest.Terrain;
    }

    /// <summary>Seed actually used by a run: explicit override, terrain.seed or manifest.seed.</summary>
    public static int EffectiveSeed(PresetManifest manifest, int? seed)
    {
        if (seed != null)
            return seed.Value;
        return ResolveTerrain(manifest)?.Seed ?? manifest.Seed;
    }

    /// <summary>Light actually used by a run: explicit override, terrain.sunLevel or manifest.defaultLight.</summary>
    public static int EffectiveLight(PresetManifest manifest, int? light)
    {
        if (light != null)
            return light.Value;
        return ResolveTerrain(manifest)?.SunLevel ?? manifest.DefaultLight;
    }

    public static PresetPlan BuildPlan(string presetRoot, PresetManifest manifest, ChunkSpan span,
        long? limit = null, int? seed = null, int? light = null)
        => BuildPlan(presetRoot, manifest, span, worldPath: null, overwrite: false, limit, rebuild: false,
            seed, light);

    /// <summary>
    /// Compiles/validates and counts the chunks of the span. With a world path the existing
    /// .chunk files are counted too (create/skip/overwrite); the terrain path applies the
    /// same soft limit as GenerateOperation. Seed/light default to the terrain settings and are
    /// only overridden when given. Never writes anything.
    /// </summary>
    public static PresetPlan BuildPlan(string presetRoot, PresetManifest manifest, ChunkSpan span,
        string? worldPath, bool overwrite, long? limit = null, bool rebuild = false,
        int? seed = null, int? light = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        presetRoot ??= "";

        if (manifest.Runtime == PresetRuntime.Terrain)
        {
            var diagnostics = new List<PresetDiagnostic>();
            TerrainPresetSettings? terrain = ResolveTerrain(manifest);
            if (terrain == null)
            {
                diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.TerrainMissing, PresetSeverity.Error,
                    "runtime=terrain без terrain-узла и без блока terrain.", presetRoot));
                return new PresetPlan
                {
                    PresetRoot = presetRoot,
                    PresetId = manifest.Id,
                    Runtime = manifest.Runtime,
                    Span = span,
                    Diagnostics = diagnostics
                };
            }

            GenerationRequest request = terrain.ToRequest(span, seed ?? terrain.Seed, light ?? terrain.SunLevel,
                overwrite, rebuild);
            var errors = new List<string>();
            var warnings = new List<string>();
            request.Validate(errors, warnings);
            foreach (string error in errors)
                diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                    error, presetRoot));
            foreach (string warning in warnings)
                diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Warning,
                    warning, presetRoot));

            if (!string.IsNullOrWhiteSpace(worldPath))
            {
                GeneratePlan preview = GenerateOperation.BuildPlan(worldPath, request, limit);
                foreach (string error in preview.Errors)
                    diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                        error, presetRoot));
                foreach (string warning in preview.Warnings)
                    diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Warning,
                        warning, presetRoot));
                return new PresetPlan
                {
                    PresetRoot = presetRoot,
                    PresetId = manifest.Id,
                    Runtime = manifest.Runtime,
                    Span = span,
                    TotalChunks = preview.Planned,
                    CreateChunks = preview.Create.Count,
                    OverwriteChunks = preview.Overwrite.Count,
                    DeleteChunks = preview.Delete.Count,
                    SkipChunks = preview.Skip.Count,
                    Limited = preview.Limited,
                    Limit = preview.Limit,
                    Diagnostics = diagnostics,
                    TerrainRequest = request
                };
            }

            long count = span.Count;
            bool limited = false;
            long applied = 0;
            if (limit is { } cap && cap >= 0 && count > cap)
            {
                count = cap;
                limited = true;
                applied = cap;
            }

            return new PresetPlan
            {
                PresetRoot = presetRoot,
                PresetId = manifest.Id,
                Runtime = manifest.Runtime,
                Span = span,
                TotalChunks = span.Count,
                CreateChunks = count,
                Limited = limited,
                Limit = applied,
                Diagnostics = diagnostics,
                TerrainRequest = request
            };
        }

        PresetCompileResult compiled = PresetCompiler.Compile(manifest, presetRoot);
        long existingChunks = CountExisting(worldPath, span);
        return new PresetPlan
        {
            PresetRoot = presetRoot,
            PresetId = manifest.Id,
            Runtime = manifest.Runtime,
            Span = span,
            TotalChunks = span.Count,
            CreateChunks = span.Count - existingChunks,
            OverwriteChunks = overwrite ? existingChunks : 0,
            SkipChunks = overwrite ? 0 : existingChunks,
            Layers = compiled.Layers,
            Instances = compiled.Instances,
            Diagnostics = compiled.Diagnostics,
            Compile = compiled
        };
    }

    static long CountExisting(string? worldPath, ChunkSpan span)
    {
        if (string.IsNullOrWhiteSpace(worldPath) || !Directory.Exists(worldPath))
            return 0;
        long count = 0;
        foreach ((int cx, int cy, int cz) in span.Enumerate())
        {
            if (File.Exists(ChunkFiles.ChunkPath(worldPath, cx, cy, cz)))
                count++;
        }

        return count;
    }

    public static OperationResult Run(PresetRunOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        PresetManifest manifest = options.Manifest
            ?? throw new ArgumentException("Manifest обязателен.", nameof(options));
        DataPaths dataPaths = options.DataPaths ?? DataPaths.FromEnvironment();

        if (manifest.Runtime == PresetRuntime.Terrain)
        {
            TerrainPresetSettings? terrain = ResolveTerrain(manifest);
            if (terrain == null)
                return Error(options, new[] { "runtime=terrain без terrain-узла и без блока terrain." });

            GenerationRequest request = terrain.ToRequest(options.Span, options.Seed,
                options.DefaultLight, options.OverwriteExisting, options.DeleteExisting);
            GeneratePlan preview = GenerateOperation.BuildPlan(options.WorldPath, request, options.Limit);
            if (!preview.Ok)
                return Error(options, preview.Errors);
            OperationPlan operation = GenerateOperation.BuildOperation(options.WorldPath, request, preview,
                options.Threads, options.CancellationToken);
            return new OperationRunner(dataPaths).Run(operation, new OperationOptions
            {
                DryRun = options.DryRun,
                CancellationToken = options.CancellationToken,
                Progress = options.Progress == null ? null : new ScriptProgressAdapter(options.Progress)
            });
        }

        if (options.DeleteExisting)
        {
            return Error(options, new[]
            {
                "Пересоздание (--rebuild) доступно только для terrain-пресетов: для скриптов используйте --overwrite."
            });
        }

        PresetCompileResult compiled = PresetCompiler.Compile(manifest, options.PresetRoot);
        if (!compiled.Ok || compiled.Program?.Unit == null)
        {
            return Error(options, compiled.Diagnostics
                .Where(d => d.Severity == PresetSeverity.Error)
                .Select(d => d.ToString())
                .DefaultIfEmpty("Пресет не компилируется."));
        }

        var scriptOptions = new ScriptRunOptions
        {
            ScriptRoot = options.PresetRoot,
            WorldPath = options.WorldPath,
            Span = options.Span,
            Seed = EffectiveSeed(manifest, options.Seed),
            OverwriteExisting = options.OverwriteExisting,
            Backup = options.Backup,
            DefaultLight = EffectiveLight(manifest, options.DefaultLight),
            Threads = options.Threads,
            CancellationToken = options.CancellationToken,
            Progress = options.Progress,
            DryRun = options.DryRun,
            DataPaths = dataPaths
        };
        return new ScriptRunner(scriptOptions, compiled.Program.Unit).Run();
    }

    static OperationResult Error(PresetRunOptions options, IEnumerable<string> errors)
        => new("", "error", "", errors.ToList(), new List<string>())
        {
            WorldPath = options.WorldPath,
            OperationType = "preset"
        };

    /// <summary>Operation progress is exposed to the UI through the same ScriptProgress shape.</summary>
    sealed class ScriptProgressAdapter : IProgress<OperationProgress>
    {
        readonly IProgress<ScriptProgress> inner;

        public ScriptProgressAdapter(IProgress<ScriptProgress> inner) => this.inner = inner;

        public void Report(OperationProgress value)
            => inner.Report(new ScriptProgress(value.TotalFiles, value.DoneFiles, "terrain", value.CurrentFile));
    }
}

/// <summary>Inputs of a preset preview: the same span/seed as the run but nothing is written.</summary>
public sealed class PresetPreviewOptions
{
    public string PresetRoot { get; init; } = "";
    public PresetManifest Manifest { get; init; } = null!;
    public ChunkSpan Span { get; init; }
    public int? Seed { get; init; }
    public int? DefaultLight { get; init; }
    public int Step { get; init; } = 1;
    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
}

/// <summary>Dispatches the preview by runtime: script trial run in memory or terrain heightmap.</summary>
public static class PresetPreview
{
    public static Heightmap Run(PresetPreviewOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        PresetManifest manifest = options.Manifest
            ?? throw new ArgumentException("Manifest обязателен.", nameof(options));

        if (manifest.Runtime == PresetRuntime.Terrain)
        {
            TerrainPresetSettings terrain = PresetOperation.ResolveTerrain(manifest)
                ?? throw new InvalidOperationException("runtime=terrain без terrain-узла и без блока terrain.");
            GenerationRequest request = terrain.ToRequest(options.Span, options.Seed, options.DefaultLight);
            return ScriptPreview.RunTerrain(request, options.Step, options.CancellationToken);
        }

        PresetCompileResult compiled = PresetCompiler.Compile(manifest, options.PresetRoot);
        if (!compiled.Ok || compiled.Program == null)
        {
            throw new InvalidOperationException("Пресет не компилируется: "
                + string.Join("; ", compiled.Diagnostics.Select(d => d.Message)));
        }

        return ScriptPreview.Run(new ScriptPreviewOptions
        {
            Program = compiled.Program,
            ScriptRoot = options.PresetRoot,
            Span = options.Span,
            Seed = EffectiveSeed(manifest, options.Seed),
            DefaultLight = EffectiveLight(manifest, options.DefaultLight),
            Step = options.Step,
            CancellationToken = options.CancellationToken,
            Progress = options.Progress
        });
    }

    static int EffectiveSeed(PresetManifest manifest, int? seed) => PresetOperation.EffectiveSeed(manifest, seed);

    static int EffectiveLight(PresetManifest manifest, int? light) => PresetOperation.EffectiveLight(manifest, light);
}
