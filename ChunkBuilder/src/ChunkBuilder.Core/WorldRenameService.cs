namespace ChunkBuilder;

/// <summary>
/// Read-only preview of a folder rename. The world name is the folder name; no other copy of the
/// name is edited. Files are listed for the backup snapshot; building the plan writes nothing.
/// </summary>
public sealed record WorldRenamePlan(
    string OldPath,
    string NewPath,
    string OldName,
    string NewName,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>Outcome of a confirmed rename.</summary>
public sealed record WorldRenameResult(
    string OpId,
    string Status,
    string OldPath,
    string NewPath,
    string BackupPath,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool Ok => Status is "ok" or "dry-run";
}

/// <summary>
/// Core contract for the UI world-name editor: plan → backup → Directory.Move → journal.
/// The whole world is snapshotted before the move; a rejected or cancelled plan changes nothing.
/// Recent worlds and LastWorld are updated only when the corresponding services are supplied.
/// </summary>
public sealed class WorldRenameService
{
    readonly DataPaths paths;
    readonly RecentWorldsService? recent;
    readonly SettingsService? settings;
    readonly BackupService backups;

    public WorldRenameService(DataPaths? paths = null, RecentWorldsService? recent = null,
        SettingsService? settings = null)
    {
        this.paths = paths ?? DataPaths.FromEnvironment();
        this.recent = recent;
        this.settings = settings;
        backups = new BackupService(this.paths);
    }

    public WorldRenamePlan BuildPlan(string worldPath, string newName)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var files = new List<string>();

        if (string.IsNullOrWhiteSpace(worldPath))
            errors.Add("Пустой путь мира.");
        if (string.IsNullOrWhiteSpace(newName))
            errors.Add("Новое имя мира не может быть пустым.");

        if (errors.Count > 0)
            return new WorldRenamePlan("", "", "", "", files, warnings, errors);

        string oldPath = WorldPaths.NormalizeWorld(worldPath);
        string oldName = WorldPaths.WorldName(oldPath);
        string name = newName.Trim();
        string newPath = "";
        StringComparison comparison = NameComparison();

        if (!Directory.Exists(oldPath))
            errors.Add("Папка мира не найдена: " + oldPath);
        bool validName = name.Length > 0 && name is not ("." or "..")
                         && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                         && !name.Contains('/') && !name.Contains('\\');
        if (!validName)
            errors.Add("Имя мира не должно содержать разделители пути и недопустимые символы: " + name);

        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(oldPath));
        if (string.IsNullOrEmpty(parent))
        {
            errors.Add("Не удалось определить родительскую папку мира.");
        }
        else if (validName)
        {
            newPath = Path.GetFullPath(Path.Combine(parent, name));
            if (string.Equals(name, oldName, comparison) || string.Equals(newPath, oldPath, comparison))
                errors.Add("Имя мира не изменилось: " + oldName);
            else if (Directory.Exists(newPath) || File.Exists(newPath))
                errors.Add("Папка с таким именем уже существует: " + newPath);
        }

        if (Directory.Exists(oldPath))
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(oldPath, "*", SearchOption.AllDirectories))
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0
                        || file.EndsWith(AtomicFile.TempSuffix, StringComparison.Ordinal))
                        continue;
                    string? relative = WorldPaths.NormalizeRelative(Path.GetRelativePath(oldPath, file));
                    if (relative == null)
                        throw new InvalidOperationException("Файл вне корня мира: " + file);
                    files.Add(relative);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                errors.Add("Не удалось перечислить файлы мира: " + ex.Message);
            }
        }

        files.Sort(StringComparer.Ordinal);
        return new WorldRenamePlan(oldPath, newPath, oldName, name, files, warnings, errors);
    }

    public WorldRenameResult Rename(WorldRenamePlan plan, CancellationToken ct = default,
        IProgress<OperationProgress>? progress = null, bool dryRun = false)
    {
        if (plan is null)
            throw new ArgumentNullException(nameof(plan));

        string opId = "op-" + Guid.NewGuid().ToString("N")[..12];
        var errors = new List<string>(plan.Errors);
        var warnings = new List<string>(plan.Warnings);

        if (!plan.Ok)
            return Finish(opId, "error", "", errors, warnings, plan);

        progress?.Report(new OperationProgress(2, 0, plan.OldName));
        if (dryRun)
            return Finish(opId, "dry-run", "", errors, warnings, plan);

        if (ct.IsCancellationRequested)
            return Finish(opId, "cancelled", "", errors, warnings, plan);

        AtomicFile.CleanupStale(plan.OldPath);
        WorldLock? worldLock = null;
        string backupPath = "";
        string status = "ok";
        bool locked = false;
        try
        {
            try
            {
                worldLock = WorldLock.Acquire(paths, plan.OldPath);
            }
            catch (WorldLockedException ex)
            {
                locked = true;
                errors.Add(ex.Message);
            }

            if (locked)
            {
                status = "error";
            }
            else if (!ct.IsCancellationRequested)
            {
                backupPath = backups.CreateBackup(plan.OldPath, opId, "rename",
                    Array.Empty<string>(), plan.Files, Array.Empty<string>(),
                    new Dictionary<string, string>
                    {
                        ["oldName"] = plan.OldName,
                        ["newName"] = plan.NewName,
                        ["oldPath"] = plan.OldPath,
                        ["newPath"] = plan.NewPath
                    }).BackupPath;
                progress?.Report(new OperationProgress(2, 1, plan.OldName));

                if (ct.IsCancellationRequested)
                {
                    status = "cancelled";
                    errors.Add("Переименование отменено после создания бэкапа.");
                }
                else
                {
                    Directory.Move(plan.OldPath, plan.NewPath);
                    recent?.Remove(plan.OldPath);
                    recent?.Add(plan.NewPath);
                    if (settings != null
                        && string.Equals(settings.GetCurrent().LastWorld, plan.OldPath, NameComparison()))
                        settings.Update(s => s.LastWorld = plan.NewPath);
                    progress?.Report(new OperationProgress(2, 2, plan.NewName));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            status = "error";
            errors.Add("Не удалось переименовать мир: " + ex.Message);
        }
        finally
        {
            worldLock?.Dispose();
        }

        WorldRenameResult result = Finish(opId, status, backupPath, errors, warnings, plan);
        if (!string.IsNullOrEmpty(backupPath))
        {
            try
            {
                backups.UpdateResult(backupPath, result.Status, status == "ok" ? 1 : 0,
                    status == "ok" ? 0 : 1, 0, result.Errors, result.Warnings);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        try
        {
            Journal.Append(paths, new JournalRecord(opId, DateTime.UtcNow, "rename",
                status == "ok" ? plan.NewPath : plan.OldPath,
                plan.Files.ToList(), string.IsNullOrEmpty(backupPath) ? null : backupPath, result.Status));
        }
        catch (IOException ex)
        {
            result = result with { Warnings = result.Warnings.Append("Журнал не записан: " + ex.Message).ToList() };
        }
        catch (UnauthorizedAccessException ex)
        {
            result = result with { Warnings = result.Warnings.Append("Журнал не записан: " + ex.Message).ToList() };
        }

        return result;
    }

    WorldRenameResult Finish(string opId, string status, string backupPath,
        IReadOnlyList<string> errors, IReadOnlyList<string> warnings, WorldRenamePlan plan)
        => new(opId, status, plan.OldPath, status is "ok" or "dry-run" ? plan.NewPath : plan.OldPath,
            backupPath, errors, warnings);

    static StringComparison NameComparison()
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
