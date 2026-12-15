using ChunkBuilder;

namespace ChunkBuilder.Scripting;

/// <summary>Inputs of a preset run (preset-format.md §9).</summary>
public sealed class PresetRunOptions
{
    public string PresetRoot { get; init; } = "";
    public PresetManifest Manifest { get; init; } = null!;
    public string WorldPath { get; init; } = "";
    public ChunkSpan Span { get; init; }

    /// <summary>Explicit seed override; null uses manifest.seed.</summary>
    public int? Seed { get; init; }

    /// <summary>Explicit light override; null uses manifest.defaultLight.</summary>
    public int? DefaultLight { get; init; }

    /// <summary>Soft chunk limit (null = all chunks of the span).</summary>
    public long? Limit { get; init; }

    /// <summary>Worker threads; 0 = «Все» = all cores (Android ≤ 4), explicit 1..CPU.</summary>
    public int Threads { get; init; }

    public bool OverwriteExisting { get; init; }

    /// <summary>«Пересоздать» is not supported by script presets: setting it is an error.</summary>
    public bool DeleteExisting { get; init; }

    public ScriptBackupMode Backup { get; init; } = ScriptBackupMode.Touched;
    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
    public bool DryRun { get; init; }
    public DataPaths? DataPaths { get; init; }
}

/// <summary>Read-only estimate of a preset run: chunk counts plus compiled layers/instances.</summary>
public sealed class PresetPlan
{
    public string PresetRoot { get; init; } = "";
    public string PresetId { get; init; } = "";
    public ChunkSpan Span { get; init; }
    public long TotalChunks { get; init; }
    public long CreateChunks { get; init; }
    public long OverwriteChunks { get; init; }
    public long SkipChunks { get; init; }

    /// <summary>True when the soft limit cut the plan.</summary>
    public bool Limited { get; init; }

    public long Limit { get; init; }
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
    public PresetCompileResult? Compile { get; init; }
    public bool Ok => Diagnostics.All(d => d.Severity != PresetSeverity.Error);

    /// <summary>Scripts can touch fewer chunks than the span: the counts are an upper bound.</summary>
    public bool CountsAreUpperBound => true;
}

/// <summary>
/// Runs a v2 preset through the normal operation pipeline: scripts through
/// <see cref="ScriptRunner"/>, then <see cref="OperationRunner"/> (lock, journal, backup, atomic
/// writes). v1 presets are read-only and are never executed by the new compiler.
/// </summary>
public static class PresetOperation
{
    /// <summary>Seed actually used by a run: explicit override or manifest.seed.</summary>
    public static int EffectiveSeed(PresetManifest manifest, int? seed)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return seed ?? manifest.Seed;
    }

    /// <summary>Light actually used by a run: explicit override or manifest.defaultLight.</summary>
    public static int EffectiveLight(PresetManifest manifest, int? light)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return light ?? manifest.DefaultLight;
    }

    public static PresetPlan BuildPlan(string presetRoot, PresetManifest manifest, ChunkSpan span,
        long? limit = null, int? seed = null, int? light = null)
        => BuildPlan(presetRoot, manifest, span, worldPath: null, overwrite: false, limit, rebuild: false,
            seed, light);

    /// <summary>
    /// Compiles/validates and counts the chunks of the span. With a world path the existing
    /// .chunk files are counted too (create/skip/overwrite); the soft limit caps the counts.
    /// Never writes anything.
    /// </summary>
    public static PresetPlan BuildPlan(string presetRoot, PresetManifest manifest, ChunkSpan span,
        string? worldPath, bool overwrite, long? limit = null, bool rebuild = false,
        int? seed = null, int? light = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        presetRoot ??= "";

        PresetCompileResult compiled = PresetCompiler.Compile(presetRoot, manifest);
        long existingChunks = CountExisting(worldPath, span);

        long total = span.Count;
        long capped = total;
        if (limit is { } cap && cap >= 0 && total > cap)
            capped = cap;
        bool limited = capped != total;

        long creates = Math.Max(0, capped - existingChunks);
        long overwrites = overwrite ? Math.Min(existingChunks, capped) : 0;
        long skips = overwrite ? 0 : Math.Min(existingChunks, capped);

        return new PresetPlan
        {
            PresetRoot = presetRoot,
            PresetId = manifest.Id,
            Span = span,
            TotalChunks = total,
            CreateChunks = creates,
            OverwriteChunks = overwrites,
            SkipChunks = skips,
            Limited = limited,
            Limit = limited ? capped : 0,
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

        if (manifest.IsLegacyV1)
        {
            return Error(options, new[]
            {
                "Пресет в старом формате v1 не запускается: мигрируйте его в черновик."
            });
        }

        if (options.DeleteExisting)
        {
            return Error(options, new[]
            {
                "Пересоздание (--rebuild) не поддерживается пресетами: используйте --overwrite."
            });
        }

        PresetCompileResult compiled = PresetCompiler.Compile(options.PresetRoot, manifest);
        if (!compiled.Ok || compiled.Program == null)
        {
            return Error(options, compiled.Diagnostics
                .Where(d => d.Severity == PresetSeverity.Error)
                .Select(d => d.ToString())
                .DefaultIfEmpty("Пресет не компилируется."));
        }
        ScriptUnit unit = compiled.Program.Flatten().Unit ?? throw new InvalidOperationException(
            "Программа пресета пуста.");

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
        return new ScriptRunner(scriptOptions, unit).Run();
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
    public int? Seed { get; init; }
    public int? DefaultLight { get; init; }
    public int Step { get; init; } = 1;
    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
}

/// <summary>Trial run of a v2 preset in memory; the heightmap is drawn by the UI.</summary>
public static class PresetPreview
{
    public static Heightmap Run(PresetPreviewOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        PresetManifest manifest = options.Manifest
            ?? throw new ArgumentException("Manifest обязателен.", nameof(options));

        PresetCompileResult compiled = PresetCompiler.Compile(options.PresetRoot, manifest);
        if (!compiled.Ok || compiled.Program == null)
        {
            throw new InvalidOperationException("Пресет не компилируется: "
                + string.Join("; ", compiled.Diagnostics.Select(d => d.Message)));
        }

        return ScriptPreview.Run(new ScriptPreviewOptions
        {
            Program = compiled.Program.Flatten(),
            ScriptRoot = options.PresetRoot,
            Span = options.Span,
            Seed = PresetOperation.EffectiveSeed(manifest, options.Seed),
            DefaultLight = PresetOperation.EffectiveLight(manifest, options.DefaultLight),
            Step = options.Step,
            CancellationToken = options.CancellationToken,
            Progress = options.Progress
        });
    }
}
