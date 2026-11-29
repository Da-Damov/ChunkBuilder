using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>Операции с файлами .bsbuild.</summary>
public interface IBsBuildService
{
    Task<OperationReport> ExportAsync(string worldPath, ChunkSpan span, string outputFile, CancellationToken ct);
    Task<OperationReport> ImportAsync(string worldPath, string inputFile, ChunkPoint offset, CollisionPolicy collision, CancellationToken ct);
    Task<IReadOnlyList<string>> ListAsync(string worldPath, CancellationToken ct);
}
