using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>
/// Контракт будущего ChunkBuilder.Core. Реализация пока не нужна:
/// UI вызывает только этот интерфейс.
/// </summary>
public interface IWorldService
{
    Task<OperationPlan> FillAsync(string worldPath, ChunkSpan span, ushort blockId, byte data, CancellationToken ct);
    Task<OperationPlan> ExportAsync(string worldPath, ChunkSpan span, string outputFile, CancellationToken ct);
    Task<OperationPlan> ImportAsync(string worldPath, string inputFile, ChunkPoint offset, CollisionPolicy collision, CancellationToken ct);
    Task<OperationPlan> CutAsync(string worldPath, ChunkSpan span, AirLightMode light, CancellationToken ct);
    Task<OperationPlan> CopyAsync(string sourceWorldPath, string targetWorldPath, ChunkSpan span, ChunkPoint offset, CancellationToken ct);

    /// <summary>Параметры мира для last.pos при создании.</summary>
    Task<ChunkPoint> CreateWorldAsync(
        string parentDirectory,
        string name,
        WorldMode mode,
        string seed,
        ChunkPoint spawnHud,
        int airBufferChunks,
        bool killLayer,
        CancellationToken ct);
}
