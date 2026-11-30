using System.Globalization;
using System.Text;

namespace ChunkBuilder;

/// <summary>
/// Destination of the four world actions. Cut and export archives live in stable subfolders of
/// the program data root — never inside the game world. An explicit --out still wins, so old
/// scripts keep working.
/// </summary>
public static class WorldArtifactPaths
{
    public const string CutFolderName = "Cut";
    public const string ExportFolderName = "Export";
    public const string ArchiveExtension = ".bsbuild";

    /// <summary>Resolves the archive path: explicit --out, otherwise &lt;data&gt;/Cut|Export/&lt;name&gt;.</summary>
    public static string Resolve(DataPaths paths, string? outArg, string? nameArg,
        string worldRoot, bool cut)
    {
        if (paths is null)
            throw new ArgumentNullException(nameof(paths));

        if (!string.IsNullOrWhiteSpace(outArg))
            return Path.GetFullPath(BlockResolver.CleanPath(outArg));

        string directory = cut ? paths.CutDir : paths.ExportDir;
        string fileName = string.IsNullOrWhiteSpace(nameArg)
            ? DefaultName(worldRoot, cut ? "cut" : "chunks")
            : WithExtension(nameArg.Trim());
        if (!IsSafeFileName(fileName))
            throw new ArgumentException("Недопустимое имя архива: " + fileName);

        return Path.Combine(directory, fileName);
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
