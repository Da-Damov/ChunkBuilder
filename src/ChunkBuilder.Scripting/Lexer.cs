namespace ChunkBuilder.Scripting;

/// <summary>
/// Lexer of cubic script: identifiers (Cyrillic and Latin), numbers, strings with escapes,
/// comments, NEWLINE/INDENT/DEDENT and the ru/en keyword alias table.
/// Skeleton at stage S0; the token stream is implemented at S1.
/// </summary>
public sealed class Lexer
{
    public Lexer(string file, string source)
    {
        File = file ?? throw new ArgumentNullException(nameof(file));
        Source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public string File { get; }

    public string Source { get; }

    /// <summary>
    /// S0 skeleton: only the terminating EOF token is produced. S1 adds identifiers,
    /// numbers, strings, comments, NEWLINE/INDENT/DEDENT, the alias table and indentation
    /// diagnostics.
    /// </summary>
    public IReadOnlyList<Token> Tokenize() =>
        new[] { new Token(TokenKind.Eof, "", SourceSpan.At(1, 1)) };
}
