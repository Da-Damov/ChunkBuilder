using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>Выполняет уже подтверждённый план и сообщает о прогрессе.</summary>
public interface IOperationRunner
{
    Task<OperationReport> RunAsync(OperationPlan plan, IProgress<double> progress, CancellationToken ct);
}
