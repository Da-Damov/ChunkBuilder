namespace ChunkBuilder;

/// <summary>
/// Cross-process guard for a world folder. Lock file: data/locks/&lt;sha256(fullPath)&gt;.lock
/// holding the owner PID and the acquisition time. A stale lock (dead PID or too old) is taken over.
/// </summary>
public sealed class WorldLock : IDisposable
{
    static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    readonly string lockFile;
    bool disposed;

    WorldLock(string lockFile)
    {
        this.lockFile = lockFile;
    }

    public string LockFile => lockFile;

    public static WorldLock Acquire(DataPaths paths, string worldPath)
    {
        if (paths is null)
            throw new ArgumentNullException(nameof(paths));
        if (string.IsNullOrWhiteSpace(worldPath))
            throw new ArgumentException("Пустой путь мира.", nameof(worldPath));

        string full = NormalizeWorldPath(worldPath);
        paths.EnsureCreated();
        string hash = Sha256Hex(full);
        string file = Path.Combine(paths.LocksDir, hash + ".lock");

        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(stream);
                writer.Write("pid=");
                writer.WriteLine(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                writer.Write("utc=");
                writer.WriteLine(DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                writer.WriteLine("path=" + full);
                writer.Flush();
                stream.Flush(true);
                return new WorldLock(file);
            }
            catch (IOException) when (File.Exists(file))
            {
                if (attempt == 0 && IsStale(file))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (IOException)
                    {
                        // Someone raced us; fall through to the "busy" error.
                    }

                    continue;
                }

                throw new WorldLockedException("Мир занят другим процессом: " + full);
            }
        }

        throw new WorldLockedException("Мир занят другим процессом: " + full);
    }

    public static bool TryAcquire(DataPaths paths, string worldPath, out WorldLock? worldLock, out string error)
    {
        try
        {
            worldLock = Acquire(paths, worldPath);
            error = "";
            return true;
        }
        catch (WorldLockedException ex)
        {
            worldLock = null;
            error = ex.Message;
            return false;
        }
    }

    static bool IsStale(string file)
    {
        try
        {
            string[] lines = File.ReadAllLines(file);
            int pid = 0;
            DateTime? utc = null;
            foreach (string line in lines)
            {
                if (line.StartsWith("pid=", StringComparison.Ordinal))
                    int.TryParse(line[4..].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out pid);
                else if (line.StartsWith("utc=", StringComparison.Ordinal)
                         && DateTime.TryParse(line[4..].Trim(), System.Globalization.CultureInfo.InvariantCulture,
                             System.Globalization.DateTimeStyles.RoundtripKind, out DateTime parsed))
                    utc = parsed.ToUniversalTime();
            }

            if (utc is null || DateTime.UtcNow - utc.Value > MaxAge)
                return true;

            return pid > 0 && !IsProcessAlive(pid);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    static bool IsProcessAlive(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    static string NormalizeWorldPath(string worldPath)
    {
        string trimmed = worldPath.Trim();
        if (trimmed.Length > 1)
            trimmed = trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string full = Path.GetFullPath(trimmed);
        return OperatingSystem.IsWindows() ? full.ToLowerInvariant() : full;
    }

    static string Sha256Hex(string text)
    {
        byte[] bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));
        var builder = new System.Text.StringBuilder(bytes.Length * 2);
        foreach (byte value in bytes)
            builder.Append(value.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        try
        {
            File.Delete(lockFile);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public sealed class WorldLockedException : IOException
{
    public WorldLockedException(string message) : base(message)
    {
    }
}
