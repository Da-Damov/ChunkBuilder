using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder.Scripting;

// ---------------------------------------------------------------------------------------------
// Model of the generation preset v2 (preset-format.md §3..§5, §11, §12).
// A preset is data only: preset.json + layer.json + .cubic + .bsbuild. The model never executes
// code and never writes a .chunk; compilation lives in PresetCompiler, execution in
// PresetOperation.
// ---------------------------------------------------------------------------------------------

/// <summary>Where a preset folder comes from: the shipped application folder or the data root.</summary>
public enum PresetSource
{
    BuiltIn,
    User
}

public enum PresetSeverity
{
    Warning,
    Error
}

public enum PresetBackupMode
{
    Touched,
    None
}

/// <summary>Stable diagnostic codes of preset loading, validation and compilation.</summary>
public static class PresetDiagnosticCodes
{
    public const string ManifestMissing = "preset-manifest-missing";
    public const string JsonInvalid = "preset-json-invalid";
    public const string SchemaUnsupported = "preset-schema-unsupported";
    public const string FieldInvalid = "preset-field-invalid";
    public const string IdInvalid = "preset-id-invalid";
    public const string IdDuplicate = "preset-id-duplicate";
    public const string NameDuplicate = "preset-name-duplicate";

    public const string LayerMissing = "preset-layer-missing";
    public const string LayerInvalid = "preset-layer-invalid";
    public const string LayerDuplicate = "preset-layer-duplicate";
    public const string LayerIdDuplicate = "preset-layer-id-duplicate";
    public const string LayerMismatch = "preset-layer-mismatch";
    public const string StepDuplicate = "preset-step-duplicate";

    public const string PathInvalid = "preset-path-invalid";
    public const string FileMissing = "preset-file-missing";
    public const string SharedPathInvalid = "preset-shared-path-invalid";
    public const string SharedFileMissing = "preset-shared-file-missing";

    public const string ScriptInvalid = "preset-script-invalid";
    public const string GeneratorMissing = "preset-generator-missing";
    public const string ParameterUnknown = "preset-parameter-unknown";
    public const string BuildInvalid = "preset-build-invalid";

    public const string ReservedName = "preset-reserved-name";
    public const string Empty = "preset-empty";
    public const string V1Legacy = "preset-v1-legacy";
    public const string Migration = "preset-migration";
    public const string DraftMigration = "preset-draft-migration";

    // ScriptCompiler-level codes used while compiling a preset.
    public const string RecipeConflict = "preset-recipe-conflict";
    public const string ModuleDuplicate = "preset-module-duplicate";
}

/// <summary>One message of the preset pipeline. Path/line/column point into the preset folder.</summary>
public sealed record PresetDiagnostic(
    string Code,
    PresetSeverity Severity,
    string Message,
    string Path = "",
    int Line = 0,
    int Column = 0)
{
    public override string ToString()
    {
        string where = string.IsNullOrEmpty(Path)
            ? ""
            : Path + (Line > 0 ? "(" + Line + "," + Column + ")" : "") + ": ";
        return where + (Severity == PresetSeverity.Error ? "error " : "warning ") + Code + ": " + Message;
    }
}

/// <summary>
/// Thin index of a preset folder (preset.json, preset-format.md §4). Order of
/// <see cref="Layers"/> is the execution order; contents live in each layer.json.
/// Unknown fields survive a round-trip.
/// </summary>
public sealed class PresetManifest
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public string? Icon { get; set; }
    public int Seed { get; set; } = 12345;
    public int DefaultLight { get; set; } = 1;

    /// <summary>Relative folders of the layers, in execution order (preset-format.md §4).</summary>
    public List<string> Layers { get; set; } = new();

    public PresetRunSettings Run { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>The file is an old v1 preset: read-only, only migration is allowed.</summary>
    [JsonIgnore]
    public bool IsLegacyV1 { get; set; }

    /// <summary>Layers read by <see cref="PresetLoader"/>; never serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<PresetLayerEntry> LoadedLayers { get; set; } = Array.Empty<PresetLayerEntry>();

    /// <summary>
    /// Repairs null collections of hand-written JSON ("tags": null, "layers": [null], ...)
    /// so the catalog and the validator never see a null list.
    /// </summary>
    public void Normalize()
    {
        Id ??= "";
        Name ??= "";
        Description ??= "";
        Author ??= "";
        Tags = (Tags ?? new List<string>()).Where(tag => tag != null).ToList();
        Layers = (Layers ?? new List<string>()).Where(layer => layer != null).ToList();
        Run ??= new PresetRunSettings();
        if (SchemaVersion == 0 && !IsLegacyV1)
            SchemaVersion = CurrentSchemaVersion;
    }

    [JsonIgnore]
    public bool HasEnabledSteps => LoadedLayers.Any(entry => entry.Layer is { Enabled: true } layer
        && layer.Steps.Any(step => step.Enabled));
}

