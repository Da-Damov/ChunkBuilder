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
/// Entry point of the cubic script compiler. Path validation (S0) and lexing (S1) are
/// implemented; the syntax and semantic stages are added in S2-S3.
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

        // S1: a found script is lexed; the parser and the resolver arrive at S2/S3.
        foreach (string file in files)
        {
            string source;
            try
            {
                source = File.ReadAllText(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(Error(file, ScriptDiagnosticCodes.ScriptReadFailed,
                    "Не удалось прочитать скрипт: " + exception.Message));
                continue;
            }

            var lexer = new Lexer(file, source);
            lexer.Tokenize();
            if (lexer.Diagnostics.Count > 0)
            {
                diagnostics.AddRange(lexer.Diagnostics);
                continue;
            }

            diagnostics.Add(Error(file, ScriptDiagnosticCodes.NotImplemented,
                "Синтаксический разбор cubic script ещё не реализован (этап S1: лексер готов, парсер появится на этапе S2)."));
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
