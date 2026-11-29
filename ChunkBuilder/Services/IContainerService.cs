using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>Заглушка для работы с .chest и Sign (реализует Core).</summary>
public interface IContainerService
{
    Task<IReadOnlyList<string>> ListChestFilesAsync(string worldPath, ChunkSpan? area, CancellationToken ct);
    Task<IReadOnlyList<string>> ListSignsAsync(string worldPath, ChunkSpan? area, CancellationToken ct);
    Task<bool> ChunkFileExistsAsync(string worldPath, ChunkPoint hudPoint, CancellationToken ct);
    Task SaveAsync(string worldPath, string kind, string payload, CancellationToken ct);
}
