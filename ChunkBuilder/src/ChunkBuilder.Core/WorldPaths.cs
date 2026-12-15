namespace ChunkBuilder;

/// <summary>Relative-path rules shared by backups, restores and .bsbuild: '/', no roots, no "..".</summary>
public static class WorldPaths
{
    public static string NormalizeWorld(string worldPath)
    {
        string trimmed = worldPath.Trim();
        if (trimmed.Length > 1)
            trimmed = trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFullPath(trimmed);
    }

    public static string WorldName(string worldPath)
    {
        if (string.IsNullOrWhiteSpace(worldPath))
            return "";
        string trimmed = worldPath.Trim();
        if (trimmed.Length > 1)
            trimmed = trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFileName(trimmed);
    }

    /// <summary>Returns a safe relative path with '/' separators, or null when it escapes the world.</summary>
    public static string? NormalizeRelative(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            return null;

        string path = relative.Trim().Replace('\\', '/');
        if (path.StartsWith('/'))
            return null;
        if (path.Length >= 2 && path[1] == ':' && char.IsLetter(path[0]))
            return null;

        string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;
        foreach (string part in parts)
        {
            if (part == "." || part == "..")
                return null;
        }

        return string.Join('/', parts);
    }

    public static string ToLocal(string worldRoot, string relative)
        => Path.Combine(worldRoot, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Best-effort removal of now-empty region folders above a deleted chunk/chest.</summary>
    public static void RemoveEmptyParents(string worldRoot, string relative)
    {
        try
        {
            string? full = Path.GetDirectoryName(ToLocal(worldRoot, relative));
            string root = Path.GetFullPath(worldRoot);
            while (!string.IsNullOrEmpty(full)
                   && !string.Equals(Path.GetFullPath(full), root, StringComparison.Ordinal)
                   && Directory.Exists(full)
                   && !Directory.EnumerateFileSystemEntries(full).Any())
            {
                Directory.Delete(full);
                full = Path.GetDirectoryName(full);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
