namespace ChunkBuilder.Scripting;

/// <summary>Result of compiling a preset manifest into a program of layer programs.</summary>
public sealed class PresetCompileResult
{
    public PresetProgram? Program { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();

    public bool Ok => Program != null && !Diagnostics.Any(d => d.Severity == PresetSeverity.Error);
}

/// <summary>
/// Builds the program of a v2 preset from <c>preset.json</c> + <c>layer.json</c> files:
/// each layer is compiled separately (its own folder as <c>LayerRoot</c>, <c>shared/</c> as
/// read-only <c>SharedRoot</c>) and becomes one <see cref="LayerProgram"/>. Layers follow
/// <see cref="PresetManifest.Layers"/> order, steps follow <see cref="PresetLayerFile.Steps"/>
/// order; instance names are <c>&lt;layer.id&gt;.&lt;step.id&gt;</c>. The <c>порядок</c>
/// decorator argument is ignored; <c>слой=</c> mismatch is a warning.
/// </summary>
public static class PresetCompiler
{
    public static PresetCompileResult Compile(string presetRoot, PresetManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        presetRoot ??= "";

        var diagnostics = new List<PresetDiagnostic>();
        if (manifest.IsLegacyV1)
        {
            diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.V1Legacy, PresetSeverity.Error,
                "Пресет в старом формате v1 не запускается: мигрируйте его в черновик.", presetRoot));
            return new PresetCompileResult { Diagnostics = diagnostics };
        }

        IReadOnlyList<PresetLayerEntry> layers = manifest.LoadedLayers;
        if (layers.Count == 0 && manifest.Layers.Count > 0)
        {
            var layerMessages = new List<PresetDiagnostic>();
            layers = PresetLoader.LoadLayers(manifest, presetRoot, layerMessages);
            manifest.LoadedLayers = layers;
            diagnostics.AddRange(layerMessages);
        }

        foreach (PresetLayerEntry entry in layers)
            diagnostics.AddRange(entry.Diagnostics);

        diagnostics.AddRange(PresetValidator.Validate(manifest, presetRoot));
        if (diagnostics.Any(d => d.Severity == PresetSeverity.Error))
            return new PresetCompileResult { Diagnostics = diagnostics };

        string? sharedRoot = Directory.Exists(Path.Combine(presetRoot, "shared"))
            ? Path.Combine(presetRoot, "shared")
            : null;

        var layerPrograms = new List<LayerProgram>();
        SourceSpan at = SourceSpan.At(1, 1);

        foreach (PresetLayerEntry entry in layers)
        {
            if (entry.Layer is not { Enabled: true } layer)
                continue;

            var recipeEntries = new List<RecipeEntry>();
            foreach (PresetLayerStep step in layer.Steps)
            {
                if (!step.Enabled || string.IsNullOrWhiteSpace(step.Script))
                    continue;
                if (!TryResolveStepScript(entry, step, presetRoot, out string full, out string error))
                {
                    diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                        "script: " + error, step.Script));
                    continue;
                }

                string id;
                if (sharedRoot != null && IsUnderRoot(sharedRoot, full))
                    id = ScriptCompiler.ModulePath(sharedRoot, full);
                else
                    id = ScriptCompiler.ModulePath(entry.AbsoluteFolderPath, full);

