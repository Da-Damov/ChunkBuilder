using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder.Scripting;

// ---------------------------------------------------------------------------------------------
// Model of the generation preset (preset-format.md §4, §5, §11, §12).
// A preset is data only: preset.json + .cubic + .bsbuild. The model never executes code and
// never writes a .chunk; compilation lives in PresetCompiler, execution in PresetOperation.
// ---------------------------------------------------------------------------------------------

/// <summary>How a preset is executed: through the cubic script host or the built-in terrain generator.</summary>
public enum PresetRuntime
{
    Scripts,
    Terrain
}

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

/// <summary>Node of a layer: a cubic script instance, an automatically placed .bsbuild or the built-in terrain.</summary>
public enum PresetNodeKind
{
    Script,
    Build,
    Terrain
}

public enum BuildPlacementMode
{
    Random,
    Fixed
}

public enum BuildAnchor
{
    Surface,
    Origin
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
    public const string LayerDuplicate = "preset-layer-duplicate";
    public const string NodeDuplicate = "preset-node-duplicate";
    public const string PathInvalid = "preset-path-invalid";
    public const string FileMissing = "preset-file-missing";
    public const string RecipeReserved = "preset-recipe-reserved";
    public const string RuntimeMixed = "preset-runtime-mixed";
    public const string TerrainMissing = "preset-terrain-missing";
    public const string TerrainDuplicate = "preset-terrain-duplicate";
    public const string TerrainNodeInvalid = "preset-terrain-node-invalid";
    public const string TerrainNotScripts = "preset-terrain-not-scripts";
    public const string DraftMigration = "preset-draft-migration";
    public const string GeneratorMissing = "preset-generator-missing";
    public const string ParameterUnknown = "preset-parameter-unknown";
    public const string BuildInvalid = "preset-build-invalid";
    public const string ScriptInvalid = "preset-script-invalid";
    public const string Empty = "preset-empty";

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

/// <summary>Manifest v1 of a preset folder (preset.json). Unknown fields survive a round-trip.</summary>
public sealed class PresetManifest
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public string? Icon { get; set; }
    public PresetRuntime Runtime { get; set; } = PresetRuntime.Scripts;
    public int Seed { get; set; } = 12345;
    public int DefaultLight { get; set; } = 1;
    public List<PresetLayer> Layers { get; set; } = new();
    public List<string> BuildPool { get; set; } = new();
    public TerrainPresetSettings? Terrain { get; set; }
    public PresetRunSettings Run { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    [JsonIgnore]
    public bool HasScripts => Layers.Count > 0;

    [JsonIgnore]
    public bool HasTerrain => Terrain != null;

    /// <summary>
    /// Repairs null collections of hand-written JSON ("tags": null, "layers": [null],
    /// "nodes": null, ...) so the catalog and the validator never see a null list.
    /// </summary>
    public void Normalize()
    {
        Id ??= "";
        Name ??= "";
        Description ??= "";
        Author ??= "";
        Tags = (Tags ?? new List<string>()).Where(tag => tag != null).ToList();
        Layers = (Layers ?? new List<PresetLayer>()).Where(layer => layer != null).ToList();
        BuildPool = (BuildPool ?? new List<string>()).Where(build => build != null).ToList();
        Run ??= new PresetRunSettings();

        foreach (PresetLayer layer in Layers)
        {
            layer.Id ??= "";
            layer.Name ??= "";
            layer.Builds = (layer.Builds ?? new List<string>()).Where(build => build != null).ToList();
            layer.DisabledBuilds = (layer.DisabledBuilds ?? new List<string>()).Where(build => build != null).ToList();
            layer.Nodes = (layer.Nodes ?? new List<PresetNode>()).Where(node => node != null).ToList();
            foreach (PresetNode node in layer.Nodes)
            {
                node.Id ??= "";
                node.Name ??= "";
                node.Parameters ??= new Dictionary<string, object?>(StringComparer.Ordinal);
            }
        }
    }
}

/// <summary>Ordered group of nodes. Array order is execution order.</summary>
public sealed class PresetLayer
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>Pool of local .bsbuild files of this layer.</summary>
    public List<string> Builds { get; set; } = new();

    /// <summary>Paths from <see cref="Builds"/> switched off in the editor; files and strings stay.</summary>
    public List<string> DisabledBuilds { get; set; } = new();

