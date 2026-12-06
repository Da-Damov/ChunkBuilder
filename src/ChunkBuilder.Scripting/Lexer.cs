using System.Text;

namespace ChunkBuilder.Scripting;

/// <summary>
/// Lexer of cubic script: identifiers (Cyrillic and Latin), numbers, strings with escapes,
/// comments, NEWLINE/INDENT/DEDENT and the ru/en keyword alias table.
/// </summary>
public sealed class Lexer
{
    /// <summary>
    /// Russian and English keywords share one canonical token kind. Keywords are reserved
    /// in both languages, so a script may mix them freely.
    /// </summary>
    static readonly Dictionary<string, TokenKind> Keywords = new(StringComparer.Ordinal)
    {
        ["импорт"] = TokenKind.Import,
        ["import"] = TokenKind.Import,
        ["как"] = TokenKind.As,
        ["as"] = TokenKind.As,
        ["генератор"] = TokenKind.Generator,
        ["generator"] = TokenKind.Generator,
        ["функция"] = TokenKind.Function,
        ["function"] = TokenKind.Function,
        ["класс"] = TokenKind.Class,
        ["class"] = TokenKind.Class,
        ["параметр"] = TokenKind.Parameter,
        ["parameter"] = TokenKind.Parameter,
        ["для"] = TokenKind.For,
        ["for"] = TokenKind.For,
        ["в"] = TokenKind.In,
        ["in"] = TokenKind.In,
        ["если"] = TokenKind.If,
        ["if"] = TokenKind.If,
        ["иначе"] = TokenKind.Else,
        ["else"] = TokenKind.Else,
        ["пока"] = TokenKind.While,
        ["while"] = TokenKind.While,
        ["вернуть"] = TokenKind.Return,
        ["return"] = TokenKind.Return,
        ["и"] = TokenKind.And,
        ["and"] = TokenKind.And,
        ["или"] = TokenKind.Or,
        ["or"] = TokenKind.Or,
        ["не"] = TokenKind.Not,
        ["not"] = TokenKind.Not,
        ["истина"] = TokenKind.True,
        ["true"] = TokenKind.True,
        ["ложь"] = TokenKind.False,
        ["false"] = TokenKind.False,
        ["ничто"] = TokenKind.Null,
        ["null"] = TokenKind.Null,
        ["себя"] = TokenKind.Self,
        ["self"] = TokenKind.Self,
        ["использовать"] = TokenKind.Use,
        ["use"] = TokenKind.Use,
        ["слои"] = TokenKind.Layers,
        ["layers"] = TokenKind.Layers,
        ["режим"] = TokenKind.Mode,
        ["mode"] = TokenKind.Mode,
        ["ручной"] = TokenKind.Manual,
        ["manual"] = TokenKind.Manual,
        ["авто"] = TokenKind.Auto,
        ["auto"] = TokenKind.Auto,
        ["с"] = TokenKind.With,
        ["with"] = TokenKind.With
    };

    readonly string source;
    readonly List<Token> tokens = new();
    readonly List<ScriptDiagnostic> diagnostics = new();

    /// <summary>Indentation prefixes of the open blocks; the first entry is the file root.</summary>
    readonly List<string> indents = new() { "" };

    int position;
    int line = 1;
    int column = 1;
    int bracketDepth;
    bool hasContent;
    bool atLineStart = true;
    bool stopped;
    IReadOnlyList<Token>? tokenized;

