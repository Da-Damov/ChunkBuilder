using System.Text.Json;

namespace ChunkBuilder;

/// <summary>
/// One catalog entry from Template/, never a hard-coded UI placeholder. SourcePath is the
/// template folder to copy (empty for descriptors without a folder); the catalog is read-only.
/// </summary>
public sealed record TemplateInfo(
    string Name, string Description, string Mode,
    bool HasKillLayer, int BufferChunks, string SourcePath = "");

/// <summary>
/// Reads Template/ as data. A descriptor (template.json) may be an object, an array of objects
/// or an object with a "templates" array. Each Template/ subdirectory is also a template: its
/// descriptor supplies name/description/options, and a plain world folder supplies the name from
/// the directory, mode from its "mode" file and kill-layer detection from cy == -1 chunk names.
/// Nothing here writes into a world folder.
/// </summary>
public sealed class WorldTemplatesService
{
    public const string CatalogFolderName = "Template";
    public const string DescriptorFileName = "template.json";
    public const int MaxBufferChunks = 32;

    static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    readonly string root;
    List<TemplateInfo> cache;

    /// <summary>Raised by Refresh() when the catalog contents change (world/operation switch).</summary>
    public event Action<List<TemplateInfo>>? TemplatesChanged;

    public WorldTemplatesService(ConfigPaths? config = null, SettingsService? settings = null,
        string? templatesRoot = null)
    {
        ConfigPaths effective = config ?? ConfigPaths.FromEnvironment();
        root = ResolveRoot(effective, templatesRoot);
        cache = ReadCatalog();
        if (settings != null)
            settings.SettingsChanged += _ => Refresh();
    }

    public string TemplatesRoot => root;

    /// <summary>Fresh, independent copy of the current catalog.</summary>
    public List<TemplateInfo> ListTemplates() => Copy(ReadCatalog());

    /// <summary>Re-reads Template/ and notifies subscribers when the list has changed.</summary>
    public List<TemplateInfo> Refresh()
    {
        List<TemplateInfo> next = ReadCatalog();
        bool changed = !cache.SequenceEqual(next);
        cache = next;
        if (changed)
            TemplatesChanged?.Invoke(Copy(next));
        return Copy(next);
    }

    static string ResolveRoot(ConfigPaths config, string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
            return Path.GetFullPath(explicitRoot.Trim());

        string? configured = Environment.GetEnvironmentVariable("CHUNK_BUILDER_TEMPLATES");
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(BlockResolver.CleanPath(configured));

        string bundled = Path.Combine(AppContext.BaseDirectory, CatalogFolderName);
        return Directory.Exists(bundled) ? bundled : Path.Combine(config.Root, CatalogFolderName);
    }

    List<TemplateInfo> ReadCatalog()
    {
        var result = new List<TemplateInfo>();
        if (!Directory.Exists(root))
            return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(TemplateInfo? info)
        {
            if (info != null && seen.Add(info.Name))
                result.Add(info);
        }

        string? index = FindDescriptor(root);
        if (index != null)
        {
            foreach (TemplateInfo info in ReadDescriptor(index, "", root))
                Add(info);
        }

        foreach (string dir in Directory.EnumerateDirectories(root).OrderBy(p => p, StringComparer.Ordinal))
        {
            string? descriptor = FindDescriptor(dir);
            if (descriptor != null)
            {
                foreach (TemplateInfo info in ReadDescriptor(descriptor, Path.GetFileName(dir), dir))
                    Add(info);
            }
            else
            {
                Add(FromDirectory(dir));
            }
        }

        foreach (string file in Directory.EnumerateFiles(root, "*.json")
                     .OrderBy(p => p, StringComparer.Ordinal))
        {
            if (string.Equals(file, index, StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (TemplateInfo info in ReadDescriptor(file, Path.GetFileNameWithoutExtension(file), null))
                Add(info);
        }

        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
        return result;
    }

    static string? FindDescriptor(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir)
                .FirstOrDefault(p => string.Equals(Path.GetFileName(p), DescriptorFileName,
                    StringComparison.OrdinalIgnoreCase));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    static List<TemplateInfo> ReadDescriptor(string path, string fallbackName, string? directory)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new List<TemplateInfo>();
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes, JsonOptions);
            JsonElement value = document.RootElement;
            var result = new List<TemplateInfo>();

            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in value.EnumerateArray())
                    AddBuilt(result, Build(item, fallbackName, directory));
            }
            else if (value.ValueKind == JsonValueKind.Object
                     && value.TryGetProperty("templates", out JsonElement list)
                     && list.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in list.EnumerateArray())
                    AddBuilt(result, Build(item, fallbackName, directory));
            }
            else
            {
                AddBuilt(result, Build(value, fallbackName, directory));
            }

            return result;
        }
        catch (JsonException)
        {
            return new List<TemplateInfo>();
        }
    }

    static void AddBuilt(List<TemplateInfo> target, TemplateInfo? info)
    {
        if (info != null)
            target.Add(info);
    }

    static TemplateInfo? Build(JsonElement element, string fallbackName, string? directory)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        string name = Text(element, "name") ?? fallbackName;
        string description = Text(element, "description") ?? ReadText(directory, "description.txt") ?? "";
        string? mode = Text(element, "mode") ?? ReadText(directory, WorldMetaNames.Mode);
        if (string.IsNullOrWhiteSpace(name) || !WorldMetaReader.IsValidMode(mode))
            return null;

        bool? hasKillLayer = Bool(element, "hasKillLayer") ?? Bool(element, "killLayer");
        int? bufferChunks = Int(element, "bufferChunks");
        return new TemplateInfo(
            name.Trim(),
            description.Trim(),
            mode!.Trim(),
            hasKillLayer ?? DetectKillLayer(directory),
            Math.Clamp(bufferChunks ?? Settings.CreateDefault().BufferChunks, 0, MaxBufferChunks),
            directory == null ? "" : Path.GetFullPath(directory));
    }

    static TemplateInfo? FromDirectory(string dir)
    {
        string? mode = ReadText(dir, WorldMetaNames.Mode);
        if (!WorldMetaReader.IsValidMode(mode))
            return null;

        return new TemplateInfo(
            Path.GetFileName(dir),
            ReadText(dir, "description.txt") ?? "",
            mode!.Trim(),
            DetectKillLayer(dir),
            Settings.CreateDefault().BufferChunks,
            Path.GetFullPath(dir));
    }

    static string? Text(JsonElement element, string property)
        => element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    static bool? Bool(JsonElement element, string property)
        => element.TryGetProperty(property, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    static int? Int(JsonElement element, string property)
        => element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
            ? number
            : null;

    static string? ReadText(string? directory, string name)
    {
        if (string.IsNullOrEmpty(directory))
            return null;
        string path = Path.Combine(directory, name);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Only chunk file names are inspected; no 32768-block array is built.</summary>
    static bool DetectKillLayer(string? directory)
    {
        if (string.IsNullOrEmpty(directory))
            return false;
        try
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*.chunk", SearchOption.AllDirectories))
            {
                if (ChunkFiles.TryParseChunkName(file, out _, out int cy, out _) && cy == -1)
                    return true;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return false;
    }

    static List<TemplateInfo> Copy(List<TemplateInfo> source) => new(source);
}
