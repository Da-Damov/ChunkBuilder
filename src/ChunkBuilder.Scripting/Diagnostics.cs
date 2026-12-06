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
}
