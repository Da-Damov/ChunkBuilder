namespace ChunkBuilder;

/// <summary>
/// Keeps at most N backups per world, newest first. The current (just created or explicitly
/// nominated) backup is never removed, even when it is not among the newest N.
/// Every deletion is recorded in data/journal.jsonl.
/// </summary>
public sealed class BackupRotation
{
    public const string JournalType = "backup-rotation";

    readonly DataPaths paths;
    readonly BackupService backups;

    public BackupRotation(DataPaths? paths = null)
    {
        this.paths = paths ?? DataPaths.FromEnvironment();
        backups = new BackupService(this.paths);
    }

    /// <summary>Rotates backups of one world folder. Returns the deleted backup directories.</summary>
    public IReadOnlyList<string> Rotate(string worldName, int limit, string? currentBackupPath = null)
    {
        if (limit < 0)
            throw new ArgumentOutOfRangeException(nameof(limit));
        if (string.IsNullOrWhiteSpace(worldName))
            return Array.Empty<string>();

        string? protectedDir = ResolveProtected(currentBackupPath);
        List<BackupInfo> all = backups.ListBackups(worldName);
        all.Sort((a, b) =>
        {
            int byDate = b.CreatedUtc.CompareTo(a.CreatedUtc);
            return byDate != 0 ? byDate : string.CompareOrdinal(b.BackupPath, a.BackupPath);
        });

        var keep = new HashSet<string>(PathIdentity.Comparer);
        foreach (BackupInfo backup in all.Take(limit))
            keep.Add(NormalizeDir(backup.BackupPath));
        if (protectedDir != null)
            keep.Add(protectedDir);

        var deleted = new List<string>();
        var failed = new List<string>();
        foreach (BackupInfo backup in all)
        {
            string dir = NormalizeDir(backup.BackupPath);
            if (keep.Contains(dir))
                continue;
            try
            {
                if (!Directory.Exists(dir))
                    continue;
                Directory.Delete(dir, recursive: true);
                deleted.Add(dir);
            }
            catch (IOException)
            {
                failed.Add(dir);
            }
            catch (UnauthorizedAccessException)
            {
                failed.Add(dir);
            }
        }

        if (deleted.Count > 0)
        {
            Journal.Append(paths, new JournalRecord(
                "rotate-" + Guid.NewGuid().ToString("N")[..12],
                DateTime.UtcNow,
                JournalType,
                worldName,
                deleted,
                protectedDir,
                failed.Count == 0 ? "ok" : "partial"));
        }

        return deleted;
    }

    /// <summary>Convenience overload for the backup that has just been created.</summary>
    public IReadOnlyList<string> RotateAfterBackup(BackupInfo backup, int limit)
        => Rotate(backup.WorldName, limit, backup.BackupPath);

    string? ResolveProtected(string? backupPath)
    {
        if (string.IsNullOrWhiteSpace(backupPath))
            return null;

        string full = Path.GetFullPath(BlockResolver.CleanPath(backupPath));
        string dir = Directory.Exists(full) ? full : Path.GetDirectoryName(full) ?? "";
        if (dir.Length == 0 || !PathIdentity.IsUnder(paths.BackupsDir, dir))
            return null;
        return NormalizeDir(dir);
    }

    static string NormalizeDir(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
