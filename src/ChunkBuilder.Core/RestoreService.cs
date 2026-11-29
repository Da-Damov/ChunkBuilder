using System.IO.Compression;

namespace ChunkBuilder;

/// <summary>Read-only preview of a restore: which snapshot files return, which created files vanish.</summary>
public sealed class RestorePlan
{
    public string BackupDir { get; init; } = "";
    public string SnapshotPath { get; set; } = "";
    public string OpId { get; set; } = "";
    public string WorldName { get; set; } = "";
    public string WorldPath { get; set; } = "";
    public List<string> Restore { get; } = new();
    public List<string> Delete { get; } = new();
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();

    public bool Ok => Errors.Count == 0;
}

public sealed record RestoreResult(
    string OpId,
    string Status,
    string WorldPath,
    string FreshBackupPath,
    int Restored,
    int Deleted,
    List<string> Errors,
    List<string> Warnings);

/// <summary>
/// Restore order: fresh backup of the files about to be touched → restore snapshot bytes →
/// delete the files the original operation created → report + journal.
/// </summary>
public sealed class RestoreService
{
    const int MaxEntries = 65536;
    const long MaxUncompressed = 512L * 1024 * 1024;

    readonly DataPaths paths;

    public RestoreService(DataPaths? paths = null)
    {
        this.paths = paths ?? DataPaths.FromEnvironment();
    }

    public RestorePlan BuildPlan(string backupPath)
    {
        var plan = new RestorePlan
        {
            BackupDir = BackupService.ResolveBackupDir(backupPath)
        };

        string snapshot = Path.Combine(plan.BackupDir, "snapshot.zip");
        if (!File.Exists(snapshot) && File.Exists(backupPath))
            snapshot = Path.GetFullPath(backupPath);
        if (!File.Exists(snapshot))
        {
            plan.Errors.Add("Не найден snapshot.zip: " + snapshot);
            return plan;
        }

        var metadataPath = Path.Combine(plan.BackupDir, "operation.json");
        OperationMetadata? metadata = File.Exists(metadataPath)
            ? new BackupService(paths).ReadOperationMetadata(plan.BackupDir)
            : null;
        if (metadata == null)
        {
            plan.Errors.Add("Не найден или повреждён operation.json в " + plan.BackupDir);
            return plan;
        }

        if (string.IsNullOrWhiteSpace(metadata.WorldPath))
        {
            plan.Errors.Add("В operation.json не указан путь мира, восстановление невозможно.");
            return plan;
        }

        plan.WorldPath = metadata.WorldPath;
        plan.WorldName = metadata.WorldName;
        plan.OpId = metadata.OpId;
        plan.SnapshotPath = snapshot;

        try
        {
            using ZipArchive archive = ZipFile.OpenRead(snapshot);
            if (archive.Entries.Count > MaxEntries)
            {
                plan.Errors.Add("В снапшоте слишком много записей: " + archive.Entries.Count + ".");
                return plan;
            }

            long total = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string? safe = WorldPaths.NormalizeRelative(entry.FullName);
                if (safe == null)
                {
                    plan.Errors.Add("Небезопасный путь в снапшоте: " + entry.FullName);
                    continue;
                }

                total += entry.Length;
                if (total > MaxUncompressed)
                {
                    plan.Errors.Add("Снапшот больше лимита 512 МБ.");
                    return plan;
                }

                if (seen.Add(safe))
                    plan.Restore.Add(safe);
            }
        }
        catch (InvalidDataException)
        {
            plan.Errors.Add("snapshot.zip повреждён: " + snapshot);
            return plan;
        }
        catch (IOException ex)
        {
            plan.Errors.Add(ex.Message);
            return plan;
        }

        foreach (string relative in metadata.Create)
        {
            string? safe = WorldPaths.NormalizeRelative(relative);
            if (safe != null && !plan.Delete.Contains(safe))
                plan.Delete.Add(safe);
        }

        if (!Directory.Exists(plan.WorldPath))
            plan.Errors.Add("Папка мира не найдена: " + plan.WorldPath);

