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
/// Builds the cubic recipe of a v2 preset from <c>preset.json</c> + <c>layer.json</c> files and
/// compiles it through the same <see cref="ScriptCompiler"/> as a manual recipe
/// (preset-format.md §4, §5, §9). Deterministic: layers follow <see cref="PresetManifest.Layers"/>
/// order, steps follow <see cref="PresetLayerFile.Steps"/> order, parameter keys are sorted
/// ordinal and instance names are <c>&lt;layer.id&gt;.&lt;step.id&gt;</c>.
/// v1 presets are not compiled: they are read-only and only migrate into a draft.
/// Layer sandbox/per-layer programs arrive in SF2; this build resolves every layer against the
/// preset root.
/// </summary>
public static class PresetCompiler
{
    public static PresetCompileResult Compile(PresetManifest manifest, string presetRoot)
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

        var entries = new List<RecipeEntry>();
        var layerNames = new List<string>();
        int instanceCount = 0;
        SourceSpan at = SourceSpan.At(1, 1);

        entries.Add(new ModeEntry(at, Manual: true));
        foreach (PresetLayerEntry entry in layers)
        {
            if (entry.Layer is not { Enabled: true } layer)
                continue;
            if (!layerNames.Contains(layer.Id))
                layerNames.Add(layer.Id);

            foreach (PresetLayerStep step in layer.Steps.Where(step => step.Enabled))
            {
                if (string.IsNullOrWhiteSpace(step.Script))
                    continue;
                if (!TryResolveScript(presetRoot, entry, step, out string full, out string error))
                {
                    diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                        "script: " + error, step.Script));
                    continue;
                }

                string modulePath = ScriptCompiler.ModulePath(presetRoot, full);
                string generator = string.IsNullOrWhiteSpace(step.Generator)
                    ? modulePath
                    : modulePath + "::" + step.Generator.Trim();
                string instanceName = layer.Id + "." + step.Id;
                entries.Add(new InstanceEntry(at, instanceName, generator, layer.Id,
                    ParametersExpr(step.Parameters, at)));
                instanceCount++;
            }
        }

        entries.Add(new LayersEntry(at, layerNames.Select(name => (Expr)new StringExpr(at, name)).ToList()));

        if (diagnostics.Any(d => d.Severity == PresetSeverity.Error))
            return new PresetCompileResult { Diagnostics = diagnostics };

        if (instanceCount == 0)
        {
            diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.Empty, PresetSeverity.Warning,
                "Нет включённых шагов: запуск недоступен.", presetRoot));
            return new PresetCompileResult { Diagnostics = diagnostics };
        }

        ScriptCompileResult compiled = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = presetRoot,
            Recipe = new Recipe(at, entries)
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

    /// <summary>Layer-relative script or preset-root-relative <c>shared/...</c> script.</summary>
    static bool TryResolveScript(string presetRoot, PresetLayerEntry entry, PresetLayerStep step,
        out string full, out string error)
    {
        string script = (step.Script ?? "").Replace('\\', '/').TrimStart('/');
        string root = script.StartsWith("shared/", StringComparison.Ordinal)
            ? presetRoot
            : entry.AbsoluteFolderPath;
        return PresetPaths.TryResolveInside(root, script, out full, out error);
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
