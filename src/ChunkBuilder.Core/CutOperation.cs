namespace ChunkBuilder;

/// <summary>
/// What happens to the world after the Cut folder copy is verified: air (legacy), delete the
/// chunk/chest files, or copy only (write the Cut folder and leave the world untouched).
/// </summary>
public enum CutMode
{
    Air,
    Delete,
    Copy
}

/// <summary>Read-only preview of both cut phases: raw-file selection and world replacement.</summary>
public sealed class CutPlan
{
    public string WorldPath { get; init; } = "";
    /// <summary>Actual &lt;Cut root&gt;/&lt;world name&gt; folder with Sign and raw region files.</summary>
    public string OutPath { get; set; } = "";
    public ChunkSpan Span { get; init; }
    public CutMode Mode { get; init; } = CutMode.Air;
    public byte Light { get; init; } = CutOperation.DefaultLight;
    /// <summary>Compatibility DTO: selected raw files, world-relative paths, no archive/metadata.</summary>
    public BsBuildPlan? Export { get; set; }
    public OperationPlan? Replace { get; set; }
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();

    public bool Ok => Export?.Ok == true && Replace != null && Errors.Count == 0;
    public string WorldName => WorldPaths.WorldName(WorldPath);
}

/// <summary>Outcome of a two-phase cut. Phase B starts only after the Cut folder copy is verified.</summary>
public sealed record CutResult
{
    public string WorldPath { get; init; } = "";
    /// <summary>Cut folder path. Kept for the existing UI/CLI report contract.</summary>
    public string ArchivePath { get; init; } = "";
    public CutMode Mode { get; init; } = CutMode.Air;
    public CutPlan? Plan { get; init; }
    /// <summary>Compatibility DTO: staged raw files, not a .bsbuild archive.</summary>
    public BsBuildResult? Export { get; init; }
    /// <summary>Compatibility DTO: byte verification of the staged raw files.</summary>
    public BsBuildReadResult? Verify { get; init; }
    public OperationResult? Replace { get; init; }
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool ValidationFailed { get; set; }
    public string Status { get; set; } = "error";

    public bool Ok => !ValidationFailed && Errors.Count == 0
                      && Export != null && Export.Status is "ok" or "dry-run"
                      && Verify?.Ok == true && Replace != null && Replace.Ok;
    public string? BackupPath => string.IsNullOrEmpty(Replace?.BackupPath) ? null : Replace.BackupPath;
    public string? OperationId => Replace?.OpId;
}

/// <summary>
/// Cut = two phases. A: copy Sign and the span's .chunk/.chest files into
/// &lt;Cut root&gt;/&lt;world name&gt; with the world's layout and prove every copied byte against the
/// still-untouched source. B: apply
/// the chosen mode — legacy Air(1,light) replacement, delete the chunk/chest files, or copy only
/// (no world writes). The backup is made by OperationRunner immediately before phase B and also
/// includes Sign. Cut never writes a .bsbuild archive: export owns that.
/// </summary>
public static class CutOperation
{
    public const byte DefaultLight = 1; // SUN

    /// <summary>Read-only planning. No Cut folder, backup, journal or world file is written.</summary>
    public static CutPlan BuildPlan(string worldRoot, ChunkSpan span, string outPath, byte light)
        => BuildPlan(worldRoot, span, outPath, light, CutMode.Air);

    /// <summary>Read-only planning for a specific cut mode.</summary>
    public static CutPlan BuildPlan(string worldRoot, ChunkSpan span, string outPath, byte light, CutMode mode)
    {
        // Delete/Copy never write Air. Callers may pass an unrelated block data byte (0..255)
        // there; only the legacy Air mode interprets the argument as a light (0..12).
        byte effectiveLight = mode == CutMode.Air ? light : DefaultLight;
        var plan = new CutPlan
        {
            WorldPath = worldRoot,
            OutPath = string.IsNullOrWhiteSpace(outPath) ? "" : Path.GetFullPath(outPath),
            Span = span,
            Mode = mode,
            Light = effectiveLight
        };

        if (string.IsNullOrWhiteSpace(worldRoot) || !Directory.Exists(worldRoot))
        {
            plan.Errors.Add("Папка мира не найдена: " + worldRoot);
            return plan;
        }

        if (mode is not (CutMode.Air or CutMode.Delete or CutMode.Copy))
        {
            plan.Errors.Add("Неизвестный режим вырезки: " + mode + ".");
            return plan;
        }

        if (mode == CutMode.Air && light > 12)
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
            plan.Errors.Add("Не задана папка Cut.");
            return plan;
        }

        // The caller passes the Cut root; the world name subfolder is added here so every entry
        // point (CLI, UI, direct Core calls) gets the same Cut/<world name> layout.
        try
        {
            plan.OutPath = WorldArtifactPaths.FreeCutWorldFolder(plan.OutPath, worldRoot);
        }
        catch (ArgumentException ex)
        {
            plan.Errors.Add(ex.Message);
            return plan;
        }

        if (IsInsideWorld(worldRoot, plan.OutPath))
        {
            plan.Errors.Add("Папка Cut должна находиться вне папки мира: " + plan.OutPath);
            return plan;
        }

        BsBuildPlan staged = CutFolder.BuildPlan(worldRoot, span, plan.OutPath);
        plan.Export = staged;
        plan.Errors.AddRange(staged.Errors);
        plan.Warnings.AddRange(staged.Warnings);
        if (!staged.Ok)
            return plan;

