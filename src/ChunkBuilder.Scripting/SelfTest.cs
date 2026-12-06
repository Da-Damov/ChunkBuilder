namespace ChunkBuilder.Scripting;

/// <summary>
/// Headless checks of the scripting project, composed into the CLI self-test.
/// Uses only synthetic folders (TestWorld) and never an actual game world.
/// </summary>
public static partial class ScriptSelfTest
{
    public static string Run()
    {
        string lexer = CheckLexer();
        if (lexer != "ok")
            return lexer;

        using TestWorld root = TestWorld.Create("cubic", seed: null);

        ScriptCompileResult empty = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (empty.Ok || empty.Program != null)
            return "cubic: пустая папка не должна компилироваться";
        if (empty.Diagnostics.Count != 1 || empty.Diagnostics[0].Code != ScriptDiagnosticCodes.ScriptsNotFound)
            return "cubic: код ошибки пустой папки";

        ScriptCompileResult missing = ScriptCompiler.Compile(
            new ScriptCompileOptions { ScriptRoot = Path.Combine(root.Root, "нет-такой-папки") });
        if (missing.Ok || missing.Diagnostics.Count != 1
            || missing.Diagnostics[0].Code != ScriptDiagnosticCodes.ScriptRootNotFound)
            return "cubic: код ошибки отсутствующей папки";

        string script = Path.Combine(root.Root, "пещеры.cubic");
        File.WriteAllText(script, "x = \"незакрытая\n");
        ScriptCompileResult broken = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (broken.Ok || broken.Program != null)
            return "cubic: скрипт с ошибкой лексера не должен компилироваться";
        if (broken.Diagnostics.Count != 1
            || broken.Diagnostics[0].Code != ScriptDiagnosticCodes.UnterminatedString
            || broken.Diagnostics[0].Line != 1 || broken.Diagnostics[0].Column != 5
            || !broken.Diagnostics[0].File.EndsWith("пещеры.cubic", StringComparison.Ordinal))
            return "cubic: диагностика лексера через компилятор";

        File.WriteAllText(script, "функция пещеры(чанк):\n    вернуть\n");
        ScriptCompileResult pending = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (pending.Ok || pending.Program != null)
            return "cubic: скелет не должен компилировать скрипт";
        if (pending.Diagnostics.Count != 1
            || pending.Diagnostics[0].Code != ScriptDiagnosticCodes.NotImplemented
            || !pending.Diagnostics[0].File.EndsWith("пещеры.cubic", StringComparison.Ordinal))
            return "cubic: диагностика скелета";

        var diagnostic = new ScriptDiagnostic("файл.cubic", 3, 7, "S0100", ScriptSeverity.Error, "текст");
        if (!diagnostic.ToString().Contains("файл.cubic(3,7): error S0100: текст", StringComparison.Ordinal))
            return "cubic: формат диагностики";

        SourceSpan span = SourceSpan.Single(2, 5);
        var token = new Token(TokenKind.Identifier, "чанк", span);
        if (token.Kind != TokenKind.Identifier || token.Text != "чанк" || span.EndColumn != 6)
            return "cubic: токен";

        return "ok";
    }
}
