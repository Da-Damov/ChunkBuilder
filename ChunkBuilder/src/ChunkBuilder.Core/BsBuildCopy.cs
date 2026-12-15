namespace ChunkBuilder;

/// <summary>
/// Existing target files found in the source archive, with the policies that will be applied.
/// Paths are world-relative, so UI can show the choice "перезаписать / не копировать".
/// </summary>
public sealed record CopyConflictReport(
    IReadOnlyList<string> Chunk,
    IReadOnlyList<string> Chest,
    string ChunkPolicy,
    string ChestPolicy);

/// <summary>Report of a copy: export of the source span, validated archive, import into the target.</summary>
public sealed record BsBuildCopyResult
{
    public string SourceWorld { get; init; } = "";
    public string TargetWorld { get; init; } = "";
    public string TempArchivePath { get; init; } = "";
    public BsBuildResult? Export { get; init; }
    public BsBuildReadResult? Read { get; init; }
    public OperationPlan? Plan { get; init; }
    public CopyConflictReport? Conflicts { get; init; }
    public OperationResult? Result { get; init; }
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool ValidationFailed { get; init; }

    public bool Ok => !ValidationFailed && Errors.Count == 0
                      && Export?.Ok == true && Read?.Ok == true
                      && Plan != null && Plan.Errors.Count == 0 && Result?.Ok == true;
}

