using ChunkBuilder;

namespace ChunkBuilder.Scripting;

/// <summary>Inputs of a preset run (preset-format.md §9).</summary>
public sealed class PresetRunOptions
{
    public string PresetRoot { get; init; } = "";
    public PresetManifest Manifest { get; init; } = null!;
    public string WorldPath { get; init; } = "";
    public ChunkSpan Span { get; init; }
    public int Seed { get; init; }
    public int DefaultLight { get; init; } = 1;
    public bool OverwriteExisting { get; init; }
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
    public long SkipChunks { get; init; }
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
    public PresetCompileResult? Compile { get; init; }
    public GenerationRequest? TerrainRequest { get; init; }
    public bool Ok => Diagnostics.All(d => d.Severity != PresetSeverity.Error);
}

/// <summary>
/// Runs a preset through the normal operation pipeline: scripts through <see cref="ScriptRunner"/>,
/// terrain through <see cref="GenerateOperation"/>; both end in <see cref="OperationRunner"/>
/// (lock, journal, backup, atomic writes).
/// </summary>
public static class PresetOperation
{
    public static PresetPlan BuildPlan(string presetRoot, PresetManifest manifest, ChunkSpan span)
        => BuildPlan(presetRoot, manifest, span, worldPath: null, overwrite: false);

    /// <summary>
    /// Compiles/validates and counts the chunks of the span. With a world path the existing
    /// .chunk files are counted too (create/skip/overwrite). Never writes anything.
    /// </summary>
    public static PresetPlan BuildPlan(string presetRoot, PresetManifest manifest, ChunkSpan span,
        string? worldPath, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        presetRoot ??= "";

        if (manifest.Runtime == PresetRuntime.Terrain)
        {
            var diagnostics = new List<PresetDiagnostic>();
            if (manifest.Terrain == null)
            {
                diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                    "runtime=terrain требует блок terrain.", presetRoot));
                return new PresetPlan
                {
                    PresetRoot = presetRoot,
                    PresetId = manifest.Id,
                    Runtime = manifest.Runtime,
                    Span = span,
                    Diagnostics = diagnostics
                };
            }

            GenerationRequest request = manifest.Terrain.ToRequest(span, manifest.Seed, manifest.DefaultLight,
                overwrite);
            var errors = new List<string>();
            var warnings = new List<string>();
            request.Validate(errors, warnings);
            foreach (string error in errors)
                diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                    error, presetRoot));
            foreach (string warning in warnings)
                diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Warning,
                    warning, presetRoot));

            long existing = CountExisting(worldPath, span);
            return new PresetPlan
            {
                PresetRoot = presetRoot,
                PresetId = manifest.Id,
                Runtime = manifest.Runtime,
                Span = span,
                TotalChunks = span.Count,
                CreateChunks = span.Count - existing,
                OverwriteChunks = overwrite ? existing : 0,
                SkipChunks = overwrite ? 0 : existing,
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
            if (manifest.Terrain == null)
                return Error(options, new[] { "runtime=terrain без блока terrain." });

            GenerationRequest request = manifest.Terrain.ToRequest(options.Span, options.Seed,
                options.DefaultLight, options.OverwriteExisting);
            GeneratePlan preview = GenerateOperation.BuildPlan(options.WorldPath, request);
            if (!preview.Ok)
                return Error(options, preview.Errors);
            OperationPlan operation = GenerateOperation.BuildOperation(options.WorldPath, request, preview);
            return new OperationRunner(dataPaths).Run(operation, new OperationOptions
            {
                DryRun = options.DryRun,
                CancellationToken = options.CancellationToken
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
            Seed = options.Seed,
            OverwriteExisting = options.OverwriteExisting,
            Backup = options.Backup,
            DefaultLight = options.DefaultLight,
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
}

/// <summary>Inputs of a preset preview: the same span/seed as the run but nothing is written.</summary>
public sealed class PresetPreviewOptions
{
    public string PresetRoot { get; init; } = "";
    public PresetManifest Manifest { get; init; } = null!;
    public ChunkSpan Span { get; init; }
    public int Seed { get; init; }
    public int DefaultLight { get; init; } = 1;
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
            if (manifest.Terrain == null)
                throw new InvalidOperationException("runtime=terrain без блока terrain.");
            GenerationRequest request = manifest.Terrain.ToRequest(options.Span, options.Seed,
                options.DefaultLight);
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
            Seed = options.Seed,
            DefaultLight = options.DefaultLight,
            Step = options.Step,
            CancellationToken = options.CancellationToken,
            Progress = options.Progress
        });
    }
}
