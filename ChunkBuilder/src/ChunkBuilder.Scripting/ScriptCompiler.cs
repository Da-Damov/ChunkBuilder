namespace ChunkBuilder.Scripting;

/// <summary>Input of a compilation: a scripts folder, a single entry file and/or a recipe.</summary>
public sealed class ScriptCompileOptions
{
    /// <summary>Legacy CLI root; when <see cref="LayerRoot"/> is set it is ignored.</summary>
    public string ScriptRoot { get; init; } = "";

    /// <summary>Layer sandbox root (папка слоя); imports resolve inside it.</summary>
    public string LayerRoot { get; init; } = "";

    /// <summary>Shared read-only root (<c>shared/</c> of a preset).</summary>
    public string? SharedRoot { get; init; }

    public string? EntryFile { get; init; }
    public string? RecipePath { get; init; }

    /// <summary>Ready recipe AST instead of a recipe file. Mutually exclusive with <see cref="RecipePath"/>.</summary>
    public Recipe? Recipe { get; init; }

    /// <summary>Extra modules (module path → source), for generated preset wrappers.</summary>
    public IReadOnlyDictionary<string, string>? ExtraModules { get; init; }
}

/// <summary>Compiled, resolved program ready for the runner (contract from host-api.md).</summary>
public sealed class ScriptProgram
{
    public IReadOnlyList<GeneratorDescriptor> Generators { get; init; } = Array.Empty<GeneratorDescriptor>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, object?> GlobalParameters { get; init; } = new Dictionary<string, object?>();
    public bool RecipeIsManual { get; init; }

    /// <summary>Runtime image used by the interpreter/runner (not part of the UI contract).</summary>
    internal ScriptUnit? Unit { get; init; }
}

public sealed class ScriptCompileResult
{
    public ScriptProgram? Program { get; init; }
    public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; init; } = Array.Empty<ScriptDiagnostic>();
    public bool Ok => Program is not null && !Diagnostics.Any(d => d.Severity == ScriptSeverity.Error);
}

/// <summary>
/// Entry point of the cubic script compiler: validates paths, discovers modules, lexes and
/// parses them (S2), then resolves generators, instances and layers (S3).
/// </summary>
public static class ScriptCompiler
{
    public const string DefaultRecipeName = "рецепт.cubic";
    public const string DefaultRecipeNameEnglish = "recipe.cubic";

    public static ScriptCompileResult Compile(ScriptCompileOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var diagnostics = new List<ScriptDiagnostic>();
        // LayerRoot (пресеты) имеет приоритет над ScriptRoot (CLI).
        string root = options.LayerRoot.Length > 0 ? options.LayerRoot : (options.ScriptRoot ?? "");
        string? sharedRoot = options.SharedRoot;
        string? entry = string.IsNullOrWhiteSpace(options.EntryFile) ? null : options.EntryFile;

        if (options.Recipe != null && !string.IsNullOrWhiteSpace(options.RecipePath))
        {
            diagnostics.Add(Error(root, PresetDiagnosticCodes.RecipeConflict,
                "Рецепт задан и файлом, и готовым AST: выберите что-то одно."));
            return new ScriptCompileResult { Diagnostics = diagnostics };
        }

        if (entry != null)
        {
            if (!File.Exists(entry))
                diagnostics.Add(Error(entry, ScriptDiagnosticCodes.EntryFileNotFound, "Файл скрипта не найден: " + entry));
            else
                root = Path.GetDirectoryName(Path.GetFullPath(entry)) ?? root;
        }
        else if (root.Length == 0 || !Directory.Exists(root))
        {
            diagnostics.Add(Error(root, ScriptDiagnosticCodes.ScriptRootNotFound, "Папка скриптов не найдена: " + root));
        }

        string? recipePath = null;
        if (diagnostics.Count == 0 && options.Recipe == null)
        {
            recipePath = ResolveRecipePath(root, options.RecipePath, diagnostics);
        }

        bool hasExtraModules = options.ExtraModules is { Count: > 0 };
        List<string> files = diagnostics.Count == 0
            ? FindScripts(root, entry, recipePath)
            : new List<string>();
        if (diagnostics.Count == 0 && sharedRoot != null && Directory.Exists(sharedRoot))
        {
            foreach (string file in FindScripts(sharedRoot, null, null))
                if (!files.Contains(file, StringComparer.Ordinal))
                    files.Add(file);
        }
        if (diagnostics.Count == 0 && files.Count == 0 && !hasExtraModules)
            diagnostics.Add(Error(root, ScriptDiagnosticCodes.ScriptsNotFound, "Скрипты не найдены: в папке нет файлов .cubic."));

        var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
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
            IReadOnlyList<Token> tokens = lexer.Tokenize();
            if (lexer.Diagnostics.Count > 0)
            {
                diagnostics.AddRange(lexer.Diagnostics);
                continue;
            }

            var parser = new Parser(file, tokens);
            Module module = parser.ParseModule();
            if (parser.Diagnostics.Count > 0)
            {
                diagnostics.AddRange(parser.Diagnostics);
                continue;
            }

            modules[ModulePath(ModuleIdRoot(root, sharedRoot, file), file)] = module;
        }

