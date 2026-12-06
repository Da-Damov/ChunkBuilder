namespace ChunkBuilder.Scripting;

/// <summary>
/// Parser of cubic scripts and recipes. Skeleton at stage S0; the AST and the full
/// grammar from spec.md arrive at S2.
/// </summary>
public sealed class Parser
{
    public Parser(IReadOnlyList<Token> tokens)
    {
        Tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
    }

    public IReadOnlyList<Token> Tokens { get; }
}
