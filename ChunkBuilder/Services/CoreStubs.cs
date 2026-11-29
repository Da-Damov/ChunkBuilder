using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>
/// Временные реализации контрактов Core. Ничего не пишут на диск и не parse-ят чанки.
/// После подключения ChunkBuilder.Core этот файл удаляется.
/// </summary>
public sealed class StubWorldService : IWorldService
{
    public Task<OperationPlan> FillAsync(string worldPath, ChunkSpan span, ushort blockId, byte data, CancellationToken ct) =>
        Result(OperationKind.Fill, worldPath, span, $"Заполнение блоком {blockId}, data {data}");

    public Task<OperationPlan> ExportAsync(string worldPath, ChunkSpan span, string outputFile, CancellationToken ct) =>
        Result(OperationKind.Export, worldPath, span, "Экспорт в " + (outputFile.Length == 0 ? "—" : outputFile));

    public Task<OperationPlan> ImportAsync(string worldPath, string inputFile, ChunkPoint offset, CollisionPolicy collision, CancellationToken ct) =>
        Result(OperationKind.Import, worldPath, default, $"Импорт {inputFile} со смещением {offset}, политика {collision}");

    public Task<OperationPlan> CutAsync(string worldPath, ChunkSpan span, AirLightMode light, CancellationToken ct) =>
        Result(OperationKind.Cut, worldPath, span, "Вырезание, освещение: " + light);

    public Task<OperationPlan> CopyAsync(string sourceWorldPath, string targetWorldPath, ChunkSpan span, ChunkPoint offset, CancellationToken ct) =>
        Result(OperationKind.Copy, sourceWorldPath, span, $"Копирование в {targetWorldPath}, смещение {offset}");

    public Task<ChunkPoint> CreateWorldAsync(string parentDirectory, string name, WorldMode mode, string seed,
        ChunkPoint spawnHud, int airBufferChunks, bool killLayer, CancellationToken ct) =>
        // HUD (X, Y, Z) -> мир (X, Z, Y): вторая координата — глубина, третья — высота.
        Task.FromResult(new ChunkPoint(spawnHud.X, spawnHud.Z, spawnHud.Y));

    private static Task<OperationPlan> Result(OperationKind kind, string world, ChunkSpan span, string text) =>
        Task.FromResult(OperationPlan.Empty with
        {
            Kind = kind,
            WorldPath = world,
            Span = span,
            ChunkCount = (int)Math.Min(int.MaxValue, span.Count),
            Description = text + " [заглушка Core]"
        });
}

public sealed class StubBackupService : IBackupService
{
    public Task<IReadOnlyList<BackupInfo>> ListAsync(string worldPath, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BackupInfo>>(Array.Empty<BackupInfo>());

    public Task<string> CreateBackupAsync(string worldPath, string operationId, CancellationToken ct) =>
        Task.FromResult(string.Empty);

    public Task RestoreAsync(string backupPath, CancellationToken ct) => Task.CompletedTask;

    public Task<string> ReadOperationJsonAsync(string backupPath, CancellationToken ct) =>
        Task.FromResult("// operation.json появится после реализации Core.");
}

public sealed class StubBsBuildService : IBsBuildService
{
    public Task<OperationReport> ExportAsync(string worldPath, ChunkSpan span, string outputFile, CancellationToken ct) =>
        Task.FromResult(OperationReport.Empty(OperationPlan.Empty with { Kind = OperationKind.Export }));

    public Task<OperationReport> ImportAsync(string worldPath, string inputFile, ChunkPoint offset,
        CollisionPolicy collision, CancellationToken ct) =>
        Task.FromResult(OperationReport.Empty(OperationPlan.Empty with { Kind = OperationKind.Import }));

    public Task<IReadOnlyList<string>> ListAsync(string worldPath, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
}

public sealed class StubOperationRunner : IOperationRunner
{
    public Task<OperationReport> RunAsync(OperationPlan plan, IProgress<double> progress, CancellationToken ct)
    {
        progress.Report(100);
        return Task.FromResult(new OperationReport(
            plan,
            true,
            Array.Empty<string>(),
            new[] { "Заглушка Core: реальная запись чанков ещё не реализована." },
            null));
    }
}

public sealed class StubDialogService : IDialogService
{
    public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct,
        string confirmLabel = "Продолжить", bool danger = false) => Task.FromResult(true);
    public Task ShowReportAsync(OperationReport report, CancellationToken ct) => Task.CompletedTask;
    public Task<string?> PickFolderAsync(string title, CancellationToken ct) => Task.FromResult<string?>(null);
    public Task<string?> PickFileAsync(string title, string filterPattern, CancellationToken ct) => Task.FromResult<string?>(null);
}

public sealed class StubContainerService : IContainerService
{
    public Task<IReadOnlyList<string>> ListChestFilesAsync(string worldPath, ChunkSpan? area, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

    public Task<IReadOnlyList<string>> ListSignsAsync(string worldPath, ChunkSpan? area, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

    public Task<bool> ChunkFileExistsAsync(string worldPath, ChunkPoint hudPoint, CancellationToken ct) =>
        Task.FromResult(false);

    public Task SaveAsync(string worldPath, string kind, string payload, CancellationToken ct) => Task.CompletedTask;
}
