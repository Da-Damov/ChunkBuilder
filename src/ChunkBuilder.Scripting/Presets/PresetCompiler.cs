namespace ChunkBuilder.Scripting;

/// <summary>Result of compiling a preset manifest into a script program.</summary>
public sealed class PresetCompileResult
{
    public ScriptProgram? Program { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();

    public bool Ok => Program != null && !Diagnostics.Any(d => d.Severity == PresetSeverity.Error);
}

/// <summary>
/// Builds the cubic recipe of a preset from preset.json and auto-generated build wrappers,
/// then compiles it through the same <see cref="ScriptCompiler"/> as a manual recipe
/// (preset-format.md §9). Deterministic: parameter keys are sorted ordinal and instance
/// names come from stable layer/node ids.
/// </summary>
public static class PresetCompiler
{
    public static PresetCompileResult Compile(PresetManifest manifest, string presetRoot)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        presetRoot ??= "";

        var diagnostics = new List<PresetDiagnostic>();
        if (manifest.Runtime == PresetRuntime.Terrain)
        {
            diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.TerrainNotScripts, PresetSeverity.Error,
                "Terrain-пресет не компилируется в ScriptProgram: используйте GenerationRequest.", presetRoot));
            return new PresetCompileResult { Diagnostics = diagnostics };
        }

        diagnostics.AddRange(PresetValidator.Validate(manifest, presetRoot));
        if (diagnostics.Any(d => d.Severity == PresetSeverity.Error))
            return new PresetCompileResult { Diagnostics = diagnostics };

        // ------------------------------------------------------------ wrappers of build nodes
        var wrappers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (PresetLayer layer in manifest.Layers.Where(layer => layer.Enabled))
        {
            foreach (PresetNode node in layer.Nodes.Where(node =>
                         node.Kind == PresetNodeKind.Build && node.Enabled))
            {
                if (!PresetPaths.TryResolveInside(presetRoot, node.Build, out string full, out string error))
                {
                    diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                        "build: " + error, presetRoot));
                    continue;
                }

                BsBuildReadResult read = BsBuildReader.Read(full);
                if (!read.Ok)
                {
                    diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.BuildInvalid, PresetSeverity.Error,
                        "Постройка не читается: " + node.Build + ": " + string.Join("; ", read.Errors), full));
                    continue;
                }

                wrappers[AutoBuildTemplateV1.ModulePath(layer, node)] = AutoBuildTemplateV1.Render(layer, node);
            }
        }

        if (diagnostics.Any(d => d.Severity == PresetSeverity.Error))
            return new PresetCompileResult { Diagnostics = diagnostics };

        // ------------------------------------------------------------ recipe AST
        var entries = new List<RecipeEntry>();
        var layerNames = new List<string>();
        var instanceCount = 0;
        SourceSpan at = SourceSpan.At(1, 1);

        entries.Add(new ModeEntry(at, Manual: true));
        foreach (PresetLayer layer in manifest.Layers.Where(layer => layer.Enabled))
            layerNames.Add(layer.Name);
        entries.Add(new LayersEntry(at, layerNames.Select(name => (Expr)new StringExpr(at, name)).ToList()));

        foreach (PresetLayer layer in manifest.Layers.Where(layer => layer.Enabled))
        {
            foreach (PresetNode node in layer.Nodes.Where(node => node.Enabled))
            {
                string instanceName = layer.Id + "." + node.Id;
                if (node.Kind == PresetNodeKind.Build)
                {
                    entries.Add(new InstanceEntry(at, instanceName,
                        AutoBuildTemplateV1.ModulePath(layer, node) + "::" + AutoBuildTemplateV1.GeneratorName,
                        layer.Name, null));
                    instanceCount++;
                    continue;
                }

                string modulePath = ScriptCompiler.NormalizeModuleId(node.Script);
                string generator = string.IsNullOrWhiteSpace(node.Generator)
                    ? modulePath
                    : modulePath + "::" + node.Generator.Trim();
                entries.Add(new InstanceEntry(at, instanceName, generator, layer.Name,
                    ParametersExpr(node.Parameters, at)));
                instanceCount++;
            }
        }

        if (instanceCount == 0)
        {
            diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.Empty, PresetSeverity.Warning,
                "Нет включённых узлов: запуск недоступен.", presetRoot));
            return new PresetCompileResult { Diagnostics = diagnostics };
        }

        ScriptCompileResult compiled = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = presetRoot,
            Recipe = new Recipe(at, entries),
            ExtraModules = wrappers
        });

        diagnostics.AddRange(compiled.Diagnostics.Select(Map));
        if (!compiled.Ok || compiled.Program == null)
            return new PresetCompileResult { Diagnostics = diagnostics };

        return new PresetCompileResult
        {
            Program = compiled.Program,
            Diagnostics = diagnostics,
            Layers = compiled.Program.Layers,
            Instances = compiled.Program.Instances
        };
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
