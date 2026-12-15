namespace ChunkBuilder.Scripting;

/// <summary>One layer program of a v2 preset: a layer (folder) plus the compiled <see cref="ScriptProgram"/> of its steps.</summary>
public sealed class LayerProgram
{
    public string LayerId { get; init; } = "";
    public string LayerName { get; init; } = "";
    public string FolderPath { get; init; } = "";
    public ScriptProgram Script { get; init; } = null!;
}

/// <summary>Ordered program of a v2 preset: layers in <c>preset.json.layers</c> order (preset-format.md §8).</summary>
public sealed class PresetProgram
{
    public IReadOnlyList<LayerProgram> Layers { get; init; } = Array.Empty<LayerProgram>();
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();

    /// <summary>Flattens the layers into one <see cref="ScriptProgram"/> for execution: layers and steps in order.</summary>
    public ScriptProgram Flatten()
    {
        var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
        var definitions = new Dictionary<string, GeneratorDefinition>(StringComparer.Ordinal);
        var instances = new List<ScriptInstance>();
        var layers = new List<string>();
        var layerPlan = new List<ScriptLayer>();
        var generators = new List<GeneratorDescriptor>();
        foreach (LayerProgram layer in Layers)
        {
            ScriptUnit? unit = layer.Script?.Unit;
            if (unit != null)
            {
                foreach (KeyValuePair<string, Module> pair in unit.Modules)
                    modules[pair.Key] = pair.Value;
                foreach (KeyValuePair<string, GeneratorDefinition> pair in unit.Definitions)
                    definitions[pair.Key] = pair.Value;
                layerPlan.AddRange(unit.LayerPlan);
            }

            generators.AddRange(layer.Script.Generators);
            instances.AddRange(layer.Script.Instances);
            layers.AddRange(layer.Script.Layers);
        }

        return new ScriptProgram
        {
            Generators = generators,
            Instances = instances,
            Layers = layers,
            GlobalParameters = new Dictionary<string, object?>(StringComparer.Ordinal),
            RecipeIsManual = false,
            Unit = new ScriptUnit
            {
                Modules = modules,
                Definitions = definitions,
                Instances = instances,
                Layers = layers,
                LayerPlan = layerPlan
            }
        };
    }
}