                string generator = string.IsNullOrWhiteSpace(step.Generator)
                    ? id
                    : id + "::" + step.Generator.Trim();
                string instanceName = layer.Id + "." + step.Id;
                recipeEntries.Add(new InstanceEntry(at, instanceName, generator, layer.Id,
                    ParametersExpr(step.Parameters, at)));
            }

            if (recipeEntries.Count == 0)
                continue;

            Recipe recipe = new Recipe(at, recipeEntries);
            var options = new ScriptCompileOptions
            {
                LayerRoot = entry.AbsoluteFolderPath,
                SharedRoot = sharedRoot,
                Recipe = recipe
            };
            ScriptCompileResult compiled = ScriptCompiler.Compile(options);
            foreach (ScriptDiagnostic diagnostic in compiled.Diagnostics)
                diagnostics.Add(Map(diagnostic));
            if (!compiled.Ok || compiled.Program == null)
                continue;

            foreach (GeneratorDescriptor generatorDescriptor in compiled.Program.Generators)
            {
                if (!string.IsNullOrEmpty(generatorDescriptor.Layer)
                    && !string.Equals(generatorDescriptor.Layer, layer.Id, StringComparison.Ordinal))
                {
                    diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.LayerMismatch,
                        PresetSeverity.Warning,
                        "слой=\"" + generatorDescriptor.Layer + "\" не совпадает с id слоя «" + layer.Id + "»",
                        entry.FolderPath));
                }
            }

            layerPrograms.Add(new LayerProgram
            {
                LayerId = layer.Id,
                LayerName = layer.Name,
                FolderPath = entry.FolderPath,
                Script = compiled.Program
            });
        }

        if (diagnostics.Any(d => d.Severity == PresetSeverity.Error))
            return new PresetCompileResult { Diagnostics = diagnostics };

        int instanceCount = layerPrograms.Sum(layer => layer.Script.Instances.Count);
        if (instanceCount == 0)
        {
            diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.Empty, PresetSeverity.Warning,
                "Нет включённых шагов: запуск недоступен.", presetRoot));
            return new PresetCompileResult { Diagnostics = diagnostics };
        }

        var program = new PresetProgram { Layers = layerPrograms, Diagnostics = diagnostics };
        ScriptProgram flat = program.Flatten();
        return new PresetCompileResult
        {
            Program = program,
            Diagnostics = diagnostics,
            Layers = layerPrograms.Select(layer => layer.LayerId).ToList(),
            Instances = flat.Instances
        };
    }

    /// <summary>Layer-relative script or preset-root-relative <c>shared/...</c> script.</summary>
    static bool TryResolveStepScript(PresetLayerEntry entry, PresetLayerStep step, string presetRoot,
        out string full, out string error)
    {
        string script = (step.Script ?? "").Replace('\\', '/').TrimStart('/');
        string root = script.StartsWith("shared/", StringComparison.Ordinal)
            ? presetRoot
            : entry.AbsoluteFolderPath;
        return PresetPaths.TryResolveInside(root, script, out full, out error);
    }

    static bool IsUnderRoot(string root, string path)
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
            full = Path.GetFullPath(path);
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


    /// <summary>Preset parameters are literals; keys are sorted ordinal for determinism.</summary>
    internal static DictExpr ParametersExpr(IReadOnlyDictionary<string, object?> parameters, SourceSpan at)
    {
        var entries = new List<DictEntry>();
        foreach (KeyValuePair<string, object?> pair in parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
            entries.Add(new DictEntry(at, pair.Key, LiteralExpr(pair.Value, at)));

        return new DictExpr(at, entries);
    }

    internal static Expr LiteralExpr(object? value, SourceSpan at) => value switch
    {
        null => new NullExpr(at),
        bool flag => new BoolExpr(at, flag),
        string text => new StringExpr(at, text),
        int number => new NumberExpr(at, number.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        long number => new NumberExpr(at, number.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        double number => new NumberExpr(at, DoubleText(number)),
        float number => new NumberExpr(at, DoubleText(number)),
        System.Text.Json.JsonElement element => element.ValueKind switch
        {
            System.Text.Json.JsonValueKind.True => new BoolExpr(at, true),
            System.Text.Json.JsonValueKind.False => new BoolExpr(at, false),
            System.Text.Json.JsonValueKind.String => new StringExpr(at, element.GetString() ?? ""),
            System.Text.Json.JsonValueKind.Number => new NumberExpr(at, element.GetRawText()),
            System.Text.Json.JsonValueKind.Null => new NullExpr(at),
            _ => new StringExpr(at, element.GetRawText())
        },
        IReadOnlyDictionary<string, object?> dict => new DictExpr(at,
            dict.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new DictEntry(at, p.Key, LiteralExpr(p.Value, at))).ToList()),
        IReadOnlyList<object?> list => new ListExpr(at, list.Select(item => LiteralExpr(item, at)).ToList()),
        _ => new StringExpr(at, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "")
    };

    /// <summary>Keeps a real number looking real: "2" of a double becomes "2.0" and stays double on reparse.</summary>
    static string DoubleText(double value)
    {
        string text = value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        return text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.Ordinal)
            ? text
            : text + ".0";
    }

    static PresetDiagnostic Map(ScriptDiagnostic diagnostic) => new(
        diagnostic.Code.StartsWith("preset-", StringComparison.Ordinal)
            ? diagnostic.Code
            : diagnostic.Code switch
            {
                ScriptDiagnosticCodes.UnknownGenerator => PresetDiagnosticCodes.GeneratorMissing,
                ScriptDiagnosticCodes.UnknownParameter => PresetDiagnosticCodes.ParameterUnknown,
                _ => PresetDiagnosticCodes.ScriptInvalid
            },
        diagnostic.Severity == ScriptSeverity.Error ? PresetSeverity.Error : PresetSeverity.Warning,
        diagnostic.Message,
        diagnostic.File,
        diagnostic.Line,
        diagnostic.Column);
}
