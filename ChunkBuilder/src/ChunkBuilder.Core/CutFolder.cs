namespace ChunkBuilder;

/// <summary>
/// Phase A of cut: raw Sign and .chunk/.chest files copied into &lt;Cut root&gt;/&lt;world name&gt;
/// with the same layout as a world folder. No .bsbuild archive is created here — export owns that.
/// The BsBuild DTOs below are reused only as neutral "selected/stored files" descriptors so the
/// existing UI and CLI report contracts keep working; they do not describe a zip archive.
/// </summary>
public static class CutFolder
{
    /// <summary>Read-only selection. Paths are world-relative, '/' separated, no prefix.</summary>
    public static BsBuildPlan BuildPlan(string worldRoot, ChunkSpan span, string outFolder)
    {
        var plan = new BsBuildPlan { WorldPath = worldRoot, Span = span };
        if (string.IsNullOrWhiteSpace(worldRoot) || !Directory.Exists(worldRoot))
        {
            plan.Errors.Add("Папка мира не найдена: " + worldRoot);
            return plan;
        }

        if (string.IsNullOrWhiteSpace(outFolder))
        {
            plan.Errors.Add("Не задана папка Cut.");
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
            string source = ChunkFiles.ChunkPath(worldRoot, cx, cy, cz);
            string relative = region + "/" + ChunkFiles.ChunkName(cx, cy, cz);
            if (!File.Exists(source))
            {
                plan.Skipped.Add(relative + ": отсутствует");
                continue;
            }

            ChunkInfo info = ChunkInfoReader.Read(source);
            string? format = info.Format == "bs-code-5" ? null : info.Format;
            plan.Entries.Add(new BsBuildEntry
            {
                ArchivePath = relative,
                SourcePath = source,
                Kind = "chunk",
                Format = format
            });

            if (info.Format == "md-4")
                plan.Warnings.Add(relative + ": формат md-4, копируется как есть без перезаписи.");
            else if (info.Format == "unknown")
                plan.Warnings.Add(relative + ": неизвестный формат (" + info.Size + " байт), копируется как есть.");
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
                if (!BsBuildWriter.TryParseChestName(name, out int gx, out int gy, out int gz))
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
                    ArchivePath = region + "/" + name,
                    SourcePath = Path.Combine(regionDir, name),
                    Kind = "chest"
                });
            }
        }

        // Sign is copied as whole raw bytes, never parsed or rewritten here. It is absent from
        // Cut only when the world has no Sign file at all.
        string signPath = SignFile.SignPath(worldRoot);
        if (File.Exists(signPath))
        {
            plan.Entries.Add(new BsBuildEntry
            {
                ArchivePath = "Sign",
                SourcePath = signPath,
                Kind = "sign"
            });
        }

        if (plan.Entries.Count(e => e.Kind != "sign") == 0)
            plan.Errors.Add("В области нет ни одного .chunk или .chest файла.");

        return plan;
    }

    /// <summary>
    /// Copies every selected file into &lt;Cut root&gt;/&lt;world name&gt;/&lt;rel path&gt; atomically. A failure
    /// leaves the world untouched; files already staged from an earlier run are replaced.
    /// </summary>
    public static BsBuildResult Write(BsBuildPlan plan, string outFolder, OperationOptions? options = null)
    {
        options ??= new OperationOptions();
        var errors = new List<string>(plan.Errors);
        var warnings = new List<string>(plan.Warnings);
        var skipped = new List<string>(plan.Skipped);
        var files = new List<BsBuildFile>();
        string outFull = Path.GetFullPath(outFolder);
        string status = "ok";
        long bytesTotal = 0;

        if (string.IsNullOrWhiteSpace(outFolder))
            errors.Add("Не задана папка Cut.");
        else if (!plan.Ok)
            status = "error";
        else if (options.DryRun)
        {
            status = "dry-run";
            foreach (BsBuildEntry entry in plan.Entries)
                files.Add(new BsBuildFile { Path = entry.ArchivePath, Bytes = new FileInfo(entry.SourcePath).Length });
        }
        else
        {
            AtomicFile.CleanupStale(outFull);
            try
            {
                Directory.CreateDirectory(outFull);
                foreach (BsBuildEntry entry in plan.Entries)
                {
                    options.CancellationToken.ThrowIfCancellationRequested();
                    byte[] source = File.ReadAllBytes(entry.SourcePath);
                    string destination = Destination(outFull, entry.ArchivePath);
                    AtomicFile.WriteAllBytes(destination, source);
                    byte[] stored = File.ReadAllBytes(destination);
                    if (!stored.AsSpan().SequenceEqual(source))
                    {
                        errors.Add("Файл Cut отличается от исходного: " + entry.ArchivePath);
                        continue;
                    }

                    files.Add(new BsBuildFile
                    {
                        Path = entry.ArchivePath,
                        Bytes = stored.LongLength,
                        Sha256 = BsBuildWriter.Sha256Hex(stored)
                    });
                    bytesTotal += stored.LongLength;
                }
            }
            catch (OperationCanceledException)
            {
                status = "cancelled";
                errors.Add("Копирование в Cut отменено.");
            }
            catch (IOException ex)
            {
                status = "error";
                errors.Add(ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                status = "error";
                errors.Add(ex.Message);
            }
        }

        if (status == "ok" && files.Count != plan.Entries.Count)
            status = "error";

        return new BsBuildResult
        {
            OutPath = outFull,
            Status = status,
            Chunks = plan.Entries.Count(e => e.Kind == "chunk"),
            Chests = plan.Entries.Count(e => e.Kind == "chest"),
            HasSign = plan.HasSign,
            HasSigns = false,
            Bytes = bytesTotal,
            Files = files,
            Skipped = skipped,
            Warnings = warnings,
            Errors = errors
        };
    }

    /// <summary>Describes the files actually present in Cut after phase A.</summary>
    public static BsBuildReadResult Read(BsBuildPlan plan, string outFolder)
    {
        string full = Path.GetFullPath(outFolder);
        var result = new BsBuildReadResult { SourcePath = full };
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var storedFiles = new List<BsBuildArchiveFile>();

        foreach (BsBuildEntry entry in plan.Entries)
        {
            string destination = Destination(full, entry.ArchivePath);
            if (!File.Exists(destination))
            {
                result.Errors.Add("Файл Cut не создан: " + entry.ArchivePath);
                continue;
            }

            byte[] stored = File.ReadAllBytes(destination);
            bytes[entry.ArchivePath] = stored;
            storedFiles.Add(new BsBuildArchiveFile
            {
                Path = entry.ArchivePath,
                Bytes = stored,
                Kind = entry.Kind,
                Format = entry.Format
            });
        }

        var archive = new BsBuildArchive { SourcePath = full, Bytes = bytes };
        foreach (BsBuildArchiveFile file in storedFiles)
            archive.Files.Add(file);
        result.Archive = archive;
        return result;
    }

    /// <summary>Dry-run counterpart of Read: looks at sources only, writes nothing.</summary>
    public static BsBuildReadResult Preview(BsBuildPlan plan)
    {
        var result = new BsBuildReadResult();
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var sourceFiles = new List<BsBuildArchiveFile>();

        foreach (BsBuildEntry entry in plan.Entries)
        {
            byte[] source = File.ReadAllBytes(entry.SourcePath);
            bytes[entry.ArchivePath] = source;
            sourceFiles.Add(new BsBuildArchiveFile
            {
                Path = entry.ArchivePath,
                Bytes = source,
                Kind = entry.Kind,
                Format = entry.Format
            });
        }

        var archive = new BsBuildArchive { Bytes = bytes };
        foreach (BsBuildArchiveFile file in sourceFiles)
            archive.Files.Add(file);
        result.Archive = archive;
        return result;
    }

    static string Destination(string outFolder, string relative)
        => Path.Combine(outFolder, relative.Replace('/', Path.DirectorySeparatorChar));
}
