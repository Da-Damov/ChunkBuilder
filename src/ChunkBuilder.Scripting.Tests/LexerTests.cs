using System;
using System.Collections.Generic;
using System.Linq;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class LexerTests
{
    static IReadOnlyList<Token> Tokenize(string source, string file = "скрипт.cubic")
    {
        var lexer = new Lexer(file, source);
        IReadOnlyList<Token> tokens = lexer.Tokenize();
        Assert.Empty(lexer.Diagnostics);
        return tokens;
    }

    static string Signature(string source) => TokenStream.Signature(Tokenize(source));

    static ScriptDiagnostic SingleDiagnostic(string source, string file = "скрипт.cubic")
    {
        var lexer = new Lexer(file, source);
        lexer.Tokenize();
        return Assert.Single(lexer.Diagnostics);
    }

    static TokenKind SingleKind(string word) => Tokenize(word)[0].Kind;

    // ------------------------------------------------------------ aliases

    [Theory]
    [InlineData("импорт", "import", TokenKind.Import)]
    [InlineData("как", "as", TokenKind.As)]
    [InlineData("генератор", "generator", TokenKind.Generator)]
    [InlineData("функция", "function", TokenKind.Function)]
    [InlineData("класс", "class", TokenKind.Class)]
    [InlineData("параметр", "parameter", TokenKind.Parameter)]
    [InlineData("для", "for", TokenKind.For)]
    [InlineData("в", "in", TokenKind.In)]
    [InlineData("если", "if", TokenKind.If)]
    [InlineData("иначе", "else", TokenKind.Else)]
    [InlineData("пока", "while", TokenKind.While)]
    [InlineData("вернуть", "return", TokenKind.Return)]
    [InlineData("и", "and", TokenKind.And)]
    [InlineData("или", "or", TokenKind.Or)]
    [InlineData("не", "not", TokenKind.Not)]
    [InlineData("истина", "true", TokenKind.True)]
    [InlineData("ложь", "false", TokenKind.False)]
    [InlineData("ничто", "null", TokenKind.Null)]
    [InlineData("себя", "self", TokenKind.Self)]
    [InlineData("использовать", "use", TokenKind.Use)]
    [InlineData("слои", "layers", TokenKind.Layers)]
    [InlineData("режим", "mode", TokenKind.Mode)]
    [InlineData("ручной", "manual", TokenKind.Manual)]
    [InlineData("авто", "auto", TokenKind.Auto)]
    [InlineData("с", "with", TokenKind.With)]
    public void KeywordAlias_MapsBothLanguagesToSameKind(string ru, string en, TokenKind expected)
    {
        Assert.Equal(expected, SingleKind(ru));
        Assert.Equal(expected, SingleKind(en));
    }

    [Fact]
    public void RussianAndEnglishPrograms_HaveSameTokenSignature()
    {
        const string ru =
            "функция пещеры(чанк):\n" +
            "    для x в 0..31:\n" +
            "        если не ложь и истина:\n" +
            "            чанк.поставить(\"air\", x, 0, 0)\n" +
            "        иначе:\n" +
            "            вернуть ничто\n";
        const string en =
            "function пещеры(чанк):\n" +
            "    for x in 0..31:\n" +
            "        if not false and true:\n" +
            "            чанк.поставить(\"air\", x, 0, 0)\n" +
            "        else:\n" +
            "            return null\n";

        Assert.Equal(TokenStream.Signature(Tokenize(ru)), TokenStream.Signature(Tokenize(en)));
    }

    [Fact]
    public void MixedLanguages_AreAcceptedInOneFile()
    {
        const string mixed =
            "функция test(чанк):\n" +
            "    if истина:\n" +
            "        вернуть null\n" +
            "    else:\n" +
            "        for i in 0..2:\n" +
            "            пока ложь:\n" +
            "                вернуть\n";

        Assert.NotEmpty(Tokenize(mixed));
    }

    [Fact]
    public void Keywords_AreReservedInBothLanguages()
    {
        // "функция" is a keyword even in a file written in English, and vice versa.
        Assert.Equal(TokenKind.Function, SingleKind("функция"));
        Assert.Equal(TokenKind.Function, SingleKind("function"));
        Assert.Equal(TokenKind.Identifier, SingleKind("функции"));
        Assert.Equal(TokenKind.Identifier, SingleKind("functions"));
    }

    // ------------------------------------------------------------ literals

    [Fact]
    public void Numbers_KeepTextAndRangeIsNotAFraction()
    {
        IReadOnlyList<Token> tokens = Tokenize("0 31 0..31 1.5 10.25");

        Assert.Equal("Number:0 Number:31 Number:0 DotDot Number:31 Number:1.5 Number:10.25 Newline Eof",
            TokenStream.Signature(tokens));
        Assert.Equal("1.5", tokens[5].Text);
    }

    [Fact]
    public void Strings_DecodeEscapes()
    {
        IReadOnlyList<Token> tokens = Tokenize("\"a\\nb\" 'один\\'два' \"\\\\\"");

        Assert.Equal(TokenKind.String, tokens[0].Kind);
        Assert.Equal("a\nb", tokens[0].Text);
        Assert.Equal("один'два", tokens[1].Text);
        Assert.Equal("\\", tokens[2].Text);
    }

    [Fact]
    public void Identifiers_AcceptCyrillicLatinUnderscoreAndDigits()
    {
        Assert.Equal("Identifier:чанк_1 Assign Identifier:_x2 Newline Eof",
            Signature("чанк_1 = _x2\n"));
    }

    // ------------------------------------------------------------ layout

    [Fact]
    public void CommentsAndBlankLines_ProduceNoTokens()
    {
        Assert.Equal("Identifier:x Assign Number:1 Newline Eof",
            Signature("# только комментарий\nx = 1  # хвост\n\n# ещё\n"));
    }

    [Fact]
    public void BlockStructure_EmitsIndentAndDedent()
    {
        Assert.Equal(
            "Identifier:a Colon Newline Indent Identifier:b Newline Identifier:c Newline Dedent Identifier:d Newline Eof",
            Signature("a:\n    b\n    c\nd\n"));
    }

    [Fact]
    public void CommentLineBetweenStatements_DoesNotChangeIndentation()
    {
        Assert.Equal(
            "Identifier:a Colon Newline Indent Identifier:b Newline Identifier:c Newline Dedent Eof",
            Signature("a:\n    b\n  # комментарий на меньшем отступе\n    c\n"));
    }

    [Fact]
    public void Tabs_WorkAsAnIndentBlock()
    {
        Assert.Equal(
            "Identifier:a Colon Newline Indent Identifier:b Newline Dedent Eof",
            Signature("a:\n\tb\n"));
    }

    [Fact]
    public void Crlf_GivesTheSameStreamAsLf()
    {
        Assert.Equal(Signature("a:\n    b\n"), Signature("a:\r\n    b\r\n"));
    }

    [Fact]
    public void Brackets_SuppressNewlineAndIndentationInside()
    {
        Assert.Equal(
            "Identifier:x Assign LBracket Number:1 Comma Number:2 RBracket Plus Number:1 Newline Eof",
            Signature("x = [\n  1,\n  2\n] + 1\n"));
    }

    [Fact]
    public void FileWithoutFinalNewline_IsClosedWithNewlineDedentsAndEof()
    {
        Assert.Equal("Identifier:a Colon Newline Indent Identifier:b Newline Dedent Eof",
            Signature("a:\n    b"));
        Assert.Equal("Eof", Signature(""));
        Assert.Equal("Eof", Signature("# только комментарий\n"));
    }

    // ------------------------------------------------------------ errors

    [Fact]
    public void IndentMismatch_ReportsFileLineAndColumn()
    {
        ScriptDiagnostic diagnostic = SingleDiagnostic("a:\n    b\n  c\n", "кривой.cubic");

        Assert.Equal(ScriptDiagnosticCodes.IndentMismatch, diagnostic.Code);
        Assert.Equal("кривой.cubic", diagnostic.File);
        Assert.Equal(3, diagnostic.Line);
        Assert.Equal(1, diagnostic.Column);
    }

    [Fact]
    public void MixedSpacesAndTabs_AreReported()
    {
        ScriptDiagnostic diagnostic = SingleDiagnostic("a:\n \tb\n", "смесь.cubic");

        Assert.Equal(ScriptDiagnosticCodes.MixedIndentation, diagnostic.Code);
        Assert.Equal(2, diagnostic.Line);
        Assert.Equal(2, diagnostic.Column);
    }

    [Fact]
    public void IndentAtFileRoot_IsLeftToTheParser()
    {
        // The lexer reports no indentation error here: only the grammar knows that a
        // block may open after ":" and nowhere else.
        Assert.Equal("Indent Identifier:x Assign Number:1 Newline Dedent Eof",
            Signature("  x = 1\n"));
    }

    [Fact]
    public void UnterminatedString_IsReportedAtTheOpeningQuote()
    {
        ScriptDiagnostic diagnostic = SingleDiagnostic("x = \"abc\n");

        Assert.Equal(ScriptDiagnosticCodes.UnterminatedString, diagnostic.Code);
        Assert.Equal(1, diagnostic.Line);
        Assert.Equal(5, diagnostic.Column);
    }

    [Fact]
    public void InvalidEscape_IsReportedAtTheBackslash()
    {
        ScriptDiagnostic diagnostic = SingleDiagnostic("\"a\\qb\"");

        Assert.Equal(ScriptDiagnosticCodes.InvalidEscape, diagnostic.Code);
        Assert.Equal(1, diagnostic.Line);
        Assert.Equal(3, diagnostic.Column);
        Assert.Contains("\\q", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownCharacter_IsReportedInPlace()
    {
        ScriptDiagnostic diagnostic = SingleDiagnostic("x = $y\n");

        Assert.Equal(ScriptDiagnosticCodes.UnexpectedCharacter, diagnostic.Code);
        Assert.Equal(1, diagnostic.Line);
        Assert.Equal(5, diagnostic.Column);
    }

    [Fact]
    public void Tokenize_IsIdempotent()
    {
        var lexer = new Lexer("файл.cubic", "x = 1\n");

        IReadOnlyList<Token> first = lexer.Tokenize();
        IReadOnlyList<Token> second = lexer.Tokenize();

        Assert.Same(first, second);
    }
}
