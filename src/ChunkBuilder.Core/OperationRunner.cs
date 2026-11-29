namespace ChunkBuilder;

/// <summary>
/// Executes a confirmed plan: plan (already built) → backup → execute.
/// Progress, cancellation (checked before every file), continue-on-error and dry-run.
/// Dry-run never acquires the lock, writes a backup, the journal or any file.
/// A cancelled run never rolls back what is already written.
/// </summary>
public sealed class OperationRunner
{
    readonly DataPaths paths;

    public event Action<OperationProgress>? ProgressChanged;
    public event Action<OperationResult>? OperationCompleted;

    public OperationRunner(DataPaths? paths = null)
    {
        this.paths = paths ?? DataPaths.FromEnvironment();
    }

    public DataPaths DataPaths => paths;

    public OperationResult Run(OperationPlan plan, OperationOptions? options = null)
    {
        if (plan is null)
            throw new ArgumentNullException(nameof(plan));
        options ??= new OperationOptions();

        string opId = "op-" + Guid.NewGuid().ToString("N")[..12];
        string type = plan.Type.ToString().ToLowerInvariant();
        var errors = new List<string>();
        var notWritten = new List<string>();
        string backupPath = "";

        if (options.DryRun)
        {
            var dry = Compose(opId, "dry-run", "", plan, 0, 0, 0, 0, errors, notWritten);
            ReportProgress(options, 0, plan.ActionableCount, "");
            OperationCompleted?.Invoke(dry);
            return dry;
        }

        if (!Directory.Exists(plan.WorldPath))
        {
            errors.Add("Папка мира не найдена: " + plan.WorldPath);
            notWritten.AddRange(plan.Files.Where(f => f.Action != PlanAction.Skip).Select(f => f.RelativePath));
            var missing = Compose(opId, "error", "", plan, 0, 0, 0, notWritten.Count, errors, notWritten);
            OperationCompleted?.Invoke(missing);
            return missing;
        }

        AtomicFile.CleanupStale(plan.WorldPath);

        int written = 0;
        int failed = 0;
        int deleted = 0;
        bool cancelled = false;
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
                notWritten.AddRange(plan.Files.Where(f => f.Action != PlanAction.Skip).Select(f => f.RelativePath));
                var locked = Compose(opId, "error", "", plan, 0, 0, 0, notWritten.Count, errors, notWritten);
                Journal.Append(paths, BuildJournal(opId, type, plan, locked, ""));
                OperationCompleted?.Invoke(locked);
                return locked;
            }

            // Backup first: zip every existing file we are about to overwrite or delete.
            if (plan.NeedsBackup)
            {
                var existing = new List<string>();
                foreach (string relative in plan.Overwrite.Concat(plan.Delete).Concat(plan.BackupAlso))
                {
                    string? safe = WorldPaths.NormalizeRelative(relative);
                    if (safe == null)
                        continue;
                    if (File.Exists(WorldPaths.ToLocal(plan.WorldPath, safe)))
                        existing.Add(safe);
                }

                if (existing.Count > 0)
                {
                    BackupInfo backup = new BackupService(paths).CreateBackup(
                        plan.WorldPath,
                        opId,
                        type,
                        plan.Create,
                        plan.Overwrite,
                        plan.Delete,
                        new Dictionary<string, string>
                        {
                            ["description"] = plan.Description,
                            ["chunkCount"] = plan.ChunkCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        },
                        plan.BackupAlso);
                    backupPath = backup.BackupPath;
                }
            }

            List<OperationFile> actions = plan.Files.Where(f => f.Action != PlanAction.Skip).ToList();
            int total = actions.Count;
            int done = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                OperationFile file = actions[i];

                if (options.CancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    for (int j = i; j < actions.Count; j++)
                        notWritten.Add(actions[j].RelativePath);
                    break;
                }

                ReportProgress(options, done, total, file.RelativePath);

                if (options.CancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    for (int j = i; j < actions.Count; j++)
                        notWritten.Add(actions[j].RelativePath);
                    break;
                }

                string? safe = WorldPaths.NormalizeRelative(file.RelativePath);
                if (safe == null)
                {
                    failed++;
                    errors.Add(file.RelativePath + ": недопустимый относительный путь.");
                    done++;
                    if (!options.ContinueOnError)
                    {
                        status = "error";
                        for (int j = i + 1; j < actions.Count; j++)
                            notWritten.Add(actions[j].RelativePath);
                        break;
                    }

                    continue;
                }

                string target = WorldPaths.ToLocal(plan.WorldPath, safe);
                try
                {
                    if (file.Action == PlanAction.Delete)
                    {
                        if (File.Exists(target))
                        {
                            File.Delete(target);
                            deleted++;
                            WorldPaths.RemoveEmptyParents(plan.WorldPath, safe);
                        }
                    }
                    else
                    {
                        Func<byte[]>? content = file.Content;
                        if (content == null)
                            throw new InvalidOperationException("Нет содержимого для записи.");

                        ChunkFiles.PrepareWrite(plan.WorldPath, safe);
                        AtomicFile.WriteAllBytes(target, content());
                        written++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    failed++;
                    errors.Add(file.RelativePath + ": " + ex.Message);
                    done++;
                    if (!options.ContinueOnError)
                    {
                        status = "error";
                        for (int j = i + 1; j < actions.Count; j++)
                            notWritten.Add(actions[j].RelativePath);
                        break;
                    }

                    continue;
                }

                done++;
            }

            if (cancelled)
                status = "cancelled";
            else if (failed > 0)
                status = options.ContinueOnError ? "partial" : "error";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status = "error";
            errors.Add(ex.Message);
            notWritten.AddRange(plan.Files.Where(f => f.Action != PlanAction.Skip).Select(f => f.RelativePath));
        }
        finally
        {
            worldLock?.Dispose();
        }

        var result = Compose(opId, status, backupPath, plan, written, failed, deleted, notWritten.Count, errors, notWritten);

        if (!string.IsNullOrEmpty(backupPath))
        {
            try
            {
                new BackupService(paths).UpdateResult(backupPath, result);
            }
            catch (IOException)
            {
            }
        }

        Journal.Append(paths, BuildJournal(opId, type, plan, result, backupPath));
        OperationCompleted?.Invoke(result);
        return result;
    }

    void ReportProgress(OperationOptions options, int done, int total, string file)
    {
        var progress = new OperationProgress(total, done, file);
        ProgressChanged?.Invoke(progress);
        options.Progress?.Report(progress);
    }

    static JournalRecord BuildJournal(string opId, string type, OperationPlan plan, OperationResult result, string backupPath)
        => new(
            opId,
            DateTime.UtcNow,
            type,
            plan.WorldName,
            plan.Files.Where(f => f.Action != PlanAction.Skip).Select(f => f.RelativePath).ToList(),
            string.IsNullOrEmpty(backupPath) ? null : backupPath,
            result.Status);

    static OperationResult Compose(string opId, string status, string backupPath, OperationPlan plan,
        int written, int failed, int deleted, int cancelled, List<string> errors, List<string> notWritten)
        => new(opId, status, backupPath, errors, new List<string>(plan.Warnings))
        {
            Written = written,
            Failed = failed,
            Deleted = deleted,
            Cancelled = cancelled,
            NotWritten = new List<string>(notWritten),
            WorldPath = plan.WorldPath,
            OperationType = plan.Type.ToString().ToLowerInvariant()
        };
}
