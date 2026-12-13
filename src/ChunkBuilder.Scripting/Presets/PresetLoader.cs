namespace ChunkBuilder.Scripting;

/// <summary>
/// Reads a preset v2 from disk (preset-format.md §3..§5, §8): preset.json first, then every
/// layer.json in the order of <see cref="PresetManifest.Layers"/>. A broken layer never hides
/// the others: it becomes a diagnostic and the rest stays usable. Never writes anything.
/// </summary>
public static class PresetLoader
{
    public static PresetLoadResult Load(string presetRoot, PresetSource source = PresetSource.User)
    {
        ArgumentNullException.ThrowIfNull(presetRoot);
        string folder;
        try
        {
            folder = Path.GetFullPath(presetRoot);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            var broken = new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Некорректный путь пресета: " + exception.Message, presetRoot);
            return new PresetLoadResult { Diagnostics = new[] { broken } };
        }

        string manifestPath = Path.Combine(folder, PresetJson.FileName);
        PresetJson.TryReadManifest(manifestPath, out PresetManifest? manifest,
            out IReadOnlyList<PresetDiagnostic> jsonDiagnostics);
        var messages = new List<PresetDiagnostic>(jsonDiagnostics);

        var layers = new List<PresetLayerEntry>();
        bool legacy = manifest?.IsLegacyV1 == true;
        bool readOnly = false;
        if (manifest != null)
        {
            readOnly = legacy || manifest.SchemaVersion > PresetValidator.SupportedSchemaVersion;
            if (!legacy)
            {
                LoadLayersInto(manifest, folder, layers, messages);
                manifest.LoadedLayers = layers;
            }

            messages.AddRange(PresetValidator.Validate(manifest, folder));
            manifest.LoadedLayers = layers;
        }

        string folderName = Path.GetFileName(folder);
        var entry = new PresetEntry
        {
            Id = string.IsNullOrWhiteSpace(manifest?.Id) ? folderName : manifest!.Id,
            Name = string.IsNullOrWhiteSpace(manifest?.Name) ? folderName : manifest!.Name,
            Description = manifest?.Description ?? "",
            Tags = manifest?.Tags ?? new List<string>(),
            Source = source,
            FolderPath = folder,
            SchemaVersion = manifest?.SchemaVersion ?? 0,
            IsLegacyV1 = legacy,
            // A newer schema is read-only, not damaged: the editor still opens it with a banner.
            IsBroken = manifest == null || HasFatal(messages, layers),
            Diagnostics = PresetValidatorOrder(messages)
        };

        return new PresetLoadResult
        {
            Entry = entry,
            Manifest = manifest,
            Layers = layers,
            Diagnostics = PresetValidatorOrder(messages),
            ReadOnly = readOnly
        };
    }

    /// <summary>
    /// Reads every layer folder of <see cref="PresetManifest.Layers"/>, keeping broken layers as
    /// entries with diagnostics. Used by the loader and by the compiler when a caller passes a
    /// manifest that was not loaded from disk yet.
    /// </summary>
    internal static List<PresetLayerEntry> LoadLayers(PresetManifest manifest, string presetRoot,
        List<PresetDiagnostic> messages)
    {
        var layers = new List<PresetLayerEntry>();
        LoadLayersInto(manifest, presetRoot, layers, messages);
        return layers;
    }

    static void LoadLayersInto(PresetManifest manifest, string presetRoot, List<PresetLayerEntry> layers,
        List<PresetDiagnostic> messages)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string raw in manifest.Layers)
        {
            string relative = (raw ?? "").Replace('\\', '/').Trim();
            if (relative.Length == 0)
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.LayerInvalid,
                    PresetSeverity.Error, "Пустой путь слоя в layers.", PresetJson.FileName));
                continue;
            }

            if (!seen.Add(relative))
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.LayerDuplicate,
                    PresetSeverity.Error, "Путь слоя повторяется: " + relative, relative));
                continue;
            }

            if (!PresetPaths.TryResolveInside(presetRoot, relative, out string absolute, out string error))
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid,
                    PresetSeverity.Error, "Слой: " + error, relative));
                continue;
            }

            if (!Directory.Exists(absolute))
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.LayerMissing,
                    PresetSeverity.Error, "Папка слоя не найдена: " + relative, absolute));
                continue;
            }

            string layerPath = Path.Combine(absolute, PresetLayerFile.FileName);
            PresetJson.TryReadLayer(layerPath, out PresetLayerFile? layer,
                out IReadOnlyList<PresetDiagnostic> layerDiagnostics);
            var layerMessages = new List<PresetDiagnostic>(layerDiagnostics);
            var entry = new PresetLayerEntry
            {
                FolderPath = relative,
                AbsoluteFolderPath = absolute,
                Layer = layer,
                Diagnostics = layerMessages
            };
            messages.AddRange(layerMessages);
            layers.Add(entry);
        }
    }

    /// <summary>A layer-level diagnostic (broken layer.json, bad layer path) does not break the preset.</summary>
    static bool HasFatal(List<PresetDiagnostic> messages, List<PresetLayerEntry> layers)
    {
        var layerKeys = new HashSet<string>();
        foreach (PresetLayerEntry entry in layers)
        {
            foreach (PresetDiagnostic diagnostic in entry.Diagnostics)
                layerKeys.Add(LayerKey(diagnostic));
        }

        foreach (PresetDiagnostic diagnostic in messages)
        {
            if (diagnostic.Severity != PresetSeverity.Error || layerKeys.Contains(LayerKey(diagnostic)))
                continue;
            if (diagnostic.Code == PresetDiagnosticCodes.SchemaUnsupported)
                continue;
            return true;
        }

        return false;
    }

    static string LayerKey(PresetDiagnostic diagnostic)
        => diagnostic.Code + "|" + (diagnostic.Path ?? "") + "|" + diagnostic.Line + "|" + diagnostic.Column;

    static IReadOnlyList<PresetDiagnostic> PresetValidatorOrder(List<PresetDiagnostic> messages)
        => messages
            .GroupBy(d => (d.Code, d.Severity, d.Message, d.Path, d.Line, d.Column))
            .Select(g => g.First())
            .OrderBy(d => d.Path, StringComparer.Ordinal)
            .ThenBy(d => d.Line)
            .ThenBy(d => d.Column)
            .ThenBy(d => d.Code, StringComparer.Ordinal)
            .ThenBy(d => d.Message, StringComparer.Ordinal)
            .ToList();
}