    public List<PresetNode> Nodes { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>One script instance, one auto-placed build or the built-in terrain generator of a layer.</summary>
public sealed class PresetNode
{
    public string Id { get; set; } = "";
    public PresetNodeKind Kind { get; set; }
    public string Name { get; set; } = "";

    /// <summary>Disabled nodes stay in the JSON but are not compiled (default true for old JSON).</summary>
    public bool Enabled { get; set; } = true;

    // kind = script
    public string? Script { get; set; }
    public string? Generator { get; set; }
    public Dictionary<string, object?> Parameters { get; set; } = new();

    // kind = build
    public string? Build { get; set; }
    public BuildPlacement? Placement { get; set; }

    // kind = terrain
    public TerrainPresetSettings? Terrain { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Placement of an automatically inserted .bsbuild (preset-format.md §7).</summary>
public sealed class BuildPlacement
{
    public BuildPlacementMode Mode { get; set; } = BuildPlacementMode.Random;
    public int ChancePercent { get; set; } = 2;
    public BuildAnchor Anchor { get; set; } = BuildAnchor.Surface;
    public int[] Offset { get; set; } = { 16, 0, 16 };
    public int MinY { get; set; }
    public int MaxY { get; set; } = 31;
    public int Radius { get; set; } = 1;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Parameters of the built-in terrain generator (preset-format.md §5, "Terrain").</summary>
public sealed class TerrainPresetSettings
{
    public GenerationMode Mode { get; set; } = GenerationMode.Terrain;
    public int Seed { get; set; } = 12345;
    public int BaseHeight { get; set; } = 20;
    public int Amplitude { get; set; } = 15;
    public double Frequency { get; set; } = 0.05;
    public int FadeWidth { get; set; } = 8;
    public int FlatHeight { get; set; }
    public int WaterLevel { get; set; }
    public int RiverDepth { get; set; } = 5;
    public int CoalPercent { get; set; } = 30;
    public int IronPercent { get; set; } = 20;
    public int GoldPercent { get; set; } = 10;
    public bool Waterfalls { get; set; } = true;
    public int SunLevel { get; set; } = 1;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Field-by-field equality of two terrain sources (preset-terrain-duplicate).</summary>
    public bool Matches(TerrainPresetSettings? other)
        => other != null
           && Mode == other.Mode
           && Seed == other.Seed
           && BaseHeight == other.BaseHeight
           && Amplitude == other.Amplitude
           && Frequency.Equals(other.Frequency)
           && FadeWidth == other.FadeWidth
           && FlatHeight == other.FlatHeight
           && WaterLevel == other.WaterLevel
           && RiverDepth == other.RiverDepth
           && CoalPercent == other.CoalPercent
           && IronPercent == other.IronPercent
           && GoldPercent == other.GoldPercent
           && Waterfalls == other.Waterfalls
           && SunLevel == other.SunLevel;

    /// <summary>
    /// Builds the terrain request of a run; values are a verbatim port of the old UI.
    /// Explicit seed/sun overrides (CLI or editor) win over <see cref="Seed"/> and
    /// <see cref="SunLevel"/>; manifest.seed/defaultLight are only UI starter values.
    /// </summary>
    public GenerationRequest ToRequest(ChunkSpan span, int? seed = null, int? sunLevel = null,
        bool overwriteExisting = false, bool deleteExisting = false)
    {
        // Same normalization as the old MainForm handlers: Fields is flat without waterfalls,
        // Beautiful has no flat edge height. Manifest values are not "improved" here.
        int amplitude = Mode == GenerationMode.Fields ? 0 : Amplitude;
        int flatHeight = Mode == GenerationMode.Beautiful ? 0 : FlatHeight;
        bool waterfalls = Mode != GenerationMode.Fields && Waterfalls;
        return new GenerationRequest
        {
            Span = span,
            Mode = Mode,
            Seed = seed ?? Seed,
            BaseHeight = BaseHeight,
            Amplitude = amplitude,
            Frequency = Frequency,
            FadeWidth = FadeWidth,
            FlatHeight = flatHeight,
            WaterLevel = WaterLevel,
            RiverDepth = RiverDepth,
            CoalPercent = CoalPercent,
            IronPercent = IronPercent,
            GoldPercent = GoldPercent,
            Waterfalls = waterfalls,
            SunLevel = sunLevel ?? SunLevel,
            OverwriteExisting = overwriteExisting,
            DeleteExisting = deleteExisting
        };
    }
}

/// <summary>Run defaults stored in the manifest (preset-format.md §5).</summary>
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
    public PresetRuntime Runtime { get; init; }
    public DateTime LastWriteUtc { get; init; }

    /// <summary>No enabled layer with enabled nodes (the run is unavailable).</summary>
    public bool IsEmpty { get; init; }

    public bool IsBroken { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
}

/// <summary>Light catalog entry of one preset folder (preset-format.md §11).</summary>
public sealed class PresetEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public PresetRuntime Runtime { get; init; }
    public PresetSource Source { get; init; }
    public string FolderPath { get; init; } = "";
    public int SchemaVersion { get; init; }
    public string? ShadowedBy { get; init; }
    public bool IsBroken { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();

    [JsonIgnore]
    public string NameOrFolder => string.IsNullOrEmpty(Name) ? System.IO.Path.GetFileName(FolderPath) : Name;
}

/// <summary>Full load result of one preset folder.</summary>
public sealed class PresetLoadResult
{
    public PresetEntry Entry { get; init; } = new();
    public PresetManifest? Manifest { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();

    /// <summary>Schema is newer than this build supports: the preset opens read-only.</summary>
    public bool ReadOnly { get; init; }

    public bool Ok => Manifest != null && !Diagnostics.Any(d => d.Severity == PresetSeverity.Error);
}
