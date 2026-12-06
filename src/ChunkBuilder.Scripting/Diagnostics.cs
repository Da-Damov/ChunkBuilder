using System.Globalization;

namespace ChunkBuilder.Scripting;

public enum ScriptSeverity
{
    Error,
    Warning
}

/// <summary>
/// One compile-time message. File may be a path or an empty string for folder-level
/// problems; line and column are 1-based.
/// </summary>
public sealed record ScriptDiagnostic(
    string File,
    int Line,
    int Column,
    string Code,
    ScriptSeverity Severity,
    string Message)
{
    public string SeverityName => Severity == ScriptSeverity.Error ? "error" : "warning";

    public override string ToString() =>
        File + "(" + Line.ToString(CultureInfo.InvariantCulture) + ","
        + Column.ToString(CultureInfo.InvariantCulture) + "): "
        + SeverityName + " " + Code + ": " + Message;
}

/// <summary>Stable diagnostic codes shared by the CLI, the UI and the tests.</summary>
public static class ScriptDiagnosticCodes
{
    /// <summary>Skeleton stage: compilation is not implemented yet.</summary>
    public const string NotImplemented = "S0000";

    /// <summary>The scripts folder has no .cubic files.</summary>
    public const string ScriptsNotFound = "S0001";

    /// <summary>The scripts folder does not exist.</summary>
    public const string ScriptRootNotFound = "S0002";

    /// <summary>The single entry script file does not exist.</summary>
    public const string EntryFileNotFound = "S0003";

    /// <summary>An explicit recipe file does not exist.</summary>
    public const string RecipeNotFound = "S0004";

    /// <summary>A script file could not be read from disk.</summary>
    public const string ScriptReadFailed = "S0005";

    // ---------------------------------------------------------------- S1: lexer

    /// <summary>Spaces and tabs are mixed inside one indentation prefix.</summary>
    public const string MixedIndentation = "S0100";

    /// <summary>A block opens where the grammar does not allow one; reported by the parser (S2).</summary>
    public const string UnexpectedIndent = "S0101";

    /// <summary>A line's indentation matches no open block.</summary>
    public const string IndentMismatch = "S0102";

    /// <summary>A string literal is not closed on its line.</summary>
    public const string UnterminatedString = "S0110";

    /// <summary>A backslash escape is not one of \\ \" \' \n \t.</summary>
    public const string InvalidEscape = "S0111";

    /// <summary>A character cannot start any token.</summary>
    public const string UnexpectedCharacter = "S0120";

    // ---------------------------------------------------------------- S2: parser

    /// <summary>A token does not fit the grammar at this position.</summary>
    public const string UnexpectedToken = "S0200";

    /// <summary>Only import and declaration are allowed at the top level.</summary>
    public const string ExpectedDeclaration = "S0201";

    /// <summary>The left side of "=" is not a name, member or index.</summary>
    public const string InvalidAssignmentTarget = "S0202";

    /// <summary>After ":" a NEWLINE and an INDENT are required.</summary>
    public const string ExpectedBlock = "S0204";

    /// <summary>A number literal is malformed.</summary>
    public const string InvalidNumberLiteral = "S0205";

    /// <summary>A recipe line must be mode, layers or an instance.</summary>
    public const string RecipeEntryExpected = "S0206";

    /// <summary>A recipe entry is missing its value.</summary>
    public const string MissingRecipeValue = "S0207";

    /// <summary>An expected name is missing.</summary>
    public const string ExpectedName = "S0208";
}
