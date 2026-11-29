namespace ChunkBuilder;

/// <summary>Read-only preview of both cut phases: archive selection and world replacement.</summary>
public sealed class CutPlan
{
    public string WorldPath { get; init; } = "";
    public string OutPath { get; init; } = "";
    public ChunkSpan Span { get; init; }
    public byte Light { get; init; } = CutOperation.DefaultLight;
    public BsBuildPlan? Export { get; set; }
    public OperationPlan? Replace { get; set; }
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();

    public bool Ok => Export?.Ok == true && Replace != null && Errors.Count == 0;
    public string WorldName => WorldPaths.WorldName(WorldPath);
}

/// <summary>Outcome of a two-phase cut. Phase B starts only after a verified archive exists.</summary>
public sealed record CutResult
{
    public string WorldPath { get; init; } = "";
    public string ArchivePath { get; init; } = "";
    public CutPlan? Plan { get; init; }
    public BsBuildResult? Export { get; init; }
    public BsBuildReadResult? Verify { get; init; }
    public OperationResult? Replace { get; init; }
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool ValidationFailed { get; set; }
    public string Status { get; set; } = "error";

    public bool Ok => !ValidationFailed && Errors.Count == 0 && Export?.Ok == true
                     && Verify?.Ok == true && Replace != null && Replace.Ok;
    public string? BackupPath => string.IsNullOrEmpty(Replace?.BackupPath) ? null : Replace.BackupPath;
    public string? OperationId => Replace?.OpId;
}

/// <summary>
/// Cut = two phases. A: export the span to .bsbuild and fully verify the archive against the
/// source bytes while the world is still untouched. B: replace every chunk in the span by an
/// Air(1,light) solid chunk and delete the chests of the span. The backup is made by
/// OperationRunner immediately before phase B and also includes Sign, which is never modified.
/// </summary>
public static class CutOperation
{
    public const byte DefaultLight = 1; // SUN

    /// <summary>Read-only planning. No archive, backup, journal or world file is written.</summary>
    public static CutPlan BuildPlan(string worldRoot, ChunkSpan span, string outPath, byte light)
    {
        var plan = new CutPlan
        {
            WorldPath = worldRoot,
            OutPath = string.IsNullOrWhiteSpace(outPath) ? "" : Path.GetFullPath(outPath),
            Span = span,
            Light = light
        };

        if (string.IsNullOrWhiteSpace(worldRoot) || !Directory.Exists(worldRoot))
        {
            plan.Errors.Add("Папка мира не найдена: " + worldRoot);
            return plan;
        }

        if (light > 12)
        {
            plan.Errors.Add("--light должно быть 0..12.");
            return plan;
        }

        if (span.Count > ChunkSpan.MaxChunks)
        {
            plan.Errors.Add("Слишком большая область: " + span.Count + " чанков, максимум " + ChunkSpan.MaxChunks + ".");
            return plan;
        }

        if (plan.OutPath.Length == 0)
        {
            plan.Errors.Add("Не задан путь архива.");
            return plan;
        }

        if (IsInsideWorld(worldRoot, plan.OutPath))
        {
            plan.Errors.Add("Архив должен находиться вне папки мира: " + plan.OutPath);
            return plan;
        }

        BsBuildPlan export = BsBuildWriter.BuildPlan(worldRoot, span);
        plan.Export = export;
        plan.Errors.AddRange(export.Errors);
        plan.Warnings.AddRange(export.Warnings);
        if (!export.Ok)
            return plan;

        var replace = new OperationPlan
        {
            Type = OperationType.Cut,
            WorldPath = worldRoot,
            NeedsBackup = true,
            Description = "Вырезка в Air(1," + light.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")",
            ChunkCount = (int)Math.Min(int.MaxValue, span.Count),
            Span = span
        };
        plan.Replace = replace;

        var packed = new HashSet<string>(StringComparer.Ordinal);
        foreach (BsBuildEntry entry in export.Entries)
        {
            if (entry.Kind == "chunk")
                packed.Add(entry.ArchivePath["chunks/".Length..]);
        }

        byte[] air = ChunkFiles.CreatePayload(1, light);
        foreach ((int cx, int cy, int cz) in span.Enumerate())
        {
            string relative = ChunkFiles.RegionName(cx, cy, cz) + "/" + ChunkFiles.ChunkName(cx, cy, cz);
            bool exists = File.Exists(WorldPaths.ToLocal(worldRoot, relative));
            if (exists && !packed.Contains(relative))
            {
                plan.Errors.Add(relative + ": чанк не попал в архив, вырезка отклонена.");
                continue;
            }

            replace.Files.Add(new OperationFile(relative, exists ? PlanAction.Overwrite : PlanAction.Create, () => air));
        }

        foreach (BsBuildEntry entry in export.Entries)
        {
            if (entry.Kind == "chest")
                replace.Files.Add(new OperationFile(entry.ArchivePath["chests/".Length..], PlanAction.Delete));
        }

        // Sign: clean entries inside span only when round-trip gate passes.
        string signPath = SignFile.SignPath(worldRoot);
        if (File.Exists(signPath))
        {
            SignReadResult signRead = SignFile.ReadFile(signPath);
            if (!signRead.CanRewrite)
            {
                plan.Warnings.Add("Sign round-trip gate не пройден, записи области не очищены: "
                                  + (signRead.FirstDiff == null
                                      ? (signRead.Error ?? "ошибка")
                                      : "offset=" + signRead.FirstDiff.Offset + " expected=" + signRead.FirstDiff.Expected
                                        + " actual=" + signRead.FirstDiff.Actual + " windowHex=" + signRead.FirstDiff.WindowHex));
                replace.BackupAlso.Add("Sign");
            }
            else
            {
                List<SignEntry> kept = signRead.Signs.Where(s => !SignFile.IsInsideSpan(s, span)).ToList();
                if (kept.Count != signRead.Signs.Count)
                {
                    byte[] built = SignFile.Build(kept);
                    replace.Files.Add(new OperationFile("Sign", PlanAction.Overwrite, () => built));
                }
                else
                {
                    replace.BackupAlso.Add("Sign");
                }
            }
        }

        return plan;
    }

