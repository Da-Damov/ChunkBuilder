using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;
using ChunkBuilder.ViewModels;
using ChunkBuilder.ViewModels.Dialogs;

namespace ChunkBuilder.Ui.Tests;

/// <summary>Подставной сервис диалогов для headless-тестов без окон.</summary>
public sealed class FakeDialogService : IDialogService
{
    public bool ConfirmResult { get; set; } = true;
    public LimitChoice? LimitResult { get; set; }
    public ScriptBackupMode? ScriptBackupResult { get; set; }
    public int ScriptBackupCalls { get; private set; }
    public int ConfirmCalls { get; private set; }
    public int LimitCalls { get; private set; }
    public List<(string Title, string Message)> Confirmations { get; } = new();
    public OperationReportUi? LastReport { get; private set; }

    public Task<LimitChoice?> ConfirmLimitAsync(long planned, long limit, CancellationToken ct)
    {
        LimitCalls++;
        return Task.FromResult(LimitResult);
    }

    public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct,
        string confirmLabel = "Продолжить", bool danger = false)
    {
        ConfirmCalls++;
        Confirmations.Add((title, message));
        return Task.FromResult(ConfirmResult);
    }

    public Task ShowReportAsync(OperationReportUi report, CancellationToken ct)
    {
        LastReport = report;
        return Task.CompletedTask;
    }

    public Task<string?> PickFolderAsync(string title, CancellationToken ct) => Task.FromResult<string?>(null);

    public Task<string?> PickFileAsync(string title, string filterPattern, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<Stream?> PickFileStreamAsync(string title, CancellationToken ct)
        => Task.FromResult<Stream?>(null);

    public Task<Stream?> PickFileStreamAsync(string title, string filterPattern, CancellationToken ct)
        => Task.FromResult<Stream?>(null);

    public Task<Stream?> SaveFileStreamAsync(string suggestedName, CancellationToken ct)
        => Task.FromResult<Stream?>(null);

    public Task<string?> ImportWorldFolderAsync(string title, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<Stream?> SaveWorldArchiveStreamAsync(string suggestedName, CancellationToken ct)
        => Task.FromResult<Stream?>(null);

    public Task<string?> CopyFolderToPickedDestinationAsync(string sourceFolder, string suggestedName,
        CancellationToken ct) => Task.FromResult<string?>(null);

    public Task<string?> PickWorldAsync(string title, IReadOnlyList<RecentWorldRow> recents, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<BsBuildConflictOptions> ConfirmCopyConflictsAsync(CopyConflictReport report,
        BsBuildConflictOptions current, CancellationToken ct) => Task.FromResult(current);

    public Task<BackupScopeChoice?> ConfirmBackupScopeAsync(string worldName, string rangeText,
        int rangeChunks, CancellationToken ct) => Task.FromResult<BackupScopeChoice?>(null);

    public Task<BackupScopeChoice?> ConfirmBackupScopeAsync(string worldName, string rangeText,
        int rangeChunks, BackupScopeSelection? selection, IReadOnlyList<RecentWorldRow>? recents,
        string? currentWorldPath, CancellationToken ct) => Task.FromResult<BackupScopeChoice?>(null);

    public Task<string?> ImportScriptsFolderAsync(string title, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<string?> PickScriptFileAsync(string title, CancellationToken ct)
        => Task.FromResult<string?>(null);

    public Task<ScriptBackupMode?> ConfirmScriptBackupAsync(long plannedChunks, int threshold,
        CancellationToken ct)
    {
        ScriptBackupCalls++;
        return Task.FromResult(ScriptBackupResult);
    }

    public string? PresetFolderResult { get; set; }
    public Stream? PresetArchiveStream { get; set; }
    public string? BuildFileResult { get; set; }
    public string? CubicFileResult { get; set; }
    public PresetConflictChoice ConflictResult { get; set; } = PresetConflictChoice.Skip;
    public int ConflictCalls { get; private set; }

    public Task<string?> ImportPresetFolderAsync(string title, CancellationToken ct)
        => Task.FromResult(PresetFolderResult);

    public Task<Stream?> PickPresetArchiveAsync(CancellationToken ct)
        => Task.FromResult(PresetArchiveStream);

    public Stream? PresetExportStream { get; set; }

    public Task<Stream?> SavePresetArchiveStreamAsync(string suggestedName, CancellationToken ct)
        => Task.FromResult(PresetExportStream);

    public Task<string?> PickBuildFileAsync(CancellationToken ct)
        => Task.FromResult(BuildFileResult);

    public Task<string?> PickCubicFileAsync(CancellationToken ct)
        => Task.FromResult(CubicFileResult);

    public Task<PresetConflictChoice> ConfirmPresetConflictAsync(string presetId, CancellationToken ct)
    {
        ConflictCalls++;
        return Task.FromResult(ConflictResult);
    }
}
