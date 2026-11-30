namespace ChunkBuilder;

/// <summary>
/// Core side of the "Сохранить шаблон как…" flow. Templates in Template/ are read-only: files are
/// copied out of the catalog into a destination chosen by the UI; the source is never modified.
/// Plan building reads only. Folder copies go through OperationRunner (backup + journal + lock).
/// Stream overloads use the whole-world zip format from WorldTransfer, so Android/SAF can move a
/// template without a local path: CopyToStream → UI stream → CopyFromStream into a private folder.
/// </summary>
public sealed class WorldTemplateCopyService
{
    readonly WorldTemplatesService templates;
    readonly DataPaths paths;
    readonly OperationRunner runner;

    public WorldTemplateCopyService(WorldTemplatesService? templates = null, DataPaths? paths = null)
    {
        this.templates = templates ?? new WorldTemplatesService();
        this.paths = paths ?? DataPaths.FromEnvironment();
        runner = new OperationRunner(this.paths);
    }

    /// <summary>Preview of the copy; no destination file or folder is created.</summary>
    public OperationPlan BuildPlan(TemplateInfo template, string destinationRoot, bool overwrite = false)
    {
        if (template is null)
            throw new ArgumentNullException(nameof(template));

        var errors = new List<string>();
        string? source = ResolveSource(template, errors);
        if (string.IsNullOrWhiteSpace(destinationRoot))
        {
            errors.Add("Пустая папка назначения.");
            var rejectedPlan = new OperationPlan { Type = OperationType.Copy };
            rejectedPlan.Errors.AddRange(errors);
            return rejectedPlan;
        }

        string destination = WorldPaths.NormalizeWorld(destinationRoot);
        var plan = new OperationPlan
        {
            Type = OperationType.Copy,
            WorldPath = destination,
            Description = "Шаблон «" + template.Name + "» → " + destination,
            NeedsBackup = true
        };
        plan.Errors.AddRange(errors);

        if (File.Exists(destination))
            plan.Errors.Add("Назначение не является папкой: " + destination);
        if (IsInside(templates.TemplatesRoot, destination))
            plan.Errors.Add("Папка назначения не может быть внутри каталога Template: " + destination);
        if (source != null && IsInside(source, destination))
            plan.Errors.Add("Папка назначения не может быть внутри шаблона: " + destination);
        if (Directory.Exists(destination) && !overwrite && Directory.EnumerateFileSystemEntries(destination).Any())
            plan.Errors.Add("Папка назначения не пуста: " + destination);
        if (plan.Errors.Count > 0 || source == null)
            return plan;

        try
        {
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0
                    || file.EndsWith(AtomicFile.TempSuffix, StringComparison.Ordinal))
                    continue;

                string? relative = WorldPaths.NormalizeRelative(Path.GetRelativePath(source, file));
                if (relative == null)
                {
                    plan.Errors.Add("Недопустимый путь шаблона: " + file);
                    break;
                }

                string target = WorldPaths.ToLocal(destination, relative);
                if (File.Exists(target))
                {
                    if (overwrite)
                        plan.Files.Add(new OperationFile(relative, PlanAction.Overwrite, () => System.IO.File.ReadAllBytes(file)));
                    else
                    {
                        plan.Files.Add(new OperationFile(relative, PlanAction.Skip));
                        plan.Warnings.Add("Пропущен существующий файл: " + relative);
                    }
                }
                else
                {
                    plan.Files.Add(new OperationFile(relative, PlanAction.Create, () => System.IO.File.ReadAllBytes(file)));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            plan.Errors.Add("Не удалось прочитать шаблон: " + ex.Message);
        }

        return plan;
    }

    /// <summary>Confirmed copy into a folder. Dry-run changes nothing, not even folder creation.</summary>
    public OperationResult CopyTo(TemplateInfo template, string destinationRoot, bool overwrite = false,
        CancellationToken ct = default, IProgress<OperationProgress>? progress = null, bool dryRun = false)
    {
        OperationPlan plan = BuildPlan(template, destinationRoot, overwrite);
        if (plan.Errors.Count > 0)
            return Rejected(plan);
        if (dryRun)
            return runner.Run(plan, new OperationOptions { DryRun = true, CancellationToken = ct, Progress = progress });

        try
        {
            if (!Directory.Exists(plan.WorldPath))
                Directory.CreateDirectory(plan.WorldPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var failed = Rejected(plan);
            return failed with { Errors = failed.Errors.Append("Не удалось создать папку назначения: " + ex.Message).ToList() };
        }

        return runner.Run(plan, new OperationOptions { CancellationToken = ct, Progress = progress });
    }

    /// <summary>Packs the template as a zip stream for SAF/stream-based transfer.</summary>
    public WorldTransferResult CopyToStream(TemplateInfo template, Stream destination,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (template is null)
            throw new ArgumentNullException(nameof(template));
        var errors = new List<string>();
        string? source = ResolveSource(template, errors);
        if (source == null)
            throw new InvalidOperationException(string.Join("; ", errors));
        return WorldTransfer.PackToStream(source, destination, progress, ct);
    }

    /// <summary>Unpacks a template zip stream into a plain folder. Mirrors WorldTransfer.UnpackFromStream.</summary>
    public WorldTransferResult CopyFromStream(Stream source, string destinationRoot, bool overwrite = false,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(destinationRoot))
            throw new ArgumentException("Пустая папка назначения.", nameof(destinationRoot));
        string destination = WorldPaths.NormalizeWorld(destinationRoot);
        if (IsInside(templates.TemplatesRoot, destination))
            throw new InvalidOperationException("Папка назначения не может быть внутри каталога Template: " + destination);
        return WorldTransfer.UnpackFromStream(source, destination, overwrite, progress, ct);
    }

    string? ResolveSource(TemplateInfo template, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(template.SourcePath))
        {
            errors.Add("У шаблона «" + template.Name + "» нет папки в Template: доступен только режим.");
            return null;
        }

        string source = Path.GetFullPath(template.SourcePath);
        if (!IsInside(templates.TemplatesRoot, source))
        {
            errors.Add("Папка шаблона вне каталога Template: " + source);
            return null;
        }
        if (!Directory.Exists(source))
        {
            errors.Add("Папка шаблона не найдена: " + source);
            return null;
        }

        return source;
    }

    static bool IsInside(string root, string candidate)
    {
        string fullRoot = Path.GetFullPath(root);
        string full = Path.GetFullPath(candidate);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (string.Equals(fullRoot, full, comparison))
            return true;
        string prefix = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, comparison);
    }

    static OperationResult Rejected(OperationPlan plan)
        => new("op-" + Guid.NewGuid().ToString("N")[..12], "error", "",
            new List<string>(plan.Errors), new List<string>(plan.Warnings))
        {
            WorldPath = plan.WorldPath,
            OperationType = "copy"
        };
}
