using System;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class DiagnosticsTests
{
    [Fact]
    public void Diagnostic_FormatsFilePositionCodeAndMessage()
    {
        var diagnostic = new ScriptDiagnostic("путь/файл.cubic", 12, 4, "S0100", ScriptSeverity.Warning, "сообщение");

        Assert.Equal("warning", diagnostic.SeverityName);
        Assert.Equal("путь/файл.cubic(12,4): warning S0100: сообщение", diagnostic.ToString());
    }

    [Fact]
    public void SourceSpan_SingleIsOneColumnWide()
    {
        SourceSpan span = SourceSpan.Single(line: 2, column: 5);

        Assert.Equal(new SourceSpan(2, 5, 2, 6), span);
        Assert.Equal("2:5", span.ToString());
    }

    [Fact]
    public void Token_KeepsKindTextAndSpan()
    {
        var token = new Token(TokenKind.Function, "функция", SourceSpan.At(1, 1));

        Assert.Equal(TokenKind.Function, token.Kind);
        Assert.Equal("функция", token.Text);
        Assert.Equal(SourceSpan.At(1, 1), token.Span);
    }
}
