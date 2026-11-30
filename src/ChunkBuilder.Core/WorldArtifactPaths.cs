using System.Globalization;
using System.Text;

namespace ChunkBuilder;

/// <summary>
/// Destinations of the world actions. Export writes a .bsbuild file into &lt;data&gt;/Export.
/// Cut writes raw .chunk/.chest/Sign files into &lt;data&gt;/Cut/&lt;world name&gt; (world-like
/// layout), never a .bsbuild archive. An explicit --out wins and is treated as the Cut root for
/// cut, as a file for export.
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

    /// <summary>Cut destination root: explicit --out folder, otherwise &lt;data&gt;/Cut.</summary>
    public static string ResolveCutFolder(DataPaths paths, string? outArg)
    {
        if (paths is null)
            throw new ArgumentNullException(nameof(paths));
        return string.IsNullOrWhiteSpace(outArg)
            ? paths.CutDir
            : Path.GetFullPath(BlockResolver.CleanPath(outArg));
    }

    /// <summary>
    /// Actual Cut folder for one world: the Cut root plus the world's folder name. The files under
    /// it mirror a world folder (Sign and region folders). Callers pass the Cut root, not this path.
    /// </summary>
    public static string CutWorldFolder(string cutRoot, string worldRoot)
    {
        if (string.IsNullOrWhiteSpace(cutRoot))
            throw new ArgumentException("Не задана папка Cut.", nameof(cutRoot));

        string worldName = WorldPaths.WorldName(worldRoot);
        if (string.IsNullOrWhiteSpace(worldName) || worldName is "." or ".."
            || worldName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Не удалось определить имя мира: " + worldRoot, nameof(worldRoot));

        return Path.Combine(Path.GetFullPath(cutRoot), worldName);
    }

    /// <summary>
    /// Same as <see cref="CutWorldFolder"/>, but picks the first free sibling when a previous cut
    /// already left files for this world: &lt;world name&gt;-2, -3, ... (like OS duplicate folders).
    /// Only checks the filesystem; never creates anything.
    /// </summary>
    public static string FreeCutWorldFolder(string cutRoot, string worldRoot)
    {
        string folder = CutWorldFolder(cutRoot, worldRoot);
        if (!Directory.Exists(folder) && !File.Exists(folder))
            return folder;

        string parent = Path.GetDirectoryName(folder)!;
        string name = Path.GetFileName(folder);
        for (int index = 2; ; index++)
        {
            string candidate = Path.Combine(parent,
                name + "-" + index.ToString(CultureInfo.InvariantCulture));
            if (!Directory.Exists(candidate) && !File.Exists(candidate))
                return candidate;
        }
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
