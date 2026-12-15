namespace ChunkBuilder;

/// <summary>
/// Atomic file save: write to "&lt;name&gt;.tmpwrite" in the same folder, then move over the target.
/// The temp suffix is never .chunk or .chest, so the game cannot pick a half-written file up.
/// </summary>
public static class AtomicFile
{
    public const string TempSuffix = ".tmpwrite";

    public static void WriteAllBytes(string path, byte[] bytes)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + TempSuffix;
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    public static void WriteFrom(string path, Stream source)
        => WriteFrom(path, source, long.MaxValue);

    /// <summary>
    /// Atomic copy with a hard byte limit. Returns the number of bytes written and throws
    /// <see cref="InvalidDataException"/> as soon as the source exceeds <paramref name="maxBytes"/>
    /// (the target is never left half-written).
    /// </summary>
    public static long WriteFrom(string path, Stream source, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maxBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + TempSuffix;
        try
        {
            long written = 0;
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    written += read;
                    if (written > maxBytes)
                        throw new InvalidDataException("Источник больше лимита: "
                            + maxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " байт.");
                    stream.Write(buffer, 0, read);
                }

                stream.Flush(true);
            }

            File.Move(temp, full, overwrite: true);
            return written;
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    /// <summary>Removes stale temp files left by a crashed process. Returns the count removed.</summary>
    public static int CleanupStale(string? root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return 0;

        int removed = 0;
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(root, "*" + TempSuffix, SearchOption.AllDirectories);
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }

        foreach (string file in files)
        {
            try
            {
                File.Delete(file);
                removed++;
            }
            catch (IOException)
            {
                // Another process owns it; leave it for the next start.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return removed;
    }
}