    public Lexer(string file, string source)
    {
        File = file ?? throw new ArgumentNullException(nameof(file));
        this.source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public string File { get; }

    public string Source => source;

    /// <summary>Lexical errors of the last <see cref="Tokenize"/> call, in source order.</summary>
    public IReadOnlyList<ScriptDiagnostic> Diagnostics => diagnostics;

    /// <summary>
    /// Produces the token stream. Block structure is expressed with NEWLINE/INDENT/DEDENT;
    /// blank and comment-only lines produce nothing. On a fatal indentation error the stream
    /// stops at that line and is closed with DEDENT/EOF.
    /// </summary>
    public IReadOnlyList<Token> Tokenize()
    {
        if (tokenized != null)
            return tokenized;

        while (!stopped && position < source.Length)
        {
            if (atLineStart)
            {
                if (bracketDepth == 0 && !ProcessIndentation())
                    break;
                atLineStart = false;
                if (position >= source.Length)
                    break;
            }

            char c = source[position];
            switch (c)
            {
                case ' ':
                case '\t':
                case '\f':
                case '\uFEFF':
                    Advance();
                    break;
                case '\r':
                case '\n':
                    ConsumeNewline();
                    break;
                case '#':
                    SkipComment();
                    break;
                case '"':
                case '\'':
                    LexString(c);
                    break;
                default:
                    if (IsAsciiDigit(c))
                        LexNumber();
                    else if (IsIdentifierStart(c))
                        LexIdentifier();
                    else
                        LexOperator();
                    break;
            }
        }

        Finish();
        tokenized = tokens;
        return tokenized;
    }

    // ---------------------------------------------------------------- lines and blocks

    bool ProcessIndentation()
    {
        while (true)
        {
            if (position >= source.Length)
                return false;

            int startLine = line;
            int startColumn = column;
            var prefix = new StringBuilder();
            bool sawSpace = false;
            bool sawTab = false;
            int mixedLine = 0;
            int mixedColumn = 0;

            while (position < source.Length && (source[position] == ' ' || source[position] == '\t'))
            {
                char c = source[position];
                if (c == ' ')
                {
                    if (sawTab && mixedColumn == 0)
                    {
                        mixedLine = line;
                        mixedColumn = column;
                    }

                    sawSpace = true;
                }
                else
                {
                    if (sawSpace && mixedColumn == 0)
                    {
                        mixedLine = line;
                        mixedColumn = column;
                    }

                    sawTab = true;
                }

                prefix.Append(c);
                Advance();
            }

            if (position >= source.Length || source[position] is '\r' or '\n' or '#')
            {
                // Blank or comment-only line: it neither opens nor closes a block.
                if (position < source.Length && source[position] == '#')
                    SkipComment();
                if (position < source.Length && source[position] is '\r' or '\n')
                    SkipNewline();
                continue;
            }

            if (mixedColumn != 0)
            {
                Error(ScriptDiagnosticCodes.MixedIndentation, mixedLine, mixedColumn,
                    "Смешение пробелов и табуляции в отступе.");
                stopped = true;
                return false;
            }

            ApplyIndent(prefix.ToString(), startLine, startColumn);
            return !stopped;
        }
    }

    void ApplyIndent(string prefix, int atLine, int atColumn)
    {
        string top = indents[indents.Count - 1];
        if (string.Equals(prefix, top, StringComparison.Ordinal))
            return;

        if (prefix.Length > top.Length && prefix.StartsWith(top, StringComparison.Ordinal))
        {
            // Whether a block may open here is a grammar question: the parser rejects an
            // INDENT that does not follow a ":" at S2. The lexer only tracks the structure.
            indents.Add(prefix);
            tokens.Add(new Token(TokenKind.Indent, prefix, SourceSpan.At(atLine, atColumn)));
            return;
        }

        if (prefix.Length < top.Length && top.StartsWith(prefix, StringComparison.Ordinal))
        {
            while (indents.Count > 1 && indents[indents.Count - 1].Length > prefix.Length)
            {
                indents.RemoveAt(indents.Count - 1);
                tokens.Add(new Token(TokenKind.Dedent, "", SourceSpan.At(atLine, atColumn)));
            }

            if (!string.Equals(indents[indents.Count - 1], prefix, StringComparison.Ordinal))
            {
                Error(ScriptDiagnosticCodes.IndentMismatch, atLine, atColumn,
                    "Отступ не совпадает ни одному уровню.");
                stopped = true;
            }

            return;
        }

        Error(ScriptDiagnosticCodes.IndentMismatch, atLine, atColumn,
            "Отступ не совпадает ни одному уровню.");
        stopped = true;
    }

    void ConsumeNewline()
    {
        int atLine = line;
        int atColumn = column;
        SkipNewline();

        if (bracketDepth == 0 && hasContent)
        {
            tokens.Add(new Token(TokenKind.Newline, "\n", SourceSpan.Single(atLine, atColumn)));
            hasContent = false;
        }

        atLineStart = true;
    }

    void SkipNewline()
    {
        if (position < source.Length && source[position] == '\r')
        {
            position++;
            if (position < source.Length && source[position] == '\n')
                position++;
        }
        else if (position < source.Length && source[position] == '\n')
        {
            position++;
        }

        line++;
        column = 1;
    }

    // ---------------------------------------------------------------- tokens

    void LexIdentifier()
    {
        int startLine = line;
        int startColumn = column;
        int start = position;
        while (position < source.Length && IsIdentifierPart(source[position]))
            Advance();

        string text = source.Substring(start, position - start);
        TokenKind kind = Keywords.TryGetValue(text, out TokenKind keyword) ? keyword : TokenKind.Identifier;
        Add(kind, text, startLine, startColumn);
    }

    void LexNumber()
    {
        int startLine = line;
        int startColumn = column;
        int start = position;
        while (position < source.Length && IsAsciiDigit(source[position]))
            Advance();

        // "0..31" is a range: a fraction dot must be followed by a digit.
        if (Peek() == '.' && IsAsciiDigit(Peek(1)))
        {
            Advance();
            while (position < source.Length && IsAsciiDigit(source[position]))
                Advance();
        }

        Add(TokenKind.Number, source.Substring(start, position - start), startLine, startColumn);
    }

    void LexString(char quote)
    {
        int startLine = line;
        int startColumn = column;
        Advance();

        var value = new StringBuilder();
        while (position < source.Length)
        {
            char c = source[position];
            if (c == quote)
            {
                Advance();
                Add(TokenKind.String, value.ToString(), startLine, startColumn);
                return;
            }

            if (c is '\r' or '\n')
                break;

            if (c == '\\')
            {
                int escapeLine = line;
                int escapeColumn = column;
                Advance();
                if (position >= source.Length || source[position] is '\r' or '\n')
                    break;

                char escaped = source[position];
                switch (escaped)
                {
                    case '\\':
                        value.Append('\\');
                        break;
                    case '"':
                        value.Append('"');
                        break;
                    case '\'':
                        value.Append('\'');
                        break;
                    case 'n':
                        value.Append('\n');
                        break;
                    case 't':
                        value.Append('\t');
                        break;
                    default:
                        Error(ScriptDiagnosticCodes.InvalidEscape, escapeLine, escapeColumn,
                            "Неизвестная escape-последовательность: \\" + escaped + ".");
                        value.Append(escaped);
                        break;
                }

                Advance();
                continue;
            }

            value.Append(c);
            Advance();
        }

        Error(ScriptDiagnosticCodes.UnterminatedString, startLine, startColumn, "Незакрытая строка.");
    }

    void LexOperator()
    {
        int startLine = line;
        int startColumn = column;
        char c = source[position];
        Advance();

        switch (c)
        {
            case '@':
                Add(TokenKind.At, "@", startLine, startColumn);
                return;
            case ',':
                Add(TokenKind.Comma, ",", startLine, startColumn);
                return;
            case ':':
                Add(TokenKind.Colon, ":", startLine, startColumn);
                return;
            case '+':
                Add(TokenKind.Plus, "+", startLine, startColumn);
                return;
            case '-':
                Add(TokenKind.Minus, "-", startLine, startColumn);
                return;
            case '*':
                Add(TokenKind.Star, "*", startLine, startColumn);
                return;
            case '/':
                Add(TokenKind.Slash, "/", startLine, startColumn);
                return;
            case '%':
                Add(TokenKind.Percent, "%", startLine, startColumn);
                return;
            case '(':
                bracketDepth++;
                Add(TokenKind.LParen, "(", startLine, startColumn);
                return;
            case ')':
                if (bracketDepth > 0)
                    bracketDepth--;
                Add(TokenKind.RParen, ")", startLine, startColumn);
                return;
            case '[':
                bracketDepth++;
                Add(TokenKind.LBracket, "[", startLine, startColumn);
                return;
            case ']':
                if (bracketDepth > 0)
                    bracketDepth--;
                Add(TokenKind.RBracket, "]", startLine, startColumn);
                return;
            case '{':
                bracketDepth++;
                Add(TokenKind.LBrace, "{", startLine, startColumn);
                return;
            case '}':
                if (bracketDepth > 0)
                    bracketDepth--;
                Add(TokenKind.RBrace, "}", startLine, startColumn);
                return;
            case '.':
                if (Peek() == '.')
                {
                    Advance();
                    Add(TokenKind.DotDot, "..", startLine, startColumn);
                }
                else
                {
                    Add(TokenKind.Dot, ".", startLine, startColumn);
                }

                return;
            case '=':
                if (Peek() == '=')
                {
                    Advance();
                    Add(TokenKind.Equal, "==", startLine, startColumn);
                }
                else
                {
                    Add(TokenKind.Assign, "=", startLine, startColumn);
                }

                return;
            case '!':
                if (Peek() == '=')
                {
                    Advance();
                    Add(TokenKind.NotEqual, "!=", startLine, startColumn);
                }
                else
                {
                    Error(ScriptDiagnosticCodes.UnexpectedCharacter, startLine, startColumn,
                        "Неожиданный символ: '!'.");
                }

                return;
            case '<':
                if (Peek() == '=')
                {
                    Advance();
                    Add(TokenKind.LessEqual, "<=", startLine, startColumn);
                }
                else
                {
                    Add(TokenKind.Less, "<", startLine, startColumn);
                }

                return;
            case '>':
                if (Peek() == '=')
                {
                    Advance();
                    Add(TokenKind.GreaterEqual, ">=", startLine, startColumn);
                }
                else
                {
                    Add(TokenKind.Greater, ">", startLine, startColumn);
                }

                return;
            default:
                Error(ScriptDiagnosticCodes.UnexpectedCharacter, startLine, startColumn,
                    "Неожиданный символ: '" + c + "'.");
                return;
        }
    }

    void Add(TokenKind kind, string text, int startLine, int startColumn)
    {
        tokens.Add(new Token(kind, text, new SourceSpan(startLine, startColumn, line, column)));
        hasContent = true;
    }

    void Finish()
    {
        if (hasContent)
        {
            tokens.Add(new Token(TokenKind.Newline, "\n", SourceSpan.At(line, column)));
            hasContent = false;
        }

        while (indents.Count > 1)
        {
            indents.RemoveAt(indents.Count - 1);
            tokens.Add(new Token(TokenKind.Dedent, "", SourceSpan.At(line, column)));
        }

        tokens.Add(new Token(TokenKind.Eof, "", SourceSpan.At(line, column)));
    }

    // ---------------------------------------------------------------- primitives

    void Advance()
    {
        position++;
        column++;
    }

    char Peek(int offset = 0)
    {
        int index = position + offset;
        return index < source.Length ? source[index] : '\0';
    }

    void SkipComment()
    {
        while (position < source.Length && source[position] != '\r' && source[position] != '\n')
            Advance();
    }

    static bool IsIdentifierStart(char c) => c == '_' || char.IsLetter(c);

    static bool IsIdentifierPart(char c) => c == '_' || char.IsLetterOrDigit(c);

    static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

    void Error(string code, int atLine, int atColumn, string message) =>
        diagnostics.Add(new ScriptDiagnostic(File, atLine, atColumn, code, ScriptSeverity.Error, message));
}
