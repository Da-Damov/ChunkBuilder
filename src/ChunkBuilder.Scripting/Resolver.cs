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

/// <summary>
/// Resolves modules, imports (sandboxed to the scripts root), the generator registry,
/// qualified names, layers, instances and parameter schemas.
/// Skeleton at stage S0; implemented at S3.
/// </summary>
public sealed class Resolver
{
    public Resolver(string scriptRoot)
    {
        ScriptRoot = scriptRoot ?? throw new ArgumentNullException(nameof(scriptRoot));
    }

    public string ScriptRoot { get; }
}
