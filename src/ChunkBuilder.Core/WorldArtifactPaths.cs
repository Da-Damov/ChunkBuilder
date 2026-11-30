using System.Globalization;
using System.Text;

namespace ChunkBuilder;

/// <summary>
/// Destinations of the world actions. Export writes a .bsbuild file into &lt;data&gt;/Export.
/// Cut writes raw .chunk/.chest files into &lt;data&gt;/Cut (world-like region layout), never a
/// .bsbuild archive. An explicit --out wins and is treated as a folder for cut, as a file for export.
/// </summary>
public static class WorldArtifactPaths
{
    public const string CutFolderName = "Cut";
    public const string ExportFolderName = "Export";
    public const string ArchiveExtension = ".bsbuild";

    /// <summary>Export: archive file. Cut: destination folder for raw chunk/chest files.</summary>
    public static string Resolve(DataPaths paths, string? outArg, string? nameArg,
        string worldRoot, bool cut)
    {
        if (paths is null)
            throw new ArgumentNullException(nameof(paths));

        if (cut)
            return ResolveCutFolder(paths, outArg);

        if (!string.IsNullOrWhiteSpace(outArg))
            return Path.GetFullPath(BlockResolver.CleanPath(outArg));

        string fileName = string.IsNullOrWhiteSpace(nameArg)
            ? DefaultName(worldRoot, "chunks")
            : WithExtension(nameArg.Trim());
        if (!IsSafeFileName(fileName))
            throw new ArgumentException("Недопустимое имя архива: " + fileName);

        return Path.Combine(paths.ExportDir, fileName);
    }

    /// <summary>Cut destination: explicit --out folder, otherwise &lt;data&gt;/Cut.</summary>
    public static string ResolveCutFolder(DataPaths paths, string? outArg)
    {
        if (paths is null)
            throw new ArgumentNullException(nameof(paths));
        return string.IsNullOrWhiteSpace(outArg)
            ? paths.CutDir
            : Path.GetFullPath(BlockResolver.CleanPath(outArg));
    }

    /// <summary>Safe unique file name for the default destination (UTC timestamp, invariant digits).</summary>
    public static string DefaultName(string worldRoot, string prefix)
    {
        string worldName = WorldPaths.WorldName(worldRoot);
        var builder = new StringBuilder();
        foreach (char c in worldName)
        {
            builder.Append(Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' ? '_' : c);
        }

        if (builder.Length == 0)
            builder.Append(string.IsNullOrWhiteSpace(prefix) ? "chunks" : prefix.Trim());

        builder.Append('-');
        builder.Append(DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        builder.Append(ArchiveExtension);
        return builder.ToString();
    }

    public static bool IsSafeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        if (name is "." or ".." || Path.IsPathRooted(name))
            return false;
        if (name.Contains('/') || name.Contains('\\'))
            return false;
        return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    public static string WithExtension(string name)
        => name.EndsWith(ArchiveExtension, StringComparison.OrdinalIgnoreCase)
            ? name
            : name + ArchiveExtension;
}
