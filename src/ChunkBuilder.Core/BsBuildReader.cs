using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace ChunkBuilder;

/// <summary>One validated file inside a .bsbuild archive.</summary>
public sealed class BsBuildArchiveFile
{
    public string Path { get; init; } = "";
    public byte[] Bytes { get; init; } = Array.Empty<byte>();
    public string Kind { get; init; } = "";
    public string? Format { get; init; }
}

/// <summary>In-memory archive after full validation. Nothing from it has been written anywhere.</summary>
public sealed class BsBuildArchive
{
    public string SourcePath { get; init; } = "";
    public BsBuildManifest Manifest { get; init; } = new();
    public List<BsBuildArchiveFile> Files { get; } = new();

    public IReadOnlyDictionary<string, byte[]> Bytes { get; init; }
        = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    public List<string> Warnings { get; init; } = new();

    public int ChunkCount => Files.Count(f => f.Kind == "chunk");
    public int ChestCount => Files.Count(f => f.Kind == "chest");
    public bool HasSign => Files.Any(f => f.Kind == "sign");
    public bool HasSignsJson => Files.Any(f => f.Kind == "signs");
}

public sealed class BsBuildReadResult
{
    public string SourcePath { get; init; } = "";
    public BsBuildArchive? Archive { get; set; }
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool Ok => Errors.Count == 0 && Archive != null;
}