    public static CutResult Run(string worldRoot, ChunkSpan span, string outPath, byte light,
        DataPaths? paths = null, OperationOptions? options = null)
    {
        options ??= new OperationOptions();
        paths ??= DataPaths.FromEnvironment();

        CutPlan plan = BuildPlan(worldRoot, span, outPath, light);
        var result = new CutResult
        {
            WorldPath = worldRoot,
            ArchivePath = plan.OutPath,
            Plan = plan
        };
        result.Errors.AddRange(plan.Errors);
        result.Warnings.AddRange(plan.Warnings);

        if (!plan.Ok)
        {
            result.ValidationFailed = true;
            result.Status = "error";
            return result;
        }

        var exportOptions = new OperationOptions
        {
            CancellationToken = options.CancellationToken,
            Progress = options.Progress
        };

        try
        {
            if (options.DryRun)
            {
                using var memory = new System.IO.MemoryStream();
                BsBuildResult dryExport = BsBuildWriter.WriteToStream(plan.Export!, memory, exportOptions);
                result = result with { Export = dryExport };
                if (!dryExport.Ok)
                    return Reject(result, dryExport.Errors);

                memory.Position = 0;
                BsBuildReadResult dryVerify = BsBuildReader.Read(memory, "");
                result = result with { Verify = dryVerify };
                if (!dryVerify.Ok)
                    return Reject(result, dryVerify.Errors);

                string mismatch = VerifyArchiveBytes(dryVerify.Archive!, plan.Export!);
                if (mismatch.Length > 0)
                    return Reject(result, new[] { mismatch });

                OperationResult dryReplace = new OperationRunner(paths).Run(plan.Replace!,
                    new OperationOptions { DryRun = true, CancellationToken = options.CancellationToken });
                result = result with { Replace = dryReplace };
                AddWarnings(result, dryReplace.Warnings);
                result.Status = dryReplace.Status;
                return result;
            }

            BsBuildResult export = BsBuildWriter.Write(plan.Export!, plan.OutPath, paths, exportOptions);
            result = result with { Export = export };
            if (!export.Ok)
                return Reject(result, export.Errors);
            if (!File.Exists(plan.OutPath))
                return Reject(result, new[] { "Архив вырезки не создан: " + plan.OutPath });

            BsBuildReadResult verify = BsBuildReader.Read(plan.OutPath);
            result = result with { Verify = verify };
            if (!verify.Ok)
                return Reject(result, verify.Errors);

            // Phase A must be proven byte-for-byte before the first world file is touched.
            string archiveMismatch = VerifyArchiveBytes(verify.Archive!, plan.Export!);
            if (archiveMismatch.Length > 0)
                return Reject(result, new[] { archiveMismatch });

            OperationResult replace = new OperationRunner(paths).Run(plan.Replace!, options);
            result = result with { Replace = replace };
            AddWarnings(result, replace.Warnings);
            result.Errors.AddRange(replace.Errors);
            result.Status = replace.Status;
        }
        catch (System.IO.IOException ex)
        {
            result.Status = "error";
            result.Errors.Add(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            result.Status = "error";
            result.Errors.Add(ex.Message);
        }

        return result;
    }

    /// <summary>Every archived file must equal the still-untouched source file byte for byte.</summary>
    static string VerifyArchiveBytes(BsBuildArchive archive, BsBuildPlan plan)
    {
        foreach (BsBuildEntry entry in plan.Entries)
        {
            if (!archive.Bytes.TryGetValue(entry.ArchivePath, out byte[]? packed))
                return "Архив не содержит файл: " + entry.ArchivePath;

            byte[] source = entry.Bytes ?? File.ReadAllBytes(entry.SourcePath);
            if (!packed.AsSpan().SequenceEqual(source))
                return "Архив отличается от исходных байт: " + entry.ArchivePath;
        }

        return "";
    }

    static bool IsInsideWorld(string worldRoot, string outPath)
    {
        string root = WorldPaths.NormalizeWorld(worldRoot);
        string candidate = Path.GetFullPath(outPath);
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string prefix = root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            ? root
            : root + Path.DirectorySeparatorChar;

        return string.Equals(candidate, root, comparison) || candidate.StartsWith(prefix, comparison);
    }

    static CutResult Reject(CutResult result, IEnumerable<string> errors)
    {
        foreach (string error in errors)
        {
            if (!result.Errors.Contains(error, StringComparer.Ordinal))
                result.Errors.Add(error);
        }

        result.Status = "error";
        return result;
    }

    static void AddWarnings(CutResult result, IEnumerable<string> warnings)
    {
        foreach (string warning in warnings)
        {
            if (!result.Warnings.Contains(warning, StringComparer.Ordinal))
                result.Warnings.Add(warning);
        }
    }
}
