using System.Globalization;

namespace ChunkBuilder.Scripting;

/// <summary>
/// Half-open source range of a token or AST node: [Line:Column, EndLine:EndColumn).
/// Lines and columns are 1-based.
/// </summary>
public readonly record struct SourceSpan(int Line, int Column, int EndLine, int EndColumn)
{
    public static SourceSpan At(int line, int column) => new(line, column, line, column);

    public static SourceSpan Single(int line, int column) => new(line, column, line, column + 1);

    public override string ToString() =>
        Line.ToString(CultureInfo.InvariantCulture) + ":" + Column.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Canonical token kinds. Russian and English keywords map to the same kind
/// (the alias table lives in the lexer, stage S1).
/// </summary>
public enum TokenKind
{
    Eof,
    Newline,
    Indent,
    Dedent,

    Identifier,
    Number,
    String,

    At,
    Comma,
    Colon,
    Dot,
    DotDot,
    Assign,
    Plus,
    Minus,
    Star,
    Slash,
    Percent,
    Equal,
    NotEqual,
    Less,
    Greater,
    LessEqual,
    GreaterEqual,
    LParen,
    RParen,
    LBracket,
    RBracket,
    LBrace,
    RBrace,

    Import,
    As,
    Generator,
    Function,
    Class,
    Parameter,
    For,
    In,
    If,
    Else,
    While,
    Return,
    And,
    Or,
    Not,
    True,
    False,
    Null,
    Self,
    Use,
    Layers,
    Mode,
    Manual,
    Auto,
    With,

    Unknown
}

/// <summary>
/// A lexical token with its text and source span. Keywords keep the spelling used in the
/// source (Russian or English); strings carry the decoded value; other tokens carry their
/// source text.
/// </summary>
public sealed record Token(TokenKind Kind, string Text, SourceSpan Span)
{
    public override string ToString() => Kind + " '" + Text + "' @" + Span.ToString();
}

/// <summary>Language-neutral projections of a token stream, used by tests and diagnostics.</summary>
public static class TokenStream
{
    /// <summary>
    /// Keyword aliases collapse to their kind while identifiers, numbers and strings keep
    /// their text; spans are ignored. Russian and English spellings of one script must give
    /// the same signature.
    /// </summary>
    public static string Signature(IEnumerable<Token> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        return string.Join(" ", tokens.Select(t =>
            t.Kind is TokenKind.Identifier or TokenKind.Number or TokenKind.String
                ? t.Kind + ":" + t.Text
                : t.Kind.ToString()));
    }
}
