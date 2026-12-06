namespace ChunkBuilder.Scripting;

/// <summary>A parameter exposed to the UI parameter form.</summary>
public sealed record ParameterDescriptor(string Name, string Type, object? Default);

/// <summary>Declaration of one @generator, as seen by the UI and the runner.</summary>
public sealed class GeneratorDescriptor
{
    public string QualifiedName { get; init; } = "";
    public string Name { get; init; } = "";
    public string Layer { get; init; } = "";
    public int Order { get; init; }
    public int Radius { get; init; }
    public bool Isolated { get; init; }
    public string StateMode { get; init; } = "chunk";
    public IReadOnlyList<ParameterDescriptor> Parameters { get; init; } = Array.Empty<ParameterDescriptor>();
}

/// <summary>One named connection of a generator in the recipe.</summary>
public sealed record ScriptInstance(
    string Name,
    string Generator,
    string Layer,
    IReadOnlyDictionary<string, object?> Parameters);

/// <summary>Resolved runtime image of a compilation: modules, generators and recipe.</summary>
public sealed class ScriptUnit
{
    internal ScriptUnit()
    {
    }

    public IReadOnlyDictionary<string, Module> Modules { get; init; } =
        new Dictionary<string, Module>(StringComparer.Ordinal);

    public IReadOnlyList<GeneratorDescriptor> Generators { get; init; } = Array.Empty<GeneratorDescriptor>();
    public IReadOnlyList<ScriptInstance> Instances { get; init; } = Array.Empty<ScriptInstance>();
    public IReadOnlyList<string> Layers { get; init; } = Array.Empty<string>();
    public bool RecipeIsManual { get; init; }

    public ScriptProgram ToProgram() => new()
    {
        Generators = Generators,
        Instances = Instances,
        Layers = Layers,
        GlobalParameters = new Dictionary<string, object?>(StringComparer.Ordinal),
        RecipeIsManual = RecipeIsManual,
        Unit = this
    };
}

/// <summary>
/// Resolves modules, imports (sandboxed to the scripts root), the generator registry,
/// qualified names, layers, instances and parameter schemas. Implemented at S3.
/// </summary>
public sealed class Resolver
{
    readonly IReadOnlyDictionary<string, Module> modules;
    readonly Recipe? recipe;

    public Resolver(string scriptRoot, IReadOnlyDictionary<string, Module> modules, Recipe? recipe)
    {
        ScriptRoot = scriptRoot ?? throw new ArgumentNullException(nameof(scriptRoot));
        this.modules = modules ?? throw new ArgumentNullException(nameof(modules));
        this.recipe = recipe;
    }

    public string ScriptRoot { get; }

    public Recipe? Recipe => recipe;

    public ScriptUnit Resolve(List<ScriptDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        return new ScriptUnit { Modules = modules };
    }
}
