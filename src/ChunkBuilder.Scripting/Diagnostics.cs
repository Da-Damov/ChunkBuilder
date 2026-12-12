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

    // ---------------------------------------------------------------- S3: resolver

    /// <summary>An import points to a file that does not exist.</summary>
    public const string ImportNotFound = "S0300";

    /// <summary>An import escapes the scripts root.</summary>
    public const string ImportOutsideRoot = "S0301";

    /// <summary>Imports form a cycle.</summary>
    public const string ImportCycle = "S0302";

    /// <summary>Two generators of one module share a name.</summary>
    public const string DuplicateGenerator = "S0303";

    /// <summary>A recipe instance references an unknown generator.</summary>
    public const string UnknownGenerator = "S0304";

    /// <summary>A recipe passes a parameter the generator does not declare.</summary>
    public const string UnknownParameter = "S0305";

    /// <summary>A layers entry is not a string or repeats a layer.</summary>
    public const string InvalidLayer = "S0306";

    /// <summary>Two recipe instances share a name.</summary>
    public const string DuplicateInstance = "S0307";

    /// <summary>A parameter override has the wrong type.</summary>
    public const string ParameterTypeMismatch = "S0308";

    /// <summary>The recipe is malformed at the semantic level.</summary>
    public const string InvalidRecipe = "S0309";

    /// <summary>A @generator marks a declaration with the wrong shape.</summary>
    public const string InvalidGeneratorSignature = "S0310";

    /// <summary>A parameter default is not a literal.</summary>
    public const string InvalidParameterDefault = "S0311";

    /// <summary>A decorator argument has the wrong value or type.</summary>
    public const string InvalidDecoratorArgument = "S0312";

    /// <summary>One declaration declares a parameter twice.</summary>
    public const string DuplicateParameter = "S0313";

    /// <summary>A decorator argument is not one of layer/order/radius/isolated/state.</summary>
    public const string UnknownDecoratorArgument = "S0314";

    /// <summary>An instance uses a layer that is missing from the recipe list (appended).</summary>
    public const string LayerNotInRecipe = "S0315";

    // ---------------------------------------------------------------- S4: interpreter

    /// <summary>Generic runtime failure.</summary>
    public const string RuntimeError = "S0400";

    /// <summary>An operand has the wrong type.</summary>
    public const string TypeError = "S0401";

    /// <summary>Division or modulo by zero.</summary>
    public const string DivisionByZero = "S0402";

    /// <summary>A name is not defined.</summary>
    public const string UndefinedName = "S0403";

    /// <summary>A member or method does not exist on the value.</summary>
    public const string UndefinedMember = "S0404";

    /// <summary>List/string index is out of range or a key is missing.</summary>
    public const string IndexOutOfRange = "S0405";

    /// <summary>The value is not callable.</summary>
    public const string NotCallable = "S0406";

    /// <summary>Recursion is too deep.</summary>
    public const string RecursionLimit = "S0407";

    /// <summary>Wrong number or names of arguments.</summary>
    public const string ArgumentError = "S0408";

    /// <summary>A value cannot be iterated by "для".</summary>
    public const string InvalidIteration = "S0409";

    /// <summary>"вернуть" outside a function.</summary>
    public const string ReturnOutsideFunction = "S0410";

    /// <summary>A value or its part cannot be assigned.</summary>
    public const string InvalidAssignment = "S0411";

    // ---------------------------------------------------------------- S5: chunk host

    /// <summary>A write lands outside the instance radius window.</summary>
    public const string OutsideWindow = "S0500";

    /// <summary>A block/item/build name is unknown (nearest name is suggested).</summary>
    public const string UnknownName = "S0501";

    /// <summary>A local coordinate is not an integer or overflows the world coordinate range.</summary>
    public const string InvalidCoordinate = "S0502";

    /// <summary>A light level is outside 0..15.</summary>
    public const string InvalidLight = "S0503";

    /// <summary>A build archive cannot be read or is outside the scripts root.</summary>
    public const string InvalidBuild = "S0504";

    /// <summary>A chest contents value is not a valid item count.</summary>
    public const string InvalidChest = "S0505";

    /// <summary>A sign text is not a string.</summary>
    public const string InvalidSign = "S0506";
}
