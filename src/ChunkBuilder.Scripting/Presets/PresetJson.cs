using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder.Scripting;

/// <summary>
/// JSON of preset.json and layer.json: camelCase on write, case-insensitive names, comments and
/// trailing commas allowed on read, unknown fields preserved through JsonExtensionData
/// (preset-format.md §4, §5, §13). Numbers use the invariant culture through System.Text.Json.
/// </summary>
public static class PresetJson
{
    public const string FileName = "preset.json";

    public static readonly JsonSerializerOptions ReadOptions = Create(write: false);
    public static readonly JsonSerializerOptions WriteOptions = Create(write: true);

    static JsonSerializerOptions Create(bool write)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = write,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.Converters.Add(new PresetLiteralConverter());
        return options;
    }

    /// <summary>Reads and parses preset.json. A missing or broken file is a diagnostic, not an exception.</summary>
    public static bool TryReadManifest(string path, out PresetManifest? manifest,
        out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        manifest = null;
        var messages = new List<PresetDiagnostic>();
        if (!File.Exists(path))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.ManifestMissing, PresetSeverity.Error,
                "В папке нет preset.json.", path));
            diagnostics = messages;
            return false;
        }

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.JsonInvalid, PresetSeverity.Error,
                "Не удалось прочитать preset.json: " + exception.Message, path));
            diagnostics = messages;
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (JsonException exception)
        {
            int line = (int)(exception.LineNumber ?? 0) + 1;
            int column = (int)(exception.BytePositionInLine ?? 0) + 1;
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.JsonInvalid, PresetSeverity.Error,
                "preset.json не разбирается: " + exception.Message, path, line, column));
            diagnostics = messages;
            return false;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.JsonInvalid, PresetSeverity.Error,
                    "preset.json должен быть объектом.", path));
                diagnostics = messages;
                return false;
            }

            bool legacy = LooksLikeLegacyV1(root);
            string source = legacy ? WithoutProperty(root, "layers") : text;
            try
            {
                manifest = JsonSerializer.Deserialize<PresetManifest>(source, ReadOptions);
            }
            catch (JsonException exception)
            {
                int line = (int)(exception.LineNumber ?? 0) + 1;
                int column = (int)(exception.BytePositionInLine ?? 0) + 1;
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.JsonInvalid, PresetSeverity.Error,
                    "preset.json не разбирается: " + exception.Message, path, line, column));
                diagnostics = messages;
                return false;
            }

            if (manifest == null)
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.JsonInvalid, PresetSeverity.Error,
                    "preset.json пуст.", path));
                diagnostics = messages;
                return false;
            }

            if (legacy)
            {
                manifest.IsLegacyV1 = true;
                if (manifest.SchemaVersion <= 0)
                    manifest.SchemaVersion = 1;
            }

            manifest.Normalize();
        }

        diagnostics = messages;
        return true;
    }

    /// <summary>Reads and parses layer.json of one layer folder (preset-format.md §5).</summary>
    public static bool TryReadLayer(string path, out PresetLayerFile? layer,
        out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        layer = null;
        var messages = new List<PresetDiagnostic>();
        if (!File.Exists(path))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.LayerInvalid, PresetSeverity.Error,
                "В папке слоя нет layer.json.", path));
            diagnostics = messages;
            return false;
        }

        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.LayerInvalid, PresetSeverity.Error,
                "Не удалось прочитать layer.json: " + exception.Message, path));
            diagnostics = messages;
            return false;
        }

        try
        {
            layer = JsonSerializer.Deserialize<PresetLayerFile>(text, ReadOptions);
        }
        catch (JsonException exception)
        {
            int line = (int)(exception.LineNumber ?? 0) + 1;
            int column = (int)(exception.BytePositionInLine ?? 0) + 1;
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.LayerInvalid, PresetSeverity.Error,
                "layer.json не разбирается: " + exception.Message, path, line, column));
            diagnostics = messages;
            return false;
        }

        if (layer == null)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.LayerInvalid, PresetSeverity.Error,
                "layer.json пуст.", path));
            diagnostics = messages;
            return false;
        }

        layer.Normalize();
        diagnostics = messages;
        return true;
    }

    public static string Serialize(PresetManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.Serialize(manifest, WriteOptions);
    }

    public static string SerializeLayer(PresetLayerFile layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return JsonSerializer.Serialize(layer, WriteOptions);
    }

    /// <summary>Writes preset.json atomically (temp file + move, never a half-written manifest).</summary>
    public static void Save(string path, PresetManifest manifest)
    {
        byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(Serialize(manifest));
        AtomicFile.WriteAllBytes(path, bytes);
    }

    /// <summary>Writes layer.json atomically.</summary>
    public static void SaveLayer(string path, PresetLayerFile layer)
    {
        byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(SerializeLayer(layer));
        AtomicFile.WriteAllBytes(path, bytes);
    }

    /// <summary>
    /// A v1 manifest has inline layer objects, a runtime/terrain block or schemaVersion 1.
    /// v2 layers are plain strings (preset-format.md §4, §13).
    /// </summary>
    static bool LooksLikeLegacyV1(JsonElement root)
    {
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (property.Name.Equals("runtime", StringComparison.OrdinalIgnoreCase)
                || property.Name.Equals("terrain", StringComparison.OrdinalIgnoreCase)
                || property.Name.Equals("buildPool", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (property.Name.Equals("layers", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                        return true;
                    if (item.ValueKind != JsonValueKind.String)
                        return true;
                    break;
                }
            }

            if (property.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Number
                && property.Value.TryGetInt32(out int version)
                && version < PresetManifest.CurrentSchemaVersion)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Serializes the root object without one property (used to read v1 metadata as v2).</summary>
    static string WithoutProperty(JsonElement root, string name)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    continue;
                writer.WritePropertyName(property.Name);
                property.Value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>
/// Converts JSON literals to the CLR values used by the script host: long/double, string,
/// bool, null, List&lt;object?&gt;, Dictionary&lt;string, object?&gt; (ordinal keys).
/// </summary>
public sealed class PresetLiteralConverter : JsonConverter<object?>
{
    public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => ReadValue(ref reader);

    static object? ReadValue(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.True:
                return true;
            case JsonTokenType.False:
                return false;
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                if (reader.TryGetInt64(out long integer))
                    return integer;
                return reader.GetDouble();
            case JsonTokenType.StartArray:
            {
                var list = new List<object?>();
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray)
                        return list;
                    list.Add(ReadValue(ref reader));
                }

                throw new JsonException("Незакрытый массив.");
            }
            case JsonTokenType.StartObject:
            {
                var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndObject)
                        return dict;
                    string key = reader.GetString() ?? "";
                    reader.Read();
                    dict[key] = ReadValue(ref reader);
                }

                throw new JsonException("Незакрытый объект.");
            }
            default:
                throw new JsonException("Неподдерживаемое значение JSON: " + reader.TokenType + ".");
        }
    }

    public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
        => WriteValue(writer, value, options);

    static void WriteValue(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case double number:
                writer.WriteNumberValue(number);
                break;
            case float number:
                writer.WriteNumberValue(number);
                break;
            case JsonElement element:
                element.WriteTo(writer);
                break;
            case IReadOnlyDictionary<string, object?> dict:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, object?> pair in dict.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(pair.Key);
                    WriteValue(writer, pair.Value, options);
                }

                writer.WriteEndObject();
                break;
            case IReadOnlyList<object?> list:
                writer.WriteStartArray();
                foreach (object? item in list)
                    WriteValue(writer, item, options);
                writer.WriteEndArray();
                break;
            default:
                JsonSerializer.Serialize(writer, value, value.GetType(), options);
                break;
        }
    }
}