/// <summary>
/// Reads and validates a .bsbuild completely before the caller is allowed to plan any write:
/// version, kind, safe relative paths, no symlinks, entry/size limits, sha256 of every file,
/// manifest cross-checks and chunk run sizes. A failure rejects the whole archive.
/// </summary>
public static class BsBuildReader
{
    public const int MaxChunks = 8192;
    public const int MaxEntries = 65536;
    public const long MaxUnpackedBytes = BsBuildWriter.MaxUnpackedBytes;

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static BsBuildReadResult Read(string path)
    {
        var result = new BsBuildReadResult { SourcePath = path };
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            result.Errors.Add("Архив не найден: " + path);
            return result;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Read(stream, path);
        }
        catch (IOException ex)
        {
            result.Errors.Add(ex.Message);
            return result;
        }
        catch (UnauthorizedAccessException ex)
        {
            result.Errors.Add(ex.Message);
            return result;
        }
    }

    /// <summary>Stream overload for Android SAF / network streams.</summary>
    public static BsBuildReadResult Read(Stream stream, string sourcePath = "")
        => Read(stream, sourcePath, MaxUnpackedBytes);

    /// <summary>
    /// Same reader with an explicit unpacked-size limit. Production always uses
    /// <see cref="MaxUnpackedBytes"/>; the overload exists so tests can exercise the limit
    /// without building a 512 MB archive.
    /// </summary>
    internal static BsBuildReadResult Read(Stream stream, string sourcePath, long maxUnpackedBytes)
    {
        var result = new BsBuildReadResult { SourcePath = sourcePath };
        if (stream == null || !stream.CanRead)
        {
            result.Errors.Add("Поток архива недоступен для чтения.");
            return result;
        }

        if (maxUnpackedBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxUnpackedBytes));

        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count > MaxEntries)
            {
                result.Errors.Add("Слишком много записей в архиве: " + archive.Entries.Count + ", максимум " + MaxEntries + ".");
                return result;
            }

            long total = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string name = entry.FullName;
                if (!IsSafeArchivePath(name))
                {
                    result.Errors.Add("Небезопасный путь в архиве: " + name);
                    continue;
                }

                if (IsSymlink(entry))
                {
                    result.Errors.Add("Символическая ссылка в архиве запрещена: " + name);
                    continue;
                }

                using Stream source = entry.Open();
                using var memory = new MemoryStream();
                source.CopyTo(memory);
                byte[] content = memory.ToArray();

                // Count the actual bytes once. entry.Length duplicates this value and used to
                // make the limit twice as strict as advertised.
                total += content.Length;
                if (total > maxUnpackedBytes)
                {
                    result.Errors.Add("Архив больше лимита " + maxUnpackedBytes + " байт.");
                    return result;
                }

                if (!bytes.TryAdd(name, content))
                    result.Errors.Add("Повторяющийся путь в архиве: " + name);
            }
        }
        catch (InvalidDataException ex)
        {
            result.Errors.Add("Архив повреждён: " + ex.Message);
            return result;
        }
        catch (IOException ex)
        {
            result.Errors.Add(ex.Message);
            return result;
        }

        if (!bytes.TryGetValue(BsBuildWriter.ManifestName, out byte[]? manifestBytes))
        {
            result.Errors.Add("В архиве нет manifest.json.");
            return result;
        }

        BsBuildManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<BsBuildManifest>(manifestBytes, ReadOptions);
        }
        catch (JsonException ex)
        {
            result.Errors.Add("manifest.json повреждён: " + ex.Message);
            return result;
        }

        if (manifest == null)
        {
            result.Errors.Add("manifest.json пуст.");
            return result;
        }

        ValidateManifest(manifest, bytes, result);
        if (result.Errors.Count > 0)
            return result;

        var archiveView = new BsBuildArchive
        {
            SourcePath = sourcePath,
            Manifest = manifest,
            Bytes = bytes,
            Warnings = result.Warnings
        };

        foreach (BsBuildFile file in manifest.Files)
            archiveView.Files.Add(new BsBuildArchiveFile
            {
                Path = file.Path,
                Bytes = bytes[file.Path],
                Kind = KindOf(file.Path),
                Format = file.Format
            });

        result.Archive = archiveView;
        return result;
    }

    static void ValidateManifest(BsBuildManifest manifest, Dictionary<string, byte[]> bytes, BsBuildReadResult result)
    {
        if (manifest.FormatVersion is not (1 or 2))
            result.Errors.Add("Версия архива не поддерживается: " + manifest.FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        if (!string.Equals(manifest.Kind, "chunkset", StringComparison.Ordinal))
            result.Errors.Add("Неизвестный kind архива: " + manifest.Kind + ".");
        if (!string.Equals(manifest.ChunkFormat, "bs-code-5", StringComparison.Ordinal))
            result.Errors.Add("Неизвестный chunkFormat архива: " + manifest.ChunkFormat + ".");

        string worldName = manifest.SourceWorldName ?? "";
        if (string.IsNullOrWhiteSpace(worldName)
            || worldName.Contains('/') || worldName.Contains('\\') || worldName.Contains(':')
            || !string.Equals(Path.GetFileName(worldName), worldName, StringComparison.Ordinal))
            result.Errors.Add("sourceWorldName в манифесте не является именем папки.");

        if (manifest.Size == null || manifest.Origin == null || manifest.Counts == null || manifest.Files == null)
        {
            result.Errors.Add("В манифесте отсутствуют обязательные секции.");
            return;
        }

        int sx = manifest.Size.X;
        int sy = manifest.Size.Y;
        int sz = manifest.Size.Z;
        if (sx < 1 || sy < 1 || sz < 1)
            result.Errors.Add("Неверный size в манифесте.");
        long declaredChunks = (long)sx * sy * sz;
        if (declaredChunks > MaxChunks)
            result.Errors.Add("Слишком много чанков в манифесте: " + declaredChunks + ", максимум " + MaxChunks + ".");

        long ox = manifest.Origin.Cx;
        long oy = manifest.Origin.Cy;
        long oz = manifest.Origin.Cz;
        long lastX = ox + sx - 1;
        long lastY = oy + sy - 1;
        long lastZ = oz + sz - 1;

        if (manifest.Files.Count > MaxEntries || manifest.Files.Count == 0)
            result.Errors.Add("Неверное число записей в manifest.files: " + manifest.Files.Count + ".");

        var declaredPaths = new HashSet<string>(StringComparer.Ordinal);
        int chunkCount = 0;
        int chestCount = 0;
        bool hasSign = false;
        bool hasSigns = false;

        foreach (BsBuildFile file in manifest.Files)
        {
            if (file == null)
            {
                result.Errors.Add("Пустая запись в manifest.files.");
                continue;
            }

            string path = file.Path ?? "";
            if (!IsSafeArchivePath(path))
            {
                result.Errors.Add("Небезопасный путь в манифесте: " + path);
                continue;
            }

            if (!declaredPaths.Add(path))
            {
                result.Errors.Add("Повторяющийся путь в manifest.files: " + path);
                continue;
            }

            if (!bytes.TryGetValue(path, out byte[]? content))
            {
                result.Errors.Add("Файл из манифеста отсутствует в архиве: " + path);
                continue;
            }

            if (file.Bytes != content.Length)
                result.Errors.Add("Несовпадение bytes в манифесте: " + path + ".");

            if (!IsSha256(file.Sha256, content))
                result.Errors.Add("sha256 не совпадает: " + path + ".");

            string kind = KindOf(path);
            if (kind == "chunk")
            {
                chunkCount++;
                ValidateChunk(path, content, file.Format, result);
            }
            else if (kind == "chest")
            {
                chestCount++;
                ValidateChest(path, file.Format, ox, oy, oz, lastX, lastY, lastZ, result);
            }
            else if (kind == "sign")
            {
                hasSign = true;
                if (file.Format != null)
                    result.Errors.Add("У Sign не должно быть format: " + path + ".");
            }
            else if (kind == "signs")
            {
                hasSigns = true;
                if (manifest.FormatVersion < 2)
                    result.Errors.Add("signs.json доступен только в архиве версии 2.");
                if (file.Format != null)
                    result.Errors.Add("У signs.json не должно быть format: " + path + ".");
            }
            else
            {
                result.Errors.Add("Неизвестный путь в архиве: " + path + ".");
            }
        }

        foreach (string path in bytes.Keys)
        {
            if (!string.Equals(path, BsBuildWriter.ManifestName, StringComparison.Ordinal) && !declaredPaths.Contains(path))
                result.Errors.Add("Файл архива не описан в манифесте: " + path);
        }

        if (manifest.Counts.Chunks != chunkCount || manifest.Counts.Chests != chestCount
            || manifest.Counts.HasSign != hasSign || manifest.Counts.HasSigns != hasSigns)
            result.Errors.Add("counts в манифесте не совпадают с файлами архива.");

        if (chunkCount > MaxChunks)
            result.Errors.Add("Слишком много чанков в архиве: " + chunkCount + ".");
        if (manifest.Counts.Chunks > MaxChunks || manifest.Counts.Chests > MaxEntries)
            result.Errors.Add("Лимиты манифеста превышены.");

        if (hasSign && hasSigns)
            result.Warnings.Add("В архиве есть Sign и signs.json: Sign копируется целиком, signs.json пропускается.");
    }

    static void ValidateChunk(string path, byte[] bytes, string? format, BsBuildReadResult result)
    {
        string[] parts = path.Split('/');
        if (parts.Length != 3 || !IsRegionName(parts[1])
            || !ChunkFiles.TryParseChunkName(parts[2], out int cx, out int cy, out int cz))
        {
            result.Errors.Add("Неверный путь чанка: " + path + ".");
            return;
        }

        string expectedRegion = ChunkFiles.RegionName(cx, cy, cz);
        if (!string.Equals(parts[1], expectedRegion, StringComparison.Ordinal))
            result.Errors.Add("Регион чанка не совпадает с координатами: " + path + ".");

        ChunkBytesInfo info = ChunkBytesInfo.Inspect(bytes);
        if (info.Format == "unknown")
        {
            result.Errors.Add("Неверный размер чанка: " + path + " (" + bytes.Length + " байт, runs " + info.RunCount + ").");
            return;
        }

        if (info.SumLengths != ChunkFiles.TotalBlocks)
            result.Errors.Add("Сумма длин runs чанка не равна " + ChunkFiles.TotalBlocks + ": " + path + ".");

        if (info.Format == "md-4")
        {
            if (!string.Equals(format, "md-4", StringComparison.Ordinal))
                result.Errors.Add("Формат md-4 не отмечен в манифесте: " + path + ".");
            result.Warnings.Add(path + ": формат md-4, копируется как есть без перезаписи.");
        }
        else if (format != null)
        {
            result.Errors.Add("Неверный format для bs-code-5: " + path + ".");
        }
    }

    static void ValidateChest(string path, string? format, long ox, long oy, long oz,
        long lastX, long lastY, long lastZ, BsBuildReadResult result)
    {
        string[] parts = path.Split('/');
        if (parts.Length != 3 || !IsRegionName(parts[1])
            || !BsBuildWriter.TryParseChestName(parts[2], out int gx, out int gy, out int gz))
        {
            result.Errors.Add("Неверный путь сундука: " + path + ".");
            return;
        }

        string expectedRegion = ChunkFiles.RegionName(ChunkFiles.ChunkIndex(gx), ChunkFiles.ChunkIndex(gy), ChunkFiles.ChunkIndex(gz));
        if (!string.Equals(parts[1], expectedRegion, StringComparison.Ordinal))
            result.Errors.Add("Регион сундука не совпадает с координатами: " + path + ".");

        long blockX0 = ox * ChunkFiles.Size;
        long blockY0 = oy * ChunkFiles.Size;
        long blockZ0 = oz * ChunkFiles.Size;
        long blockX1 = lastX * ChunkFiles.Size + ChunkFiles.Size - 1;
        long blockY1 = lastY * ChunkFiles.Size + ChunkFiles.Size - 1;
        long blockZ1 = lastZ * ChunkFiles.Size + ChunkFiles.Size - 1;
        if (gx < blockX0 || gx > blockX1 || gy < blockY0 || gy > blockY1 || gz < blockZ0 || gz > blockZ1)
            result.Errors.Add("Сундук вне области архива: " + path + ".");

        if (format != null)
            result.Errors.Add("У сундука не должно быть format: " + path + ".");
    }

    static bool IsRegionName(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        string[] parts = value.Split('_');
        return parts.Length == 3 && parts.All(p => int.TryParse(p, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out _));
    }

    static bool IsSafeArchivePath(string? path)
        => !string.IsNullOrWhiteSpace(path)
           && !path.Contains("..", StringComparison.Ordinal)
           && string.Equals(WorldPaths.NormalizeRelative(path), path, StringComparison.Ordinal);

    static bool IsSymlink(ZipArchiveEntry entry)
    {
        uint attributes = unchecked((uint)entry.ExternalAttributes);
        int mode = (int)((attributes >> 16) & 0xFFFF);
        return (mode & 0xF000) == 0xA000;
    }

    static bool IsSha256(string? hex, byte[] bytes)
    {
        if (hex == null || hex.Length != 64)
            return false;
        foreach (char c in hex)
        {
            if (!Uri.IsHexDigit(c))
                return false;
        }

        return string.Equals(BsBuildWriter.Sha256Hex(bytes), hex, StringComparison.OrdinalIgnoreCase);
    }

    static string KindOf(string path)
    {
        if (string.Equals(path, "Sign", StringComparison.Ordinal))
            return "sign";
        if (string.Equals(path, "signs.json", StringComparison.Ordinal))
            return "signs";
        if (path.StartsWith("chunks/", StringComparison.Ordinal) && path.EndsWith(".chunk", StringComparison.OrdinalIgnoreCase))
            return "chunk";
        if (path.StartsWith("chests/", StringComparison.Ordinal) && path.EndsWith(".chest", StringComparison.OrdinalIgnoreCase))
            return "chest";
        return "unknown";
    }
}