        return plan;
    }

    public RestoreResult Restore(string backupPath, OperationOptions? options = null)
        => Restore(BuildPlan(backupPath), options);

    public RestoreResult Restore(RestorePlan plan, OperationOptions? options = null)
    {
        options ??= new OperationOptions();
        string opId = "op-" + Guid.NewGuid().ToString("N")[..12];
        var errors = new List<string>(plan.Errors);
        var warnings = new List<string>(plan.Warnings);

        if (!plan.Ok)
            return new RestoreResult(opId, "error", plan.WorldPath, "", 0, 0, errors, warnings);

        if (options.DryRun)
            return new RestoreResult(opId, "dry-run", plan.WorldPath, "", 0, 0, errors, warnings);

        AtomicFile.CleanupStale(plan.WorldPath);
        var backupService = new BackupService(paths);
        string freshBackup = "";
        int restored = 0;
        int deleted = 0;
        string status = "ok";

        WorldLock? worldLock = null;
        try
        {
            try
            {
                worldLock = WorldLock.Acquire(paths, plan.WorldPath);
            }
            catch (WorldLockedException ex)
            {
                errors.Add(ex.Message);
                return new RestoreResult(opId, "error", plan.WorldPath, "", 0, 0, errors, warnings);
            }

            BackupInfo fresh = backupService.CreateBackup(
                plan.WorldPath,
                opId,
                "restore",
                Array.Empty<string>(),
                plan.Restore,
                plan.Delete,
                new Dictionary<string, string>
                {
                    ["sourceOpId"] = plan.OpId,
                    ["sourceBackup"] = plan.BackupDir
                });
            freshBackup = fresh.BackupPath;

            Dictionary<string, ZipArchiveEntry> entries;
            using (ZipArchive archive = ZipFile.OpenRead(plan.SnapshotPath))
            {
                entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string? safe = WorldPaths.NormalizeRelative(entry.FullName);
                    if (safe != null)
                        entries[safe] = entry;
                }

                int total = plan.Restore.Count + plan.Delete.Count;
                int done = 0;
                bool cancelled = false;

                foreach (string relative in plan.Restore)
                {
                    if (options.CancellationToken.IsCancellationRequested)
                    {
                        cancelled = true;
                        break;
                    }

                    Report(options, done, total, relative);
                    if (!entries.TryGetValue(relative, out ZipArchiveEntry? entry))
                    {
                        errors.Add(relative + ": запись пропала из снапшота.");
                        done++;
                        continue;
                    }

                    try
                    {
                        ChunkFiles.PrepareWrite(plan.WorldPath, relative);
                        using Stream source = entry.Open();
                        AtomicFile.WriteFrom(WorldPaths.ToLocal(plan.WorldPath, relative), source);
                        restored++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        errors.Add(relative + ": " + ex.Message);
                    }

                    done++;
                }

                if (!cancelled)
                {
                    foreach (string relative in plan.Delete)
                    {
                        if (options.CancellationToken.IsCancellationRequested)
                        {
                            cancelled = true;
                            break;
                        }

                        Report(options, done, total, relative);
                        string target = WorldPaths.ToLocal(plan.WorldPath, relative);
                        try
                        {
                            if (File.Exists(target))
                            {
                                File.Delete(target);
                                deleted++;
                                WorldPaths.RemoveEmptyParents(plan.WorldPath, relative);
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            errors.Add(relative + ": " + ex.Message);
                        }

                        done++;
                    }
                }

                if (cancelled)
                    status = "cancelled";
                else if (errors.Count > plan.Errors.Count)
                    status = "partial";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status = "error";
            errors.Add(ex.Message);
        }
        finally
        {
            worldLock?.Dispose();
        }

        if (!string.IsNullOrEmpty(freshBackup))
        {
            try
            {
                backupService.UpdateResult(freshBackup, status, restored, errors.Count, 0, errors, warnings);
            }
            catch (IOException)
            {
            }
        }

        var files = plan.Restore.Concat(plan.Delete).ToList();
        Journal.Append(paths, new JournalRecord(
            opId,
            DateTime.UtcNow,
            "restore",
            plan.WorldName,
            files,
            string.IsNullOrEmpty(freshBackup) ? plan.BackupDir : freshBackup,
            status));

        return new RestoreResult(opId, status, plan.WorldPath, freshBackup, restored, deleted, errors, warnings);
    }

    static void Report(OperationOptions options, int done, int total, string file)
        => options.Progress?.Report(new OperationProgress(total, done, file));
}
