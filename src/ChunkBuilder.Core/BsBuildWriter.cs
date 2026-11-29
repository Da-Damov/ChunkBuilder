using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder;

/// <summary>One file that goes into a .bsbuild archive (path is archive-relative, '/' separated).</summary>
public sealed class BsBuildEntry
{
    public string ArchivePath { get; init; } = "";
    public string SourcePath { get; init; } = "";
    public string Kind { get; init; } = "chunk";
    public string? Format { get; init; }
    /// <summary>Optional in-memory content. When set, SourcePath may be empty.</summary>
    public byte[]? Bytes { get; init; }
}

/// <summary>One entry of manifest.files, exactly as serialised.</summary>
public sealed class BsBuildFile
{
    public string Path { get; init; } = "";
    public long Bytes { get; init; }
    public string Sha256 { get; init; } = "";
    public string? Format { get; init; }
}

/// <summary>
/// Read-only selection preview for export. Building it never writes anything and never
/// materialises the 32768-block array: only file headers are inspected.
/// </summary>
public sealed class BsBuildPlan
{
    public string WorldPath { get; init; } = "";
    public ChunkSpan Span { get; init; }
    public List<BsBuildEntry> Entries { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Skipped { get; } = new();
    public List<string> Errors { get; } = new();

    public string WorldName => WorldPaths.WorldName(WorldPath);
    public int ChunkCount => Entries.Count(e => e.Kind == "chunk");
    public int ChestCount => Entries.Count(e => e.Kind == "chest");
    public bool HasSign => Entries.Any(e => e.Kind == "sign");
    public bool HasSigns => Entries.Any(e => e.Kind == "signs");
    public bool Ok => Errors.Count == 0;
}

/// <summary>Result of writing a .bsbuild archive.</summary>
public sealed class BsBuildResult
{
    public string OutPath { get; init; } = "";
    public string OpId { get; init; } = "";
    public string Status { get; init; } = "error";
    public int Chunks { get; init; }
    public int Chests { get; init; }
    public bool HasSign { get; init; }
    public bool HasSigns { get; init; }
    public long Bytes { get; init; }
    public List<BsBuildFile> Files { get; init; } = new();
    public List<string> Skipped { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public List<string> Errors { get; init; } = new();
    public bool Ok => Status == "ok";
}

/// <summary>
/// Builds a v1/v2 .bsbuild archive. v1: manifest.json, chunks/&lt;region&gt;/&lt;chunk&gt; (1:1),
/// chests/&lt;region&gt;/&lt;chest&gt; (1:1) and Sign as a whole file. v2 adds signs.json (world XYZ).
/// Hashes live only in manifest.files (sha256), there is no separate checksums.json.
/// Chunk validation: bs-code-5 is packed, md-4 is packed with format="md-4" + warning,
/// anything else is skipped and reported. The world is only read, never written.
/// </summary>
public static class BsBuildWriter
{
    public const int FormatVersion = 2;
    public const string ManifestName = "manifest.json";
    public const long MaxUnpackedBytes = 512L * 1024 * 1024;