/// <summary>
/// Copy = export the source span to a .bsbuild, validate it, import it with an offset, remove the
/// temporary archive in finally. The source world is only read; overlap inside one world works
/// because the archive is fully written before the first target file is touched.
/// </summary>
public static class BsBuildCopier
{
    public static BsBuildCopyResult Run(string sourceWorld, ChunkSpan span, string targetWorld,
        int offsetCx, int offsetCy, int offsetCz, DataPaths paths,
        OperationOptions? options = null, BsBuildConflictOptions? conflicts = null)
    {
        options ??= new OperationOptions();
        string opId = "copy-" + Guid.NewGuid().ToString("N")[..12];
        string tempPath = Path.Combine(paths.Root, "temp", opId + ".bsbuild");

        var result = new BsBuildCopyResult
        {
            SourceWorld = sourceWorld,
            TargetWorld = targetWorld,
            TempArchivePath = tempPath
        };

        if (string.IsNullOrWhiteSpace(sourceWorld) || !Directory.Exists(sourceWorld))
            return Reject(result, true, "Папка источника не найдена: " + sourceWorld);
        if (string.IsNullOrWhiteSpace(targetWorld) || !Directory.Exists(targetWorld))
            return Reject(result, true, "Папка назначения не найдена: " + targetWorld);
        if (span.Count > ChunkSpan.MaxChunks)
            return Reject(result, true, "Слишком большая область: " + span.Count + " чанков.");

        BsBuildPlan exportPlan = BsBuildWriter.BuildPlan(sourceWorld, span);
        if (!exportPlan.Ok)
            return Reject(result, true, string.Join("; ", exportPlan.Errors));

        if (options.DryRun)
        {
            // No file at all in dry-run: build and validate the archive in memory.
            using var memory = new MemoryStream();
            var export = BsBuildWriter.WriteToStream(exportPlan, memory, new OperationOptions
            {
                CancellationToken = options.CancellationToken,
                Progress = options.Progress
            });
            result = result with { Export = export };
            if (!export.Ok)
                return Reject(result, false, string.Join("; ", export.Errors));

            memory.Position = 0;
            return Finish(result, memory, null, targetWorld, offsetCx, offsetCy, offsetCz,
                conflicts, paths, options, dryRun: true);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
            if (File.Exists(tempPath))
                File.Delete(tempPath);

            var export = BsBuildWriter.Write(exportPlan, tempPath, paths, new OperationOptions
            {
                CancellationToken = options.CancellationToken,
                Progress = options.Progress
            });
            result = result with { Export = export };
            if (!export.Ok)
                return Reject(result, false, string.Join("; ", export.Errors));
            if (!File.Exists(tempPath))
                return Reject(result, false, "Архив копии не создан: " + tempPath);

            return Finish(result, null, tempPath, targetWorld, offsetCx, offsetCy, offsetCz,
                conflicts, paths, options, dryRun: false);
        }
        catch (System.IO.IOException ex)
        {
            return Reject(result, false, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Reject(result, false, ex.Message);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (System.IO.IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    static BsBuildCopyResult Finish(BsBuildCopyResult result, Stream? stream, string? filePath,
        string targetWorld, int offsetCx, int offsetCy, int offsetCz,
        BsBuildConflictOptions? conflicts, DataPaths paths, OperationOptions options, bool dryRun)
    {
        BsBuildReadResult read = stream != null
            ? BsBuildReader.Read(stream, "")
            : BsBuildReader.Read(filePath!);
        result = result with { Read = read };
        if (!read.Ok)
            return Reject(result, true, string.Join("; ", read.Errors));

        var resolved = ResolveConflicts(conflicts);
        OperationPlan plan = BsBuildImporter.BuildPlan(targetWorld, read.Archive!, offsetCx, offsetCy, offsetCz, resolved);
        result = result with
        {
            Plan = plan,
            Conflicts = CollectConflicts(targetWorld, plan, resolved)
        };
        if (plan.Errors.Count > 0)
            return Reject(result, true, string.Join("; ", plan.Errors));

        OperationResult run = new OperationRunner(paths).Run(plan, new OperationOptions
        {
            DryRun = dryRun,
            ContinueOnError = options.ContinueOnError,
            CancellationToken = options.CancellationToken,
            Progress = options.Progress
        });
        result = result with { Result = run };
        AddWarnings(result, read.Warnings);
        AddWarnings(result, plan.Warnings);
        AddWarnings(result, run.Warnings);
        foreach (string error in run.Errors)
        {
            if (!result.Errors.Contains(error, StringComparer.Ordinal))
                result.Errors.Add(error);
        }

        return result;
    }

    /// <summary>Stored → план-политика: ask резолвится в безопасный fallback (skip).</summary>
    static BsBuildConflictOptions ResolveConflicts(BsBuildConflictOptions? conflicts)
        => conflicts is null
            ? new BsBuildConflictOptions()
            : new BsBuildConflictOptions
            {
                ChunkConflict = BsBuildConflictOptions.ResolveAsk(conflicts.ChunkConflict, BsBuildConflictOptions.Skip),
                ChestConflict = BsBuildConflictOptions.ResolveAsk(conflicts.ChestConflict, BsBuildConflictOptions.Skip)
            };

    /// <summary>Read-only conflict list: a file is a conflict when it already exists in the target.</summary>
    static CopyConflictReport CollectConflicts(string targetWorld, OperationPlan plan,
        BsBuildConflictOptions? conflicts)
    {
        var chunks = new List<string>();
        var chests = new List<string>();
        foreach (OperationFile file in plan.Files)
        {
            bool isChunk = file.RelativePath.EndsWith(".chunk", StringComparison.OrdinalIgnoreCase);
            bool isChest = file.RelativePath.EndsWith(".chest", StringComparison.OrdinalIgnoreCase);
            if (!isChunk && !isChest)
                continue;
            if (!File.Exists(WorldPaths.ToLocal(targetWorld, file.RelativePath)))
                continue;

            (isChunk ? chunks : chests).Add(file.RelativePath);
        }

        return new CopyConflictReport(
            chunks,
            chests,
            BsBuildConflictOptions.ResolveAsk(conflicts?.ChunkConflict, BsBuildConflictOptions.Replace),
            BsBuildConflictOptions.ResolveAsk(conflicts?.ChestConflict, BsBuildConflictOptions.Skip));
    }

    static BsBuildCopyResult Reject(BsBuildCopyResult result, bool validation, string message)
    {
        if (!string.IsNullOrEmpty(message) && !result.Errors.Contains(message, StringComparer.Ordinal))
            result.Errors.Add(message);
        return result with { ValidationFailed = validation };
    }

    static void AddWarnings(BsBuildCopyResult result, IEnumerable<string> warnings)
    {
        foreach (string warning in warnings)
        {
            if (!result.Warnings.Contains(warning, StringComparer.Ordinal))
                result.Warnings.Add(warning);
        }
    }
}