        if (options.ExtraModules != null)
        {
            foreach (KeyValuePair<string, string> pair in options.ExtraModules
                         .OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                string id = NormalizeModuleId(pair.Key);
                if (id.Length == 0)
                {
                    diagnostics.Add(Error(pair.Key, PresetDiagnosticCodes.PathInvalid,
                        "Пустой путь модуля: «" + pair.Key + "»."));
                    continue;
                }

                if (modules.ContainsKey(id))
                {
                    diagnostics.Add(Error(pair.Key, PresetDiagnosticCodes.ModuleDuplicate,
                        "Модуль уже существует: " + id + "."));
                    continue;
                }

                string source = pair.Value ?? "";
                var lexer = new Lexer(id, source);
                IReadOnlyList<Token> tokens = lexer.Tokenize();
                if (lexer.Diagnostics.Count > 0)
                {
                    diagnostics.AddRange(lexer.Diagnostics);
                    continue;
                }

                var parser = new Parser(id, tokens);
                Module module = parser.ParseModule();
                if (parser.Diagnostics.Count > 0)
                {
                    diagnostics.AddRange(parser.Diagnostics);
                    continue;
                }

                modules[id] = module;
            }
        }

        Recipe? recipe = options.Recipe;
        if (recipe == null && recipePath != null)
        {
            try
            {
                string source = File.ReadAllText(recipePath);
                ParseResult parsed = ScriptParser.ParseRecipe(recipePath, source);
                diagnostics.AddRange(parsed.Diagnostics);
                recipe = parsed.Recipe;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(Error(recipePath, ScriptDiagnosticCodes.ScriptReadFailed,
                    "Не удалось прочитать рецепт: " + exception.Message));
            }
        }

        bool failed = diagnostics.Any(d => d.Severity == ScriptSeverity.Error);
        if (failed)
            return new ScriptCompileResult { Diagnostics = diagnostics };

        var resolver = new Resolver(root, modules, recipe, sharedRoot);
        ScriptUnit unit = resolver.Resolve(diagnostics);
        failed = diagnostics.Any(d => d.Severity == ScriptSeverity.Error);
        if (failed)
            return new ScriptCompileResult { Diagnostics = diagnostics };

        return new ScriptCompileResult
        {
            Program = unit.ToProgram(),
            Diagnostics = diagnostics
        };
    }

    /// <summary>
    /// All .cubic files of the folder (recursive, ordinal-sorted for determinism) or the
    /// single entry file. The recipe file is not a module.
    /// </summary>
    internal static List<string> FindScripts(string root, string? entry, string? recipePath)
    {
        var files = new List<string>();
        if (entry != null)
        {
            if (File.Exists(entry))
                files.Add(Path.GetFullPath(entry));
            return files;
        }

        string? recipeFull = recipePath == null ? null : Path.GetFullPath(recipePath);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (!string.Equals(Path.GetExtension(file), ".cubic", StringComparison.OrdinalIgnoreCase))
                continue;
            string full = Path.GetFullPath(file);
            if (recipeFull != null && string.Equals(full, recipeFull, StringComparison.Ordinal))
                continue;
            files.Add(full);
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    /// <summary>Explicit recipe or the conventional рецепт.cubic / recipe.cubic in the root.</summary>
    internal static string? ResolveRecipePath(string root, string? explicitPath, List<ScriptDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            if (!File.Exists(explicitPath))
            {
                diagnostics.Add(Error(explicitPath, ScriptDiagnosticCodes.RecipeNotFound,
                    "Файл рецепта не найден: " + explicitPath));
                return null;
            }

            return Path.GetFullPath(explicitPath);
        }

        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return null;
        string russian = Path.Combine(root, DefaultRecipeName);
        if (File.Exists(russian))
            return Path.GetFullPath(russian);
        string english = Path.Combine(root, DefaultRecipeNameEnglish);
        return File.Exists(english) ? Path.GetFullPath(english) : null;
    }

    /// <summary>Root that is used to compute the module id of a file: SharedRoot when the file lives there.</summary>
    static string ModuleIdRoot(string root, string? sharedRoot, string file)
    {
        if (sharedRoot != null && IsUnderRoot(sharedRoot, file))
            return sharedRoot;
        return root;
    }

    static bool IsUnderRoot(string root, string file)
    {
        string normalizedRoot;
        try
        {
            normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception)
        {
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(file);
        }
        catch (Exception)
        {
            return false;
        }

        if (string.Equals(full, normalizedRoot, StringComparison.Ordinal))
            return true;
        return full.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || full.StartsWith(normalizedRoot + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Module identity: path relative to the scripts root, '/'-separated, no extension.</summary>
    internal static string ModulePath(string root, string file)
    {
        string fullRoot = Path.GetFullPath(root);
        string fullFile = Path.GetFullPath(file);
        string relative;
        try
        {
            relative = Path.GetRelativePath(fullRoot, fullFile);
        }
        catch (ArgumentException)
        {
            relative = Path.GetFileName(fullFile);
        }

        relative = relative.Replace('\\', '/');
        if (relative.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
            relative = relative[..^".cubic".Length];
        return relative;
    }

    /// <summary>Normalises an extra module key to the ModulePath form: '/', no "./" and no .cubic.</summary>
    internal static string NormalizeModuleId(string? key)
    {
        string id = (key ?? "").Trim().Replace('\\', '/');
        while (id.StartsWith("./", StringComparison.Ordinal))
            id = id[2..];
        id = id.TrimStart('/');
        if (id.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
            id = id[..^".cubic".Length];
        return id;
    }

    internal static ScriptDiagnostic Error(string file, string code, string message) =>
        new(file, 1, 1, code, ScriptSeverity.Error, message);
}
