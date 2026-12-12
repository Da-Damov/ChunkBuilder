namespace ChunkBuilder;

public enum OperationType
{
    Fill,
    Export,
    Import,
    Copy,
    Cut,
    CreateWorld,
    Restore,
    Backup,
    Chest,
    Meta,
    Rename,
    Generate,
    Relight,
    Script
}

public enum PlanAction
{
    Create,
    Overwrite,
    Delete,
    Skip
}

/// <summary>
/// One file of a plan. Content is a lazily built payload (solid-run chunk bytes, raw copy, ...).
/// Delete entries have no content.
/// </summary>
public sealed record OperationFile(string RelativePath, PlanAction Action, Func<byte[]>? Content = null);

/// <summary>
/// Read-only preview of an operation (single contract for UI and CLI).
/// Building a plan never touches the disk.
/// </summary>
public sealed class OperationPlan
{
    public OperationType Type { get; init; }
    public string WorldPath { get; init; } = "";
    public string Description { get; init; } = "";
    public bool NeedsBackup { get; init; } = true;
    public int ChunkCount { get; set; }
    public ChunkSpan? Span { get; set; }
    public List<OperationFile> Files { get; } = new();

    /// <summary>
    /// Existing files that must be included in the backup snapshot but are never written or
    /// deleted by this operation (for example Sign during cut).
    /// </summary>
    public List<string> BackupAlso { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Errors { get; } = new();

    public string WorldName => WorldPaths.WorldName(WorldPath);
    public HudPoint? HudFrom => Span is { } span ? HudPoint.FromWorld(span.OriginX, span.OriginY, span.OriginZ) : null;
    public HudPoint? HudTo => Span is { } span ? HudPoint.FromWorld(span.LastX, span.LastY, span.LastZ) : null;
    public int WorldOriginX => Span?.OriginX ?? 0;
    public int WorldOriginY => Span?.OriginY ?? 0;
    public int WorldOriginZ => Span?.OriginZ ?? 0;
    public int WorldLastX => Span?.LastX ?? 0;
    public int WorldLastY => Span?.LastY ?? 0;
    public int WorldLastZ => Span?.LastZ ?? 0;
    public IReadOnlyList<string> Create => Paths(PlanAction.Create);
    public IReadOnlyList<string> Overwrite => Paths(PlanAction.Overwrite);
    public IReadOnlyList<string> Delete => Paths(PlanAction.Delete);
    public IReadOnlyList<string> Skip => Paths(PlanAction.Skip);

    public int ActionableCount => Files.Count(f => f.Action != PlanAction.Skip);

    List<string> Paths(PlanAction action)
    {
        var list = new List<string>();
        foreach (OperationFile file in Files)
        {
            if (file.Action == action)
                list.Add(file.RelativePath);
        }

        return list;
    }
}

public sealed record OperationProgress(int TotalFiles, int DoneFiles, string CurrentFile);

public sealed record OperationResult(string OpId, string Status, string BackupPath, List<string> Errors, List<string> Warnings)
{
    public int Written { get; init; }
    public int Failed { get; init; }
    public int Deleted { get; init; }
    /// <summary>Files left unwritten because the run was cancelled; 0 for every other outcome.</summary>
    public int Cancelled { get; init; }
    public List<string> NotWritten { get; init; } = new();
    public string WorldPath { get; init; } = "";
    public string OperationType { get; init; } = "";

    public bool Ok => Status is "ok" or "dry-run";
}

public sealed class OperationOptions
{
    public bool DryRun { get; init; }
    public bool ContinueOnError { get; init; } = true;
    public CancellationToken CancellationToken { get; init; }
    public IProgress<OperationProgress>? Progress { get; init; }
}