    static readonly JsonWriterOptions ManifestOptions = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static readonly JsonSerializerOptions ManifestSerializeOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Selects chunks, chests and Sign for the span. Read-only.</summary>
    public static BsBuildPlan BuildPlan(string worldRoot, ChunkSpan span)
    {
        var plan = new BsBuildPlan { WorldPath = worldRoot, Span = span };
        if (string.IsNullOrWhiteSpace(worldRoot) || !Directory.Exists(worldRoot))
        {
            plan.Errors.Add("Папка мира не найдена: " + worldRoot);
            return plan;
        }

        if (span.Count > ChunkSpan.MaxChunks)
        {
            plan.Errors.Add("Слишком большая область: " + span.Count + " чанков, максимум " + ChunkSpan.MaxChunks + ".");
            return plan;
        }

        var regions = new SortedSet<string>(StringComparer.Ordinal);
        foreach ((int cx, int cy, int cz) in span.Enumerate())
        {
            string region = ChunkFiles.RegionName(cx, cy, cz);
            regions.Add(region);
            string chunkPath = ChunkFiles.ChunkPath(worldRoot, cx, cy, cz);
            string relative = region + "/" + ChunkFiles.ChunkName(cx, cy, cz);
            if (!File.Exists(chunkPath))
            {
                plan.Skipped.Add(relative + ": отсутствует");
                continue;
            }

            ChunkInfo info = ChunkInfoReader.Read(chunkPath);
            if (info.Format == "bs-code-5")
            {
                plan.Entries.Add(new BsBuildEntry
                {
                    ArchivePath = "chunks/" + relative,
                    SourcePath = chunkPath,
                    Kind = "chunk"
                });
            }
            else if (info.Format == "md-4")
            {
                plan.Entries.Add(new BsBuildEntry
                {
                    ArchivePath = "chunks/" + relative,
                    SourcePath = chunkPath,
                    Kind = "chunk",
                    Format = "md-4"
                });
                plan.Warnings.Add(relative + ": формат md-4, копируется как есть без перезаписи.");
            }
            else
            {
                plan.Skipped.Add(relative + ": неизвестный формат (" + info.Size + " байт), не упакован");
            }
        }

        foreach (string region in regions)
        {
            string regionDir = Path.Combine(worldRoot, region);
            if (!Directory.Exists(regionDir))
                continue;

            var names = new List<string>();
            foreach (string file in Directory.EnumerateFiles(regionDir, "*.chest"))
                names.Add(Path.GetFileName(file));
            names.Sort(StringComparer.Ordinal);

            foreach (string name in names)
            {
                if (!TryParseChestName(name, out int gx, out int gy, out int gz))
                {
                    plan.Warnings.Add(region + "/" + name + ": имя не gx_gy_gz.chest, пропущен.");
                    continue;
                }

                int cx = ChunkFiles.ChunkIndex(gx);
                int cy = ChunkFiles.ChunkIndex(gy);
                int cz = ChunkFiles.ChunkIndex(gz);
                if (cx < span.Cx0 || cx > span.Cx1 || cy < span.Cy0 || cy > span.Cy1 || cz < span.Cz0 || cz > span.Cz1)
                    continue;

                plan.Entries.Add(new BsBuildEntry
                {
                    ArchivePath = "chests/" + region + "/" + name,
                    SourcePath = Path.Combine(regionDir, name),
                    Kind = "chest"
                });
            }
        }

        string sign = Path.Combine(worldRoot, "Sign");
        if (File.Exists(sign))
        {
            plan.Entries.Add(new BsBuildEntry
            {
                ArchivePath = "Sign",
                SourcePath = sign,
                Kind = "sign"
            });

            SignReadResult signRead = SignFile.ReadFile(sign);
            if (signRead.CanRewrite)
            {
                List<SignEntry> selected = signRead.Signs.Where(s => SignFile.IsInsideSpan(s, span)).ToList();
                byte[] signsJson = SignJson.Serialize(selected);
                plan.Entries.Add(new BsBuildEntry
                {
                    ArchivePath = "signs.json",
                    Kind = "signs",
                    Bytes = signsJson
                });
            }
            else
            {
                plan.Warnings.Add("Sign round-trip gate не пройден, signs.json не упакован: "
                                  + (signRead.FirstDiff == null
                                      ? (signRead.Error ?? "ошибка")
                                      : "offset=" + signRead.FirstDiff.Offset + " expected=" + signRead.FirstDiff.Expected
                                        + " actual=" + signRead.FirstDiff.Actual + " windowHex=" + signRead.FirstDiff.WindowHex));
            }
        }

        if (plan.Entries.Count == 0)
            plan.Errors.Add("В области нет ни одного упаковываемого файла.");

        return plan;
    }

    /// <summary>
    /// Writes the archive atomically (&lt;out&gt;.tmpwrite → move), computes sha256 from the exact
    /// bytes copied, appends an "export" journal line. The world is never modified.
    /// </summary>
    public static BsBuildResult Write(BsBuildPlan plan, string outPath, DataPaths? paths = null,
        OperationOptions? options = null)
    {
        if (plan is null)
            throw new ArgumentNullException(nameof(plan));
        options ??= new OperationOptions();
        paths ??= DataPaths.FromEnvironment();

        string opId = "op-" + Guid.NewGuid().ToString("N")[..12];
        var errors = new List<string>(plan.Errors);
        var warnings = new List<string>(plan.Warnings);
        var skipped = new List<string>(plan.Skipped);
        var files = new List<BsBuildFile>();

        if (string.IsNullOrWhiteSpace(outPath))
        {
            errors.Add("Не задан путь архива.");
            return Compose(opId, "error", "", 0, 0, false, false, 0, files, skipped, warnings, errors);
        }

        string outFull = Path.GetFullPath(outPath);
        if (!plan.Ok)
            return Compose(opId, "error", outFull, 0, 0, false, false, 0, files, skipped, warnings, errors);

        if (options.DryRun)
            return Compose(opId, "dry-run", outFull, plan.ChunkCount, plan.ChestCount, plan.HasSign, plan.HasSigns, 0, files, skipped, warnings, errors);

        AtomicFile.CleanupStale(Path.GetDirectoryName(outFull));

        string temp = outFull + AtomicFile.TempSuffix;
        WorldLock? worldLock = null;
        string status = "ok";
        long totalBytes = 0;
        int chunks = 0;
        int chests = 0;
        bool hasSign = false;
        bool hasSigns = false;

        try
        {
            worldLock = WorldLock.Acquire(paths, plan.WorldPath);
            Directory.CreateDirectory(Path.GetDirectoryName(outFull)!);

            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                status = WriteArchiveCore(plan, stream, options, files, out totalBytes, out chunks, out chests, out hasSign, out hasSigns);
            }

            if (status == "ok")
            {
                File.Move(temp, outFull, overwrite: true);
            }
        }
        catch (OperationCanceledException)
        {
            status = "cancelled";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            status = "error";
            errors.Add(ex.Message);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                }
            }