        string description = mode switch
        {
            CutMode.Delete => "Вырезка: удаление чанков после проверки копии в Cut",
            CutMode.Copy => "Копирование области в Cut без изменения мира",
            _ => "Вырезка в Air(1," + effectiveLight.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")"
        };
        var replace = new OperationPlan
        {
            Type = OperationType.Cut,
            WorldPath = worldRoot,
            NeedsBackup = mode != CutMode.Copy,
            Description = description,
            ChunkCount = (int)Math.Min(int.MaxValue, span.Count),
            Span = span
        };
        plan.Replace = replace;

        var stagedChunks = new HashSet<string>(StringComparer.Ordinal);
        foreach (BsBuildEntry entry in staged.Entries)
        {
            if (entry.Kind == "chunk")
                stagedChunks.Add(entry.ArchivePath);
        }

        byte[] air = ChunkFiles.CreatePayload(1, effectiveLight);
        foreach ((int cx, int cy, int cz) in span.Enumerate())
        {
            string relative = ChunkFiles.RegionName(cx, cy, cz) + "/" + ChunkFiles.ChunkName(cx, cy, cz);
            bool exists = File.Exists(WorldPaths.ToLocal(worldRoot, relative));
            if (exists && !stagedChunks.Contains(relative))
            {
                plan.Errors.Add(relative + ": чанк не попал в Cut, вырезка отклонена.");
                continue;
            }

            PlanAction action = mode switch
            {
                CutMode.Copy when exists => PlanAction.Skip,
                CutMode.Delete when exists => PlanAction.Delete,
                CutMode.Delete => PlanAction.Skip,
                CutMode.Copy => PlanAction.Skip,
                _ => exists ? PlanAction.Overwrite : PlanAction.Create
            };
            replace.Files.Add(action == PlanAction.Create || action == PlanAction.Overwrite
                ? new OperationFile(relative, action, () => air)
                : new OperationFile(relative, action));
        }

        foreach (BsBuildEntry entry in staged.Entries)
        {
            if (entry.Kind != "chest")
                continue;

            replace.Files.Add(new OperationFile(entry.ArchivePath,
                mode == CutMode.Copy ? PlanAction.Skip : PlanAction.Delete));
        }

        // Copy mode never touches the world, including Sign.
        if (mode != CutMode.Copy)
        {
            // Sign: clean entries inside span only when round-trip gate passes. The original bytes
            // are already raw-copied to Cut in phase A; OperationRunner also backs up Sign before B.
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
        }

        return plan;
    }

    public static CutResult Run(string worldRoot, ChunkSpan span, string outPath, byte light,
        DataPaths? paths = null, OperationOptions? options = null)
        => Run(worldRoot, span, outPath, light, CutMode.Air, paths, options);

    public static CutResult Run(string worldRoot, ChunkSpan span, string outPath, byte light, CutMode mode,
        DataPaths? paths = null, OperationOptions? options = null)
    {
        options ??= new OperationOptions();
        paths ??= DataPaths.FromEnvironment();

        CutPlan plan = BuildPlan(worldRoot, span, outPath, light, mode);
        var result = new CutResult
        {
            WorldPath = worldRoot,
            ArchivePath = plan.OutPath,
            Mode = mode,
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

        var copyOptions = new OperationOptions
        {
            DryRun = options.DryRun,
            CancellationToken = options.CancellationToken,
            Progress = options.Progress
        };

        try
        {
            if (options.DryRun)
            {
                BsBuildResult dryCopy = CutFolder.Write(plan.Export!, plan.OutPath, copyOptions);
                result = result with { Export = dryCopy };
                if (dryCopy.Status is not ("dry-run" or "ok"))
                    return Reject(result, dryCopy.Errors);

                BsBuildReadResult dryVerify = CutFolder.Preview(plan.Export!);
                result = result with { Verify = dryVerify };
                if (!dryVerify.Ok)
                    return Reject(result, dryVerify.Errors);

                string mismatch = VerifyStagedBytes(dryVerify.Archive!, plan.Export!);
                if (mismatch.Length > 0)
                    return Reject(result, new[] { mismatch });

                OperationResult dryReplace = new OperationRunner(paths).Run(plan.Replace!,
                    new OperationOptions { DryRun = true, CancellationToken = options.CancellationToken });
                result = result with { Replace = dryReplace };
                AddWarnings(result, dryReplace.Warnings);
                result.Status = dryReplace.Status;
                return result;
            }

            BsBuildResult staged = CutFolder.Write(plan.Export!, plan.OutPath, copyOptions);
            result = result with { Export = staged };
            if (!staged.Ok)
                return Reject(result, staged.Errors);

            BsBuildReadResult verify = CutFolder.Read(plan.Export!, plan.OutPath);
            result = result with { Verify = verify };
            if (!verify.Ok)
                return Reject(result, verify.Errors);

            // Phase A must be proven byte-for-byte before the first world file is touched.
            string stagedMismatch = VerifyStagedBytes(verify.Archive!, plan.Export!);
            if (stagedMismatch.Length > 0)
                return Reject(result, new[] { stagedMismatch });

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

    /// <summary>Every staged file must equal the still-untouched source file byte for byte.</summary>
    static string VerifyStagedBytes(BsBuildArchive staged, BsBuildPlan plan)
    {
        foreach (BsBuildEntry entry in plan.Entries)
        {
            if (!staged.Bytes.TryGetValue(entry.ArchivePath, out byte[]? copied))
                return "В Cut нет файла: " + entry.ArchivePath;

            byte[] source = File.ReadAllBytes(entry.SourcePath);
            if (!copied.AsSpan().SequenceEqual(source))
                return "Файл Cut отличается от исходных байт: " + entry.ArchivePath;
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
