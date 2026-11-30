using System.Globalization;
using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>Result of a read-only .bsbuild check: Core archive, Core plan and UI projection.</summary>
public sealed record ImportArchiveResult(
    string DisplayName,
    BsBuildReadResult Read,
    BsBuildArchive? Archive,
    OperationPlan? Plan,
    ArchivePreview Preview)
{
    public bool Ok => Read.Ok && Archive is not null;
}

/// <summary>
/// Reads a .bsbuild through BsBuildReader and asks BsBuildImporter for the OperationPlan.
/// No archive format, coordinate or backup logic lives here: only Core DTOs are projected.
/// </summary>
public sealed class ImportArchivePreviewService
{
    public ImportArchiveResult Read(string displayName, string? path, byte[]? bytes,
        string worldRoot, int centerX, int centerY, int centerZ, BsBuildConflictOptions conflicts)
    {
        BsBuildReadResult read;
        try
        {
            if (bytes is not null)
            {
                using var stream = new MemoryStream(bytes, writable: false);
                read = BsBuildReader.Read(stream, displayName);
            }
            else
            {
                read = BsBuildReader.Read(path ?? string.Empty);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            read = new BsBuildReadResult { SourcePath = displayName };
            read.Errors.Add(ex.Message);
        }

        return Build(displayName, read, worldRoot, centerX, centerY, centerZ, conflicts);
    }

    /// <summary>Rebuilds only the plan/preview from an already read archive (no disk access).</summary>
    public ImportArchiveResult Build(string displayName, BsBuildReadResult read,
        string worldRoot, int centerX, int centerY, int centerZ, BsBuildConflictOptions conflicts)
    {
        BsBuildArchive? archive = read.Archive;
        OperationPlan? plan = null;
        if (archive is not null)
        {
            (int ox, int oy, int oz) = Offsets(archive, centerX, centerY, centerZ);
            plan = BsBuildImporter.BuildPlan(worldRoot, archive, ox, oy, oz, conflicts);
        }

        return new ImportArchiveResult(displayName, read, archive, plan,
            Project(displayName, archive, plan, read.Errors, read.Warnings));
    }

    /// <summary>Центральный чанк архива совмещается с введённой HUD-координатой.</summary>
    private static (int ox, int oy, int oz) Offsets(BsBuildArchive archive,
        int centerX, int centerY, int centerZ)
    {
        int cx = ChunkFiles.ChunkIndex(centerX);
        int cy = ChunkFiles.ChunkIndex(centerY);
        int cz = ChunkFiles.ChunkIndex(centerZ);
        int ax = archive.Manifest.Origin.Cx + Math.Max(0, archive.Manifest.Size.X - 1) / 2;
        int ay = archive.Manifest.Origin.Cy + Math.Max(0, archive.Manifest.Size.Y - 1) / 2;
        int az = archive.Manifest.Origin.Cz + Math.Max(0, archive.Manifest.Size.Z - 1) / 2;
        return (cx - ax, cy - ay, cz - az);
    }

    private static ArchivePreview Project(string displayName, BsBuildArchive? archive,
        OperationPlan? plan, IReadOnlyList<string> readErrors, IReadOnlyList<string> readWarnings)
    {
        var errors = new List<string>(readErrors);
        if (plan is not null)
            errors.AddRange(plan.Errors);
        var warnings = new List<string>(readWarnings);
        if (plan is not null)
            warnings.AddRange(plan.Warnings);

        string version = "—";
        string origin = "—";
        string size = "—";
        string counts = "—";
        var rows = new List<ArchiveFilePreviewRow>();
        int checkedFiles = 0;
        long bytes = 0;
        string fullSha256 = string.Empty;

        if (archive is not null)
        {
            BsBuildManifest manifest = archive.Manifest;
            version = "v" + manifest.FormatVersion.ToString(CultureInfo.InvariantCulture);
            origin = string.Format(CultureInfo.InvariantCulture, "({0}, {1}, {2})",
                manifest.Origin.Cx, manifest.Origin.Cy, manifest.Origin.Cz);
            size = string.Format(CultureInfo.InvariantCulture, "{0}×{1}×{2}",
                manifest.Size.X, manifest.Size.Y, manifest.Size.Z);
            counts = string.Format(CultureInfo.InvariantCulture,
                "чанков {0}, сундуков {1}, Sign: {2}, signs.json: {3}",
                manifest.Counts.Chunks, manifest.Counts.Chests,
                manifest.Counts.HasSign ? "да" : "нет", manifest.Counts.HasSigns ? "да" : "нет");

            var hashes = manifest.Files.ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);
            checkedFiles = manifest.Files.Count;
            bytes = manifest.Files.Sum(f => f.Bytes);
            // Полные хеши из уже проверенного Core-манифеста: UI только показывает их по запросу.
            fullSha256 = string.Join("\n", manifest.Files.Select(f => f.Path + ": " + f.Sha256));
            rows = archive.Files
                .Where(f => f.Format is not null)
                .Take(12)
                .Select(f => new ArchiveFilePreviewRow(f.Path, f.Format!,
                    hashes.TryGetValue(f.Path, out string? hash) ? hash : "—"))
                .ToList();
        }

        string planText = plan is null
            ? PlanPreviewFormatter.FormatList("Ошибки", errors.Count > 0 ? errors : new[] { "Архив не прошел проверку." })
              + "\n" + PlanPreviewFormatter.FormatList("Предупреждения", warnings)
            : PlanPreviewFormatter.Format(plan.ToDto());

        return new ArchivePreview(displayName, archive?.Manifest.FormatVersion ?? 0, origin,
            size, counts, checkedFiles, bytes, rows, warnings, errors, planText, fullSha256);
    }
}
