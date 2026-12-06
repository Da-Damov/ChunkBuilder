namespace ChunkBuilder.Scripting;

/// <summary>Input of a compilation: a scripts folder, a single entry file and/or a recipe.</summary>
public sealed class ScriptCompileOptions
{
    public string ScriptRoot { get; init; } = "";
    public string? EntryFile { get; init; }
    public string? RecipePath { get; init; }
}

/// <summary>Compiled, resolved program ready for the runner (contract from host-api.md).</summary>
public sealed class ScriptProgram
{
    public IReadOnlyList<GeneratorDescriptor> Generators { get; init; } = Array.Empty<GeneratorDescriptor>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, object?> GlobalParameters { get; init; } = new Dictionary<string, object?>();
    public bool RecipeIsManual { get; init; }
}

public sealed class ScriptCompileResult
{
    public ScriptProgram? Program { get; init; }
    public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; init; } = Array.Empty<ScriptDiagnostic>();
    public bool Ok => Program is not null && !Diagnostics.Any(d => d.Severity == ScriptSeverity.Error);
}

/// <summary>
/// Entry point of the cubic script compiler. S0 fixes the contract and the path
/// validation; lexical, syntax and semantic stages are added in S1-S3.
/// </summary>
public static class ScriptCompiler
{
    public static ScriptCompileResult Compile(ScriptCompileOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var diagnostics = new List<ScriptDiagnostic>();
        string root = options.ScriptRoot ?? "";
        string? entry = string.IsNullOrWhiteSpace(options.EntryFile) ? null : options.EntryFile;

        if (entry != null)
        {
            if (!File.Exists(entry))
                diagnostics.Add(Error(entry, ScriptDiagnosticCodes.EntryFileNotFound, "Файл скрипта не найден: " + entry));
        }
        else if (root.Length == 0 || !Directory.Exists(root))
        {
            diagnostics.Add(Error(root, ScriptDiagnosticCodes.ScriptRootNotFound, "Папка скриптов не найдена: " + root));
        }

        string? recipe = string.IsNullOrWhiteSpace(options.RecipePath) ? null : options.RecipePath;
        if (recipe != null && !File.Exists(recipe))
            diagnostics.Add(Error(recipe, ScriptDiagnosticCodes.RecipeNotFound, "Файл рецепта не найден: " + recipe));

        List<string> files = diagnostics.Count == 0 ? FindScripts(root, entry) : new List<string>();
        if (diagnostics.Count == 0 && files.Count == 0)
            diagnostics.Add(Error(root, ScriptDiagnosticCodes.ScriptsNotFound, "Скрипты не найдены: в папке нет файлов .cubic."));

        // S0: lexer/parser/resolver are skeletons, so a found script cannot be checked yet.
        foreach (string file in files)
        {
            diagnostics.Add(Error(file, ScriptDiagnosticCodes.NotImplemented,
                "Компиляция cubic script ещё не реализована (этап S0: лексер появится на этапе S1)."));
        }

        bool failed = diagnostics.Any(d => d.Severity == ScriptSeverity.Error);
        return new ScriptCompileResult
        {
            Program = failed ? null : new ScriptProgram(),
            Diagnostics = diagnostics
        };
    }

    /// <summary>
    /// All .cubic files of the folder (recursive, ordinal-sorted for determinism) or the
    /// single entry file.
    /// </summary>
    static List<string> FindScripts(string root, string? entry)
    {
        var files = new List<string>();
        if (entry != null)
        {
            if (File.Exists(entry))
                files.Add(Path.GetFullPath(entry));
            return files;
        }

        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetExtension(file), ".cubic", StringComparison.OrdinalIgnoreCase))
                files.Add(Path.GetFullPath(file));
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    static ScriptDiagnostic Error(string file, string code, string message) =>
        new(file, 1, 1, code, ScriptSeverity.Error, message);
}
