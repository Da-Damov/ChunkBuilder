using System.Text;

namespace ChunkBuilder.Scripting;

/// <summary>
/// JSON Schema files shipped with every preset for autocompletion in external editors
/// (preset-format.md §7). Read-only for the UI; regenerated on save/create.
/// </summary>
public static class PresetSchemas
{
    public const string FolderName = "schemas";
    public const string PresetFileName = "preset.schema.json";
    public const string LayerFileName = "layer.schema.json";

    public static string PresetSchema => """
    {
      "$schema": "http://json-schema.org/draft-07/schema#",
      "$id": "chunkbuilder/preset.schema.json",
      "title": "ChunkBuilder preset.json (v2)",
      "type": "object",
      "required": ["schemaVersion", "id", "name", "layers"],
      "additionalProperties": true,
      "properties": {
        "$schema": { "type": "string" },
        "schemaVersion": { "const": 2 },
        "id": { "type": "string", "pattern": "^[a-z0-9][a-z0-9._-]{0,63}$" },
        "name": { "type": "string", "minLength": 1, "maxLength": 80 },
        "description": { "type": "string", "maxLength": 500, "default": "" },
        "author": { "type": "string", "maxLength": 80, "default": "" },
        "tags": { "type": "array", "maxItems": 20, "items": { "type": "string", "maxLength": 32 } },
        "icon": { "type": ["string", "null"] },
        "seed": { "type": "integer", "default": 12345 },
        "defaultLight": { "type": "integer", "minimum": 0, "maximum": 15, "default": 1 },
        "layers": { "type": "array", "items": { "type": "string" } },
        "run": {
          "type": "object",
          "additionalProperties": true,
          "properties": {
            "overwrite": { "type": "boolean", "default": true },
            "backup": { "enum": ["touched", "none"], "default": "touched" }
          }
        }
      }
    }
    """;

    public static string LayerSchema => """
    {
      "$schema": "http://json-schema.org/draft-07/schema#",
      "$id": "chunkbuilder/layer.schema.json",
      "title": "ChunkBuilder layer.json (v1)",
      "type": "object",
      "required": ["schemaVersion", "id", "name", "steps"],
      "additionalProperties": true,
      "properties": {
        "$schema": { "type": "string" },
        "schemaVersion": { "const": 1 },
        "id": { "type": "string", "pattern": "^[a-z0-9][a-z0-9._-]{0,63}$" },
        "name": { "type": "string", "minLength": 1, "maxLength": 80 },
        "enabled": { "type": "boolean", "default": true },
        "group": { "type": "string", "default": "" },
        "color": { "type": ["string", "null"], "pattern": "^#[0-9a-fA-F]{6}$" },
        "steps": {
          "type": "array",
          "items": {
            "type": "object",
            "required": ["id", "script"],
            "additionalProperties": true,
            "properties": {
              "id": { "type": "string", "pattern": "^[a-z0-9][a-z0-9._-]{0,63}$" },
              "name": { "type": "string", "maxLength": 80 },
              "enabled": { "type": "boolean", "default": true },
              "script": { "type": "string" },
              "generator": { "type": ["string", "null"] },
              "parameters": { "type": "object" }
            }
          }
        },
        "disabledBuilds": { "type": "array", "items": { "type": "string" } }
      }
    }
    """;

    /// <summary>Writes both schema files into &lt;preset&gt;/schemas (atomic, UTF-8 without BOM).</summary>
    public static void WriteTo(string presetRoot)
    {
        if (string.IsNullOrWhiteSpace(presetRoot))
            return;
        string folder = Path.Combine(presetRoot, FolderName);
        Directory.CreateDirectory(folder);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        AtomicFile.WriteAllBytes(Path.Combine(folder, PresetFileName), encoding.GetBytes(PresetSchema));
        AtomicFile.WriteAllBytes(Path.Combine(folder, LayerFileName), encoding.GetBytes(LayerSchema));
    }

    /// <summary>True when both schema files exist (a preset imported without them is still valid).</summary>
    public static bool Exists(string presetRoot)
        => File.Exists(Path.Combine(presetRoot, FolderName, PresetFileName))
           && File.Exists(Path.Combine(presetRoot, FolderName, LayerFileName));
}
