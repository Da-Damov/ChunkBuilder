namespace ChunkBuilder.Scripting;

/// <summary>One preset root together with where it comes from.</summary>
public sealed record PresetRoot(string Path, PresetSource Source);

/// <summary>
/// Roots and folders of the preset subsystem (preset-format.md §2, §14):
/// built-in presets live next to the application, user presets under the data root.
/// All manifest paths must stay inside the preset folder, including through symlinks.
/// </summary>
public sealed class PresetPaths
{
    public PresetPaths(string dataRoot, string builtInRoot)
    {
        if (string.IsNullOrWhiteSpace(dataRoot))
            throw new ArgumentException("Пустой каталог данных.", nameof(dataRoot));
        DataRoot = Path.GetFullPath(dataRoot);
        BuiltInRoot = Path.GetFullPath(string.IsNullOrWhiteSpace(builtInRoot)
            ? Path.Combine(AppContext.BaseDirectory, "Presets")
            : builtInRoot);
    }

    public string DataRoot { get; }

    public string BuiltInRoot { get; }

    public string UserRoot => Path.Combine(DataRoot, "Presets");

    /// <summary>Read-only root of shared scripts/builds inside every preset (preset-format.md §6).</summary>
    public static string SharedFolder(string presetRoot) => Path.Combine(presetRoot, "shared");

    /// <summary>Layer folders have to live under this folder of the preset.</summary>
    public static string LayersFolder(string presetRoot) => Path.Combine(presetRoot, "layers");

    /// <summary>Reserved v1 leftovers that must never appear in a v2 preset (preset-format.md §3).</summary>
    public static bool IsReservedName(string? relative)
    {
        string path = (relative ?? "").Replace('\\', '/').TrimStart('/');
        if (path.Length == 0)
            return false;
        string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            if (part.Equals("_preset", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        string name = parts.Length == 0 ? "" : parts[^1];
        return name.Equals(ScriptCompiler.DefaultRecipeName, StringComparison.OrdinalIgnoreCase)
               || name.Equals(ScriptCompiler.DefaultRecipeNameEnglish, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deleted presets are moved here, never removed from disk.</summary>
    public string TrashDir => Path.Combine(DataRoot, ".trash");

    /// <summary>Unsaved editor state.</summary>
    public string DraftDir => Path.Combine(DataRoot, ".draft");

    public IReadOnlyList<PresetRoot> Roots => new[]
    {
        new PresetRoot(BuiltInRoot, PresetSource.BuiltIn),
        new PresetRoot(UserRoot, PresetSource.User)
    };

    public static PresetPaths FromEnvironment(string? builtInRoot = null)
        => new(DataPaths.FromEnvironment().Root, builtInRoot ?? Path.Combine(AppContext.BaseDirectory, "Presets"));

    // ---------------------------------------------------------------- inside-root rules

    /// <summary>
    /// Resolves a manifest-relative path against a root and rejects empty, absolute and
    /// escaping paths (including a symlink that points outside).
    /// </summary>
    public static bool TryResolveInside(string root, string? relative, out string full, out string error)
    {
        full = "";
        error = "";
        if (string.IsNullOrWhiteSpace(relative))
        {
            error = "Пустой путь.";
            return false;
        }

        string normalizedRoot;
        try
        {
            normalizedRoot = Path.GetFullPath(root)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Некорректный корень: " + exception.Message;
            return false;
        }

        string requested = relative.Replace('\\', '/');
        if (Path.IsPathRooted(requested))
        {
            error = "Абсолютный путь запрещён: " + relative;
            return false;
        }

        string candidate;
        try
        {
            candidate = Path.GetFullPath(Path.Combine(normalizedRoot, requested));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Некорректный путь: " + relative;
            return false;
        }

        if (!IsInside(normalizedRoot, candidate))
        {
            error = "Путь выходит за пределы папки: " + relative;
            return false;
        }

        if (!CheckLinkChain(normalizedRoot, candidate, out error))
            return false;

        full = candidate;
        return true;
    }

    public static string ResolveInside(string root, string relative)
        => TryResolveInside(root, relative, out string full, out string error)
            ? full
            : throw new InvalidOperationException(error);

    /// <summary>True when the path equals the root or is below it (ordinal, platform separator).</summary>
    public static bool IsInside(string root, string path)
    {
        string normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(path, normalizedRoot, StringComparison.Ordinal))
            return true;
        return path.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || path.StartsWith(normalizedRoot + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Walks the existing part of the path and verifies every symlink target stays inside.</summary>
    static bool CheckLinkChain(string root, string candidate, out string error)
    {
        error = "";
        string relative = Path.GetRelativePath(root, candidate);
        if (relative == ".")
            return true;

        string current = root;
        foreach (string part in relative.Split(
                     new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            bool isDirectory = Directory.Exists(current);
            if (!isDirectory && !File.Exists(current))
                return true; // the rest does not exist yet

            FileSystemInfo info = isDirectory ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget == null)
                continue;

            FileSystemInfo? target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target == null)
                continue;
            string real = Path.GetFullPath(target.FullName);
            if (!IsInside(root, real))
            {
                error = "Симлинк выводит за пределы папки: " + Path.GetRelativePath(root, current);
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Files below a root in deterministic ordinal order. Symlinked directories are not
    /// followed (they can escape the root or form cycles); files are enumerated normally.
    /// </summary>
    public static IReadOnlyList<string> EnumerateFiles(string root, string searchPattern = "*")
    {
        var files = new List<string>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return files;

        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(root));
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(directory)
                    .Where(d => new DirectoryInfo(d).LinkTarget == null)
                    .Concat(Directory.EnumerateFiles(directory, searchPattern));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string child in children)
            {
                if (Directory.Exists(child))
                    pending.Push(child);
                else
                    files.Add(child);
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }
}
