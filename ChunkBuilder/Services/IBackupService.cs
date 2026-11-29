using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

public interface IBackupService
{
    Task<IReadOnlyList<BackupInfo>> ListAsync(string worldPath, CancellationToken ct);
    Task<string> CreateBackupAsync(string worldPath, string operationId, CancellationToken ct);
    Task RestoreAsync(string backupPath, CancellationToken ct);
    Task<string> ReadOperationJsonAsync(string backupPath, CancellationToken ct);
}
