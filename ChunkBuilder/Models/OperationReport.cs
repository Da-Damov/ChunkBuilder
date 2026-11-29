namespace ChunkBuilder.Models;

/// <summary>Результат выполнения операции для показа в отчёте.</summary>
public sealed record OperationReport(
    OperationPlan Plan,
    bool Success,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Warnings,
    string? BackupPath)
{
    public static OperationReport Empty(OperationPlan plan) =>
        new(plan, false, Array.Empty<string>(), Array.Empty<string>(), null);
}