/// <summary>Header-only inspection of chunk bytes from an archive (never materialises blocks).</summary>
public readonly record struct ChunkBytesInfo(int Size, int RunCount, long SumLengths, string Format)
{
    public static ChunkBytesInfo Inspect(byte[] bytes)
    {
        int size = bytes.Length;
        if (size < 2)
            return new ChunkBytesInfo(size, 0, 0, "unknown");

        int runCount = bytes[0] | (bytes[1] << 8);
        long expected5 = 2L + runCount * 5L;
        long expected4 = 2L + runCount * 4L;
        long sum5 = 0;
        long sum4 = 0;

        if (runCount > 0 && expected5 <= size)
        {
            for (int i = 0; i < runCount; i++)
                sum5 += bytes[2 + i * 5] | (bytes[3 + i * 5] << 8);
        }

        if (runCount > 0 && expected4 <= size)
        {
            for (int i = 0; i < runCount; i++)
                sum4 += bytes[2 + i * 4] | (bytes[3 + i * 4] << 8);
        }

        if (runCount > 0 && size == expected5)
            return new ChunkBytesInfo(size, runCount, sum5, "bs-code-5");
        if (runCount > 0 && size == expected4)
            return new ChunkBytesInfo(size, runCount, sum4, "md-4");
        return new ChunkBytesInfo(size, runCount, 0, "unknown");
    }
}