            worldLock?.Dispose();
        }

        if (status == "ok" && !File.Exists(outFull))
        {
            status = "error";
            errors.Add("Архив не создан: " + outFull);
        }

        var result = Compose(opId, status, outFull, chunks, chests, hasSign, hasSigns, totalBytes, files, skipped, warnings, errors);

        try
        {
            Journal.Append(paths, new JournalRecord(
                opId,
                DateTime.UtcNow,
                "export",
                plan.WorldName,
                result.Files.Select(f => f.Path).ToList(),
                null,
                result.Status));
        }
        catch (IOException)
        {
        }

        return result;
    }

    /// <summary>
    /// Writes the same archive to a stream without a file, lock or journal. Used by copy dry-run
    /// and by Android SAF streams; the caller validates the result with BsBuildReader.
    /// </summary>
    public static BsBuildResult WriteToStream(BsBuildPlan plan, Stream destination, OperationOptions? options = null)
    {
        if (plan is null)
            throw new ArgumentNullException(nameof(plan));
        options ??= new OperationOptions();

        string opId = "op-" + Guid.NewGuid().ToString("N")[..12];
        var errors = new List<string>(plan.Errors);
        var warnings = new List<string>(plan.Warnings);
        var skipped = new List<string>(plan.Skipped);
        var files = new List<BsBuildFile>();

        if (destination == null || !destination.CanWrite)
        {
            errors.Add("Поток архива недоступен для записи.");
            return Compose(opId, "error", "", 0, 0, false, false, 0, files, skipped, warnings, errors);
        }

        if (!plan.Ok)
            return Compose(opId, "error", "", 0, 0, false, false, 0, files, skipped, warnings, errors);

        if (options.DryRun)
            return Compose(opId, "dry-run", "", plan.ChunkCount, plan.ChestCount, plan.HasSign, plan.HasSigns, 0,
                files, skipped, warnings, errors);

        string status;
        long totalBytes;
        int chunks;
        int chests;
        bool hasSign;
        bool hasSigns;
        try
        {
            status = WriteArchiveCore(plan, destination, options, files, out totalBytes, out chunks, out chests, out hasSign, out hasSigns);
        }
        catch (OperationCanceledException)
        {
            status = "cancelled";
            totalBytes = 0;
            chunks = 0;
            chests = 0;
            hasSign = false;
            hasSigns = false;
        }
        catch (InvalidOperationException ex)
        {
            status = "error";
            errors.Add(ex.Message);
            totalBytes = 0;
            chunks = 0;
            chests = 0;
            hasSign = false;
            hasSigns = false;
        }

        return Compose(opId, status, "", chunks, chests, hasSign, hasSigns, totalBytes, files, skipped, warnings, errors);
    }

    static string WriteArchiveCore(BsBuildPlan plan, Stream stream, OperationOptions options,
        List<BsBuildFile> files, out long totalBytes, out int chunks, out int chests, out bool hasSign, out bool hasSigns)
    {
        string status = "ok";
        totalBytes = 0;
        chunks = 0;
        chests = 0;
        hasSign = false;
        hasSigns = false;
        string sourceWorldName = plan.WorldName;
        var manifestFiles = new List<BsBuildFile>();
        int done = 0;

        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (BsBuildEntry entry in plan.Entries)
            {
                if (options.CancellationToken.IsCancellationRequested)
                {
                    status = "cancelled";
                    break;
                }

                options.Progress?.Report(new OperationProgress(plan.Entries.Count, done, entry.ArchivePath));

                byte[] bytes = entry.Bytes ?? File.ReadAllBytes(entry.SourcePath);
                if (totalBytes + bytes.Length > MaxUnpackedBytes)
                    throw new InvalidOperationException("Архив больше лимита " + MaxUnpackedBytes + " байт.");

                ZipArchiveEntry zipEntry = archive.CreateEntry(entry.ArchivePath, CompressionLevel.Optimal);
                if (!string.IsNullOrEmpty(entry.SourcePath) && File.Exists(entry.SourcePath))
                    zipEntry.LastWriteTime = File.GetLastWriteTimeUtc(entry.SourcePath);
                using (Stream target = zipEntry.Open())
                {
                    target.Write(bytes, 0, bytes.Length);
                }

                var info = new BsBuildFile
                {
                    Path = entry.ArchivePath,
                    Bytes = bytes.Length,
                    Sha256 = Sha256Hex(bytes),
                    Format = entry.Format
                };
                manifestFiles.Add(info);
                files.Add(info);
                totalBytes += bytes.Length;

                switch (entry.Kind)
                {
                    case "chunk":
                        chunks++;
                        break;
                    case "chest":
                        chests++;
                        break;
                    case "sign":
                        hasSign = true;
                        break;
                    case "signs":
                        hasSigns = true;
                        break;
                }

                done++;
            }

            if (status == "ok")
            {
                var manifest = new BsBuildManifest
                {
                    FormatVersion = FormatVersion,
                    Kind = "chunkset",
                    CreatedAtUtc = DateTime.UtcNow,
                    Tool = "ChunkBuilder.Cli",
                    ToolVersion = ToolVersion,
                    SourceWorldName = sourceWorldName,
                    ChunkFormat = "bs-code-5",
                    Origin = new BsBuildOrigin
                    {
                        Cx = plan.Span.Cx0,
                        Cy = plan.Span.Cy0,
                        Cz = plan.Span.Cz0
                    },
                    Size = new BsBuildSize
                    {
                        X = plan.Span.Cx1 - plan.Span.Cx0 + 1,
                        Y = plan.Span.Cy1 - plan.Span.Cy0 + 1,
                        Z = plan.Span.Cz1 - plan.Span.Cz0 + 1
                    },
                    Counts = new BsBuildCounts
                    {
                        Chunks = chunks,
                        Chests = chests,
                        HasSign = hasSign,
                        HasSigns = hasSigns
                    },
                    Files = manifestFiles
                };

                byte[] manifestBytes = SerializeManifest(manifest);
                ZipArchiveEntry manifestEntry = archive.CreateEntry(ManifestName, CompressionLevel.Optimal);
                using (Stream target = manifestEntry.Open())
                {
                    target.Write(manifestBytes, 0, manifestBytes.Length);
                }
            }
        }

        return status;
    }

    static BsBuildResult Compose(string opId, string status, string outPath, int chunks, int chests,
        bool hasSign, bool hasSigns, long bytes, List<BsBuildFile> files, List<string> skipped, List<string> warnings,
        List<string> errors)
        => new()
        {
            OutPath = outPath,
            OpId = opId,
            Status = status,
            Chunks = chunks,
            Chests = chests,
            HasSign = hasSign,
            HasSigns = hasSigns,
            Bytes = bytes,
            Files = files,
            Skipped = skipped,
            Warnings = warnings,
            Errors = errors
        };

    static string ToolVersion
    {
        get
        {
            Version? version = typeof(BsBuildWriter).Assembly.GetName().Version;
            return version?.ToString() ?? "0.0.0";
        }
    }

    static byte[] SerializeManifest(BsBuildManifest manifest)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, ManifestOptions))
        {
            JsonSerializer.Serialize(writer, manifest, ManifestSerializeOptions);
        }

        return buffer.ToArray();
    }

    public static string Sha256Hex(byte[] bytes)
    {
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool TryParseChestName(string fileName, out int gx, out int gy, out int gz)
    {
        gx = 0;
        gy = 0;
        gz = 0;
        fileName = Path.GetFileName(fileName);
        if (!fileName.EndsWith(".chest", StringComparison.OrdinalIgnoreCase))
            return false;
        string stem = fileName[..^".chest".Length];
        string[] parts = stem.Split('_');
        if (parts.Length != 3)
            return false;
        return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out gx)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out gy)
               && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out gz);
    }
}

public sealed class BsBuildManifest
{
    public int FormatVersion { get; init; }
    public string Kind { get; init; } = "chunkset";
    public DateTime CreatedAtUtc { get; init; }
    public string Tool { get; init; } = "";
    public string ToolVersion { get; init; } = "";
    public string SourceWorldName { get; init; } = "";
    public string ChunkFormat { get; init; } = "bs-code-5";
    public BsBuildOrigin Origin { get; init; } = new();
    public BsBuildSize Size { get; init; } = new();
    public BsBuildCounts Counts { get; init; } = new();
    public List<BsBuildFile> Files { get; init; } = new();
}

public sealed class BsBuildOrigin
{
    public int Cx { get; init; }
    public int Cy { get; init; }
    public int Cz { get; init; }
}

public sealed class BsBuildSize
{
    public int X { get; init; }
    public int Y { get; init; }
    public int Z { get; init; }
}

public sealed class BsBuildCounts
{
    public int Chunks { get; init; }
    public int Chests { get; init; }
    public bool HasSign { get; init; }
    public bool HasSigns { get; init; }
}
