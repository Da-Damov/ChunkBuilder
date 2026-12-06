namespace ChunkBuilder.Scripting;

public static partial class ScriptSelfTest
{
    static string CheckLexer()
    {
        // ------------------------------------------------------------ ru/en equivalence
        const string ruScript =
            "импорт \"модуль\" как м\n" +
            "@генератор(\"пещеры\", layer=\"пещеры\", order=1)\n" +
            "функция пещеры(чанк):\n" +
            "    параметр плотность = 0.6\n" +
            "    для x в 0..31:\n" +
            "        если шум3(x, 1, 2) > плотность и не ложь:\n" +
            "            чанк.поставить(\"air\", x, 0, 0)\n" +
            "        иначе:\n" +
            "            вернуть ничто\n" +
            "    пока истина:\n" +
            "        вернуть\n";
        const string enScript =
            "import \"модуль\" as м\n" +
            "@generator(\"пещеры\", layer=\"пещеры\", order=1)\n" +
            "function пещеры(чанк):\n" +
            "    parameter плотность = 0.6\n" +
            "    for x in 0..31:\n" +
            "        if шум3(x, 1, 2) > плотность and not false:\n" +
            "            чанк.поставить(\"air\", x, 0, 0)\n" +
            "        else:\n" +
            "            return null\n" +
            "    while true:\n" +
            "        return\n";

        string ruError = Lex("ru.cubic", ruScript, out IReadOnlyList<Token> ruTokens);
        if (ruError != "ok")
            return "cubic: ru-скрипт не лексируется: " + ruError;
        string enError = Lex("en.cubic", enScript, out IReadOnlyList<Token> enTokens);
        if (enError != "ok")
            return "cubic: en-скрипт не лексируется: " + enError;
        if (TokenStream.Signature(ruTokens) != TokenStream.Signature(enTokens))
            return "cubic: ru/en дают разные токены";

        // Mixed spelling in one file is legal.
        const string mixedScript =
            "функция test(чанк):\n" +
            "    if истина:\n" +
            "        вернуть null\n" +
            "    else:\n" +
            "        for i in 0..2:\n" +
            "            пока ложь:\n" +
            "                вернуть\n";
        string mixedError = Lex("mixed.cubic", mixedScript, out _);
        if (mixedError != "ok")
            return "cubic: смешанный ru/en файл не лексируется: " + mixedError;

        // ------------------------------------------------------------ alias table
        (string Ru, string En)[] aliases =
        {
            ("импорт", "import"), ("как", "as"), ("генератор", "generator"),
            ("функция", "function"), ("класс", "class"), ("параметр", "parameter"),
            ("для", "for"), ("в", "in"), ("если", "if"), ("иначе", "else"),
            ("пока", "while"), ("вернуть", "return"), ("и", "and"), ("или", "or"),
            ("не", "not"), ("истина", "true"), ("ложь", "false"), ("ничто", "null"),
            ("себя", "self"), ("использовать", "use"), ("слои", "layers"),
            ("режим", "mode"), ("ручной", "manual"), ("авто", "auto"), ("с", "with")
        };
        foreach ((string ru, string en) in aliases)
        {
            TokenKind? ruKind = SingleTokenKind(ru);
            TokenKind? enKind = SingleTokenKind(en);
            if (ruKind == null || ruKind != enKind || ruKind == TokenKind.Identifier)
                return "cubic: алиас " + ru + "/" + en;
        }

        // ------------------------------------------------------------ literals
        string numberError = Lex("числа.cubic", "0 31 0..31 1.5 10.25", out IReadOnlyList<Token> numbers);
        if (numberError != "ok")
            return numberError;
        if (TokenStream.Signature(numbers)
            != "Number:0 Number:31 Number:0 DotDot Number:31 Number:1.5 Number:10.25 Newline Eof")
            return "cubic: числа и диапазон: " + TokenStream.Signature(numbers);

        string stringError = Lex("строки.cubic", "\"a\\nb\" 'один\\'два' \"\\\\\"", out IReadOnlyList<Token> strings);
        if (stringError != "ok")
            return stringError;
        if (strings.Count != 5 || strings[0].Text != "a\nb" || strings[1].Text != "один'два"
            || strings[2].Text != "\\" || strings[3].Kind != TokenKind.Newline
            || strings[4].Kind != TokenKind.Eof)
            return "cubic: строки и escape";

        string identError = Lex("имена.cubic", "чанк_1 = _x2\n", out IReadOnlyList<Token> idents);
        if (identError != "ok")
            return identError;
        if (TokenStream.Signature(idents) != "Identifier:чанк_1 Assign Identifier:_x2 Newline Eof")
            return "cubic: кириллический идентификатор";

        // Comments and blank lines produce no tokens at all.
        string commentError = Lex("комменты.cubic", "# только комментарий\nx = 1  # хвост\n\n# ещё\n",
            out IReadOnlyList<Token> comments);
        if (commentError != "ok")
            return commentError;
        if (TokenStream.Signature(comments) != "Identifier:x Assign Number:1 Newline Eof")
            return "cubic: комментарии";

        // ------------------------------------------------------------ indentation
        string indentError = Lex("блоки.cubic", "a:\n    b\n    c\nd\n", out IReadOnlyList<Token> blocks);
        if (indentError != "ok")
            return indentError;
        if (TokenStream.Signature(blocks)
            != "Identifier:a Colon Newline Indent Identifier:b Newline Identifier:c Newline Dedent Identifier:d Newline Eof")
            return "cubic: INDENT/DEDENT";

        string tabError = Lex("табы.cubic", "a:\n\tb\n\tc\n", out IReadOnlyList<Token> tabs);
        if (tabError != "ok")
            return tabError;
        if (TokenStream.Signature(tabs)
            != "Identifier:a Colon Newline Indent Identifier:b Newline Identifier:c Newline Dedent Eof")
            return "cubic: табуляция как блок";

        // CRLF must give exactly the LF stream.
        Lex("lf.cubic", "a:\r\n    b\r\n", out IReadOnlyList<Token> lf);
        Lex("crlf.cubic", "a:\n    b\n", out IReadOnlyList<Token> crlf);
        if (TokenStream.Signature(lf) != TokenStream.Signature(crlf))
            return "cubic: CRLF и LF дают разные токены";

        // Inside brackets newlines and indentation are insignificant.
        string bracketError = Lex("скобки.cubic", "x = [\n  1,\n  2\n] + 1\n", out IReadOnlyList<Token> brackets);
        if (bracketError != "ok")
            return bracketError;
        if (TokenStream.Signature(brackets)
            != "Identifier:x Assign LBracket Number:1 Comma Number:2 RBracket Plus Number:1 Newline Eof")
            return "cubic: продолжение в скобках";

        // ------------------------------------------------------------ end of file
        Lex("пусто.cubic", "", out IReadOnlyList<Token> emptyTokens);
        if (TokenStream.Signature(emptyTokens) != "Eof")
            return "cubic: пустой файл";

        Lex("без-newline.cubic", "x = 1", out IReadOnlyList<Token> noFinalNewline);
        if (TokenStream.Signature(noFinalNewline) != "Identifier:x Assign Number:1 Newline Eof")
            return "cubic: файл без перевода строки";

        Lex("открытый-блок.cubic", "a:\n    b", out IReadOnlyList<Token> openBlock);
        if (TokenStream.Signature(openBlock)
            != "Identifier:a Colon Newline Indent Identifier:b Newline Dedent Eof")
            return "cubic: DEDENT в конце файла";

        // ------------------------------------------------------------ lexical errors
        string badIndent = Lex("кривой.cubic", "a:\n    b\n  c\n", out _);
        if (!badIndent.Contains("кривой.cubic(3,1)", StringComparison.Ordinal)
            || !badIndent.Contains(ScriptDiagnosticCodes.IndentMismatch, StringComparison.Ordinal))
            return "cubic: несовпадение отступа: " + badIndent;

        string mixedIndent = Lex("смесь.cubic", "a:\n \tb\n", out _);
        if (!mixedIndent.Contains("смесь.cubic(2,2)", StringComparison.Ordinal)
            || !mixedIndent.Contains(ScriptDiagnosticCodes.MixedIndentation, StringComparison.Ordinal))
            return "cubic: смешение пробелов и табуляции: " + mixedIndent;

        string unknown = Lex("символ.cubic", "x = $y\n", out _);
        if (!unknown.Contains("символ.cubic(1,5)", StringComparison.Ordinal)
            || !unknown.Contains(ScriptDiagnosticCodes.UnexpectedCharacter, StringComparison.Ordinal))
            return "cubic: неизвестный символ: " + unknown;

        string unterminated = Lex("строка.cubic", "x = \"abc\n", out _);
        if (!unterminated.Contains("строка.cubic(1,5)", StringComparison.Ordinal)
            || !unterminated.Contains(ScriptDiagnosticCodes.UnterminatedString, StringComparison.Ordinal))
            return "cubic: незакрытая строка: " + unterminated;

        string escape = Lex("escape.cubic", "\"a\\qb\"", out _);
        if (!escape.Contains("escape.cubic(1,3)", StringComparison.Ordinal)
            || !escape.Contains(ScriptDiagnosticCodes.InvalidEscape, StringComparison.Ordinal))
            return "cubic: escape: " + escape;

        return "ok";
    }

    static string Lex(string file, string source, out IReadOnlyList<Token> tokens)
    {
        var lexer = new Lexer(file, source);
        tokens = lexer.Tokenize();
        return lexer.Diagnostics.Count == 0 ? "ok" : lexer.Diagnostics[0].ToString();
    }

    static TokenKind? SingleTokenKind(string word)
    {
        var lexer = new Lexer("alias.cubic", word);
        IReadOnlyList<Token> tokens = lexer.Tokenize();
        return lexer.Diagnostics.Count == 0 && tokens.Count > 0 ? tokens[0].Kind : null;
    }
}
