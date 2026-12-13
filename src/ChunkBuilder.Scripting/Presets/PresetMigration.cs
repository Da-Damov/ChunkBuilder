using System.Text;
using System.Text.Json;

namespace ChunkBuilder.Scripting;

/// <summary>
/// v1 → v2 migration into a draft (preset-format.md §13). The source preset is never modified:
/// inline layers/nodes become layer folders, scripts/builds are copied into the layers, every
/// other asset is preserved under shared/. Terrain presets are kept as legacy until the SF5
/// cubic templates exist; the migration only reports this with a warning.
/// </summary>
public static class PresetMigration
{
    /// <summary>Migrates one v1 preset folder into a new v2 folder. Returns false on a hard error.</summary>
    public static bool MigrateV1ToFolder(string sourceFolder, string targetFolder,
        List<PresetDiagnostic> messages)
    {
        ArgumentNullException.ThrowIfNull(sourceFolder);
        ArgumentNullException.ThrowIfNull(targetFolder);
        ArgumentNullException.ThrowIfNull(messages);

        string source = Path.GetFullPath(sourceFolder);
        string target = Path.GetFullPath(targetFolder);
        string manifestPath = Path.Combine(source, PresetJson.FileName);
        if (!File.Exists(manifestPath))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration, PresetSeverity.Error,
                "Нет preset.json для миграции: " + source, source));
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(manifestPath, Encoding.UTF8),
                new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration, PresetSeverity.Error,
                "preset.json не разбирается при миграции: " + exception.Message, manifestPath));
            return false;
        }

        try
        {
            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration, PresetSeverity.Error,
                        "preset.json v1 должен быть объектом.", manifestPath));
                    return false;
                }

                Directory.CreateDirectory(target);

                // 1. Preserve every asset. Referenced files are copied into layers below as well;
                //    the shared copy is the safety net for a "no asset is lost" migration.
                CopyUnreferencedAssets(source, target, messages);

                var manifest = new PresetManifest
                {
                    SchemaVersion = PresetManifest.CurrentSchemaVersion,
                    Id = Text(root, "id") ?? "preset",
                    Name = Text(root, "name") ?? "Пресет",
                    Description = Text(root, "description") ?? "",
                    Author = Text(root, "author") ?? "",
                    Seed = Int(root, "seed") ?? 12345,
                    DefaultLight = Int(root, "defaultLight") ?? 1,
                    Tags = StringArray(root, "tags"),
                    Icon = Text(root, "icon"),
                    Run = new PresetRunSettings
                    {
                        Overwrite = Bool(root, "run", "overwrite") ?? true,
                        Backup = IsNone(Text(root, "run", "backup")) ? PresetBackupMode.None : PresetBackupMode.Touched
                    }
                };

                string? icon = manifest.Icon;
                if (!string.IsNullOrWhiteSpace(icon)
                    && PresetPaths.TryResolveInside(source, icon, out string iconFull, out _)
                    && File.Exists(iconFull))
                {
                    string iconTarget = Path.Combine(target, icon.Replace('\\', '/'));
                    Directory.CreateDirectory(Path.GetDirectoryName(iconTarget)!);
                    File.Copy(iconFull, iconTarget, overwrite: true);
                }

                // 2. Layers: nodes(kind=script) → steps; builds → builds/ + warning; terrain → warning.
                var layerPaths = new List<string>();
                int layerIndex = 0;
                foreach (JsonElement layerNode in Array(root, "layers"))
                {
                    if (layerNode.ValueKind != JsonValueKind.Object)
                        continue;
                    layerIndex++;
                    string layerId = Text(layerNode, "id") ?? ("layer" + layerIndex.ToString(
                        System.Globalization.CultureInfo.InvariantCulture));
                    string folderName = layerIndex.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)
                        + "-" + SafeName(layerId);
                    string relative = "layers/" + folderName;
                    string layerFolder = Path.Combine(target, "layers", folderName);
                    Directory.CreateDirectory(Path.Combine(layerFolder, "scripts"));
                    Directory.CreateDirectory(Path.Combine(layerFolder, "builds"));

                    var layerFile = new PresetLayerFile
                    {
                        SchemaVersion = PresetLayerFile.CurrentSchemaVersion,
                        Id = layerId,
                        Name = Text(layerNode, "name") ?? layerId,
                        Enabled = Bool(layerNode, "enabled") ?? true,
                        Group = Text(layerNode, "group") ?? "",
                        Color = Text(layerNode, "color")
                    };

                    int stepIndex = 0;
                    foreach (JsonElement node in Array(layerNode, "nodes"))
                    {
                        if (node.ValueKind != JsonValueKind.Object)
                            continue;
                        stepIndex++;
                        string nodeId = Text(node, "id") ?? ("step" + stepIndex.ToString(
                            System.Globalization.CultureInfo.InvariantCulture));
                        string kind = Text(node, "kind") ?? (Text(node, "script") != null ? "script" : "");
                        if (kind.Equals("terrain", StringComparison.OrdinalIgnoreCase))
                        {
                            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration,
                                PresetSeverity.Warning,
                                "Terrain-узел не перенесён в слой: чистый cubic-шаблон появится в SF5.",
                                manifestPath));
                            continue;
                        }

                        if (kind.Equals("build", StringComparison.OrdinalIgnoreCase))
                        {
                            string? build = Text(node, "build");
                            if (build != null)
                            {
                                CopyIntoLayer(source, layerFolder, "builds", build, messages);
                                layerFile.DisabledBuilds.Add("builds/" + Path.GetFileName(build.Replace('\\', '/')));
                            }

                            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration,
                                PresetSeverity.Warning,
                                "Постройка «" + nodeId + "» перенесена в builds/ без шага размещения; "
                                + "видимый placement-скрипт появится в SF5.", manifestPath));
                            continue;
                        }

                        string? script = Text(node, "script");
                        if (string.IsNullOrWhiteSpace(script))
                            continue;
                        string copied = CopyIntoLayer(source, layerFolder, "scripts", script, messages);
                        layerFile.Steps.Add(new PresetLayerStep
                        {
                            Id = nodeId,
                            Name = Text(node, "name") ?? nodeId,
                            Enabled = Bool(node, "enabled") ?? true,
                            Script = copied,
                            Generator = Text(node, "generator"),
                            Parameters = ReadParameters(node)
                        });
                    }

                    // v1 layer build pool: keep assets and disabled flags.
                    foreach (string build in StringArray(layerNode, "builds"))
                    {
                        CopyIntoLayer(source, layerFolder, "builds", build, messages);
                        layerFile.DisabledBuilds.Add("builds/" + Path.GetFileName(build.Replace('\\', '/')));
                    }

                    layerFile.Normalize();
                    PresetJson.SaveLayer(Path.Combine(layerFolder, PresetLayerFile.FileName), layerFile);
                    layerPaths.Add(relative);
                }

                if (!Array(root, "layers").Any() && HasTerrain(root))
                {
                    messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration, PresetSeverity.Warning,
                        "Terrain-пресет перенесён без слоя рельефа: чистый cubic-шаблон появится в SF5.",
                        manifestPath));
                }

                manifest.Layers = layerPaths;
                manifest.Normalize();
                PresetJson.Save(Path.Combine(target, PresetJson.FileName), manifest);
                PresetSchemas.WriteTo(target);
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration, PresetSeverity.Warning,
                    "Пресет мигрирован в v2: слоёв " + layerPaths.Count.ToString(
                        System.Globalization.CultureInfo.InvariantCulture) + ".", target));
                return true;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration, PresetSeverity.Error,
                "Миграция не удалась: " + exception.Message, target));
            return false;
        }
    }

    static void CopyUnreferencedAssets(string source, string target, List<PresetDiagnostic> messages)
    {
        foreach (string file in PresetPaths.EnumerateFiles(source))
        {
            string relative = Path.GetRelativePath(source, file).Replace('\\', '/');
            if (relative.Equals(PresetJson.FileName, StringComparison.OrdinalIgnoreCase))
                continue;
            string destination = Path.Combine(target, "shared", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            try
            {
                File.Copy(file, destination, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration, PresetSeverity.Warning,
                    "Ассет не скопирован в shared/: " + relative + ": " + exception.Message, file));
            }
        }
    }

    /// <summary>Copies a v1 preset-relative script/build into a layer folder and returns its layer path.</summary>
    static string CopyIntoLayer(string source, string layerFolder, string kind, string relative,
        List<PresetDiagnostic> messages)
    {
        string fileName = Path.GetFileName((relative ?? "").Replace('\\', '/'));
        if (fileName.Length == 0)
            fileName = kind + ".cubic";
        string destinationRelative = kind + "/" + fileName;
        string destination = Path.Combine(layerFolder, destinationRelative);
        if (!PresetPaths.TryResolveInside(source, relative, out string full, out string error))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid,
                PresetSeverity.Error, "Ассет миграции: " + error, relative));
            return destinationRelative;
        }

        if (!File.Exists(full))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FileMissing,
                PresetSeverity.Error, "Ассет миграции не найден: " + relative, full ?? ""));
            return destinationRelative;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (!File.Exists(destination))
                File.Copy(full, destination);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Migration, PresetSeverity.Warning,
                "Ассет не скопирован в слой: " + relative + ": " + exception.Message, full));
        }

        return destinationRelative;
    }

    static string SafeName(string id)
    {
        var builder = new StringBuilder(id.Length);
        foreach (char c in id)
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-');
        string name = builder.ToString().Trim('-', '.', '_');
        return name.Length == 0 ? "layer" : name;
    }

    static bool HasTerrain(JsonElement root)
        => Get(root, "terrain") != null
           || (Text(root, "runtime")?.Equals("terrain", StringComparison.OrdinalIgnoreCase) ?? false)
           || Array(root, "layers").Any(layer => layer.ValueKind == JsonValueKind.Object
               && Array(layer, "nodes").Any(node => node.ValueKind == JsonValueKind.Object
                   && (Text(node, "kind")?.Equals("terrain", StringComparison.OrdinalIgnoreCase) ?? false)));

    static bool IsNone(string? backup)
        => backup != null && backup.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    static JsonElement? Get(JsonElement element, params string[] path)
    {
        JsonElement? current = element;
        foreach (string name in path)
        {
            if (current is not { ValueKind: JsonValueKind.Object } obj)
                return null;
            current = null;
            foreach (JsonProperty property in obj.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    current = property.Value;
                    break;
                }
            }

            if (current == null)
                return null;
        }

        return current;
    }

    static string? Text(JsonElement element, params string[] path)
    {
        JsonElement? value = Get(element, path);
        return value is { ValueKind: JsonValueKind.String } ? value.Value.GetString() : null;
    }

    static int? Int(JsonElement element, params string[] path)
    {
        JsonElement? value = Get(element, path);
        if (value is { ValueKind: JsonValueKind.Number } && value.Value.TryGetInt32(out int number))
            return number;
        return null;
    }

    static bool? Bool(JsonElement element, params string[] path)
    {
        JsonElement? value = Get(element, path);
        if (value is { ValueKind: JsonValueKind.True })
            return true;
        if (value is { ValueKind: JsonValueKind.False })
            return false;
        return null;
    }

    static List<string> StringArray(JsonElement element, string name)
    {
        var result = new List<string>();
        JsonElement? value = Get(element, name);
        if (value is not { ValueKind: JsonValueKind.Array } array)
            return result;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text)
                result.Add(text);
        }

        return result;
    }

    static JsonElement.ArrayEnumerator Array(JsonElement element, string name)
        => Get(element, name) is { ValueKind: JsonValueKind.Array } value
            ? value.EnumerateArray()
            : default;

    static Dictionary<string, object?> ReadParameters(JsonElement node)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        JsonElement? value = Get(node, "parameters");
        if (value is not { ValueKind: JsonValueKind.Object } obj)
            return result;
        foreach (JsonProperty property in obj.EnumerateObject())
            result[property.Name] = PresetMigrationValue(property.Value);
        return result;
    }

    static object? PresetMigrationValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.TryGetInt64(out long integer) ? integer : value.GetDouble(),
        JsonValueKind.Array => value.EnumerateArray().Select(PresetMigrationValue).ToList(),
        JsonValueKind.Object => value.EnumerateObject()
            .ToDictionary(property => property.Name, property => PresetMigrationValue(property.Value),
                StringComparer.Ordinal),
        _ => null
    };
}
