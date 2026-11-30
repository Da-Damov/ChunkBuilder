using System.IO.Compression;

namespace ChunkBuilder;

/// <summary>Counts for one whole-world zip transfer (bytes are uncompressed file bytes).</summary>
public sealed record WorldTransferResult(string WorldPath, int Files, long Bytes);

/// <summary>One world file as seen by whole-world enumeration; paths are world-relative with '/'.</summary>
public sealed record WorldFileInfo(string FullPath, string RelativePath, long Bytes);

/// <summary>
/// Whole-world pack/unpack through Stream. No SAF TryGetLocalPath(): Android UI copies the
/// world into a private directory with UnpackFromStream, Core works with that ordinary path,
/// then PackToStream writes the result back to a UI-provided stream. File names inside the
/// zip are world-relative with '/' separators; the .bsbuild format is not involved.
/// </summary>
public static class WorldTransfer
{
    public const int MaxEntries = BsBuildReader.MaxEntries;
    public const int MaxChunks = BsBuildReader.MaxChunks;
    public const long MaxUnpackedBytes = BsBuildWriter.MaxUnpackedBytes;

    /// <summary>
    /// Read-only enumeration of every world file with the same safety checks and limits as
    /// PackToStream. Used by whole-world backups so UI never enumerates the world itself.
    /// </summary>
    public static IReadOnlyList<WorldFileInfo> ListFiles(string worldRoot, CancellationToken ct = default)
    {
        string root = WorldPaths.NormalizeWorld(worldRoot);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("Папка мира не найдена: " + root);

        var files = new List<WorldFileInfo>();
        long total = 0;
        int chunkCount = 0;
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                continue;
            if (file.EndsWith(AtomicFile.TempSuffix, StringComparison.Ordinal))
                continue;

            string full = Path.GetFullPath(file);
            string? relative = WorldPaths.NormalizeRelative(Path.GetRelativePath(root, full));
            if (relative == null || !IsUnderRoot(root, full))
                throw new InvalidOperationException("Файл вне корня мира: " + file);

            long length = new FileInfo(full).Length;
            if (length > MaxUnpackedBytes - total)
                throw new InvalidOperationException("Мир слишком большой для переноса: максимум "
                                                    + MaxUnpackedBytes + " байт.");
            total += length;
            if (relative.EndsWith(".chunk", StringComparison.OrdinalIgnoreCase))
                chunkCount++;
            files.Add(new WorldFileInfo(full, relative, length));
        }

        if (files.Count > MaxEntries || chunkCount > MaxChunks)
            throw new InvalidOperationException("Слишком много файлов или чанков в мире: "
                                                + files.Count + "/" + chunkCount + ".");

        files.Sort((a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
        return files;
    }

    /// <summary>Reads a world folder into a zip stream. The caller owns the stream.</summary>
    public static WorldTransferResult PackToStream(string worldRoot, Stream destination,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (destination is null)
            throw new ArgumentNullException(nameof(destination));
        if (!destination.CanWrite)
            throw new ArgumentException("Поток недоступен для записи.", nameof(destination));

        IReadOnlyList<WorldFileInfo> files = ListFiles(worldRoot, ct);
        progress?.Report(new OperationProgress(files.Count, 0, ""));

        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        int done = 0;
        foreach (WorldFileInfo file in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new OperationProgress(files.Count, done, file.RelativePath));

            ZipArchiveEntry entry = zip.CreateEntry(file.RelativePath, CompressionLevel.Optimal);
            using Stream input = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using Stream output = entry.Open();
            input.CopyTo(output);
            done++;
        }

        progress?.Report(new OperationProgress(files.Count, done, ""));
        return new WorldTransferResult(WorldPaths.NormalizeWorld(worldRoot), done,
            files.Sum(f => f.Bytes));
    }

    /// <summary>
    /// Validates every zip path and size before writing anything, then extracts the world into
    /// destinationRoot. An existing non-empty folder is rejected unless overwrite is requested.
    /// </summary>
    public static WorldTransferResult UnpackFromStream(Stream source, string destinationRoot,
        bool overwrite = false, IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (source is null)
            throw new ArgumentNullException(nameof(source));
        if (!source.CanRead)
            throw new ArgumentException("Поток недоступен для чтения.", nameof(source));

        string root = WorldPaths.NormalizeWorld(destinationRoot);
        using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > MaxEntries)
            throw new InvalidOperationException("Слишком много записей в архиве: " + zip.Entries.Count + ".");

        var entries = new List<(ZipArchiveEntry Entry, string Relative, string Target)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        int chunkCount = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.FullName.EndsWith('/') || string.IsNullOrWhiteSpace(entry.Name))
                continue;

            string? relative = WorldPaths.NormalizeRelative(entry.FullName);
            if (relative == null || !seen.Add(relative))
                throw new InvalidOperationException("Небезопасный или повторяющийся путь в архиве: "
                                                    + entry.FullName);
            if (entry.Length < 0 || entry.Length > MaxUnpackedBytes - total)
                throw new InvalidOperationException("Архив мира слишком большой: максимум "
                                                    + MaxUnpackedBytes + " байт.");
            total += entry.Length;

            string target = Path.GetFullPath(WorldPaths.ToLocal(root, relative));
            if (!IsUnderRoot(root, target))
                throw new InvalidOperationException("Путь архива выходит за пределы мира: " + entry.FullName);
            if (relative.EndsWith(".chunk", StringComparison.OrdinalIgnoreCase))
                chunkCount++;
            entries.Add((entry, relative, target));
        }

        if (chunkCount > MaxChunks)
            throw new InvalidOperationException("Слишком много чанков в архиве: " + chunkCount + ".");

        Directory.CreateDirectory(root);
        if (!overwrite && Directory.EnumerateFileSystemEntries(root).Any())
            throw new InvalidOperationException("Папка назначения не пуста: " + root);

        progress?.Report(new OperationProgress(entries.Count, 0, ""));
        int done = 0;
        foreach ((ZipArchiveEntry entry, string relative, string target) in entries)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new OperationProgress(entries.Count, done, relative));

            ChunkFiles.PrepareWrite(root, relative);
            using Stream input = entry.Open();
            AtomicFile.WriteFrom(target, input);
            done++;
        }

        progress?.Report(new OperationProgress(entries.Count, done, ""));
        return new WorldTransferResult(root, done, total);
    }

    static bool IsUnderRoot(string root, string full)
    {
        string prefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
               || string.Equals(full, root, StringComparison.OrdinalIgnoreCase);
    }
}