/// <summary>Passport and steps of one layer folder (layer.json, preset-format.md §5).</summary>
public sealed class PresetLayerFile
{
    public const int CurrentSchemaVersion = 1;
    public const string FileName = "layer.json";

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>Visual group title; not nesting.</summary>
    public string Group { get; set; } = "";

    /// <summary>#rrggbb, presentation only.</summary>
    public string? Color { get; set; }

    /// <summary>Steps of the layer in execution order.</summary>
    public List<PresetLayerStep> Steps { get; set; } = new();

    /// <summary>Paths from builds/ switched off in the editor; files stay on disk.</summary>
    public List<string> DisabledBuilds { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public void Normalize()
    {
        Id ??= "";
        Name ??= "";
        Group ??= "";
        Steps = (Steps ?? new List<PresetLayerStep>()).Where(step => step != null).ToList();
        DisabledBuilds = (DisabledBuilds ?? new List<string>()).Where(path => path != null).ToList();
        foreach (PresetLayerStep step in Steps)
            step.Normalize();
    }
}

/// <summary>One script instance of a layer (preset-format.md §5, "Step").</summary>
public sealed class PresetLayerStep
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>scripts/... of the layer or shared/scripts/... of the preset.</summary>
    public string Script { get; set; } = "";

    /// <summary>@генератор name; required only when the file has several generators.</summary>
    public string? Generator { get; set; }

    public Dictionary<string, object?> Parameters { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public void Normalize()
    {
        Id ??= "";
        Name ??= "";
        Script ??= "";
        Parameters ??= new Dictionary<string, object?>(StringComparer.Ordinal);
    }
}

/// <summary>Loaded layer: folder relative to the preset root plus its parsed layer.json.</summary>
public sealed class PresetLayerEntry
{
    /// <summary>Relative path from preset.json.layers, '/'-separated.</summary>
    public string FolderPath { get; init; } = "";

    /// <summary>Absolute folder on disk.</summary>
    public string AbsoluteFolderPath { get; init; } = "";

    public PresetLayerFile? Layer { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
}

/// <summary>Run defaults stored in the manifest (preset-format.md §4).</summary>
public sealed class PresetRunSettings
{
    /// <summary>Overwrite existing chunks; on for every preset without an explicit "run".</summary>
    public bool Overwrite { get; set; } = true;

    /// <summary>Always touched in the editor; "none" only survives from old JSON.</summary>
    public PresetBackupMode Backup { get; set; } = PresetBackupMode.Touched;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Light catalog entry of one draft folder &lt;data-root&gt;/.draft/&lt;id&gt; (preset-format.md §11).</summary>
public sealed class PresetDraftInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string FolderPath { get; init; } = "";
    public DateTime LastWriteUtc { get; init; }

    /// <summary>No enabled layer with enabled steps (the run is unavailable).</summary>
    public bool IsEmpty { get; init; }

    public bool IsBroken { get; init; }
    public bool IsLegacyV1 { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
}

/// <summary>Light catalog entry of one preset folder (preset-format.md §11).</summary>
public sealed class PresetEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public PresetSource Source { get; init; }
    public string FolderPath { get; init; } = "";
    public int SchemaVersion { get; init; }
    public string? ShadowedBy { get; init; }
    public bool IsBroken { get; init; }
    public bool IsLegacyV1 { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();

    [JsonIgnore]
    public string NameOrFolder => string.IsNullOrEmpty(Name) ? System.IO.Path.GetFileName(FolderPath) : Name;
}

/// <summary>Full load result of one preset folder.</summary>
public sealed class PresetLoadResult
{
    public PresetEntry Entry { get; init; } = new();
    public PresetManifest? Manifest { get; init; }
    public IReadOnlyList<PresetLayerEntry> Layers { get; init; } = Array.Empty<PresetLayerEntry>();
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();

    /// <summary>Schema is newer than this build supports or the preset is v1: opens read-only.</summary>
    public bool ReadOnly { get; init; }

    public bool Ok => Manifest != null && !Diagnostics.Any(d => d.Severity == PresetSeverity.Error);
}
