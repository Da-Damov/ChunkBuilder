using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>Диалоги подтверждения и отчёта.</summary>
public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, CancellationToken ct,
        string confirmLabel = "Продолжить", bool danger = false);
    Task ShowReportAsync(OperationReport report, CancellationToken ct);
    Task<string?> PickFolderAsync(string title, CancellationToken ct);
    Task<string?> PickFileAsync(string title, string filterPattern, CancellationToken ct);
}
