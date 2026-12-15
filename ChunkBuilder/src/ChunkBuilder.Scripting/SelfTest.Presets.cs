namespace ChunkBuilder.Scripting;

/// <summary>
/// Headless checks of the preset v2 model, loader, catalog, drafts and pipeline (SF1).
/// Synthetic folders only: no game files, no UI.
/// </summary>
public static partial class ScriptSelfTest
{
    const string PresetGeneratorScript =
        "@генератор(\"г\")\n" +
        "функция г(чанк):\n" +
        "    параметр высота = 10\n" +
        "    чанк.заполнить(\"stone\", 0, высота)\n";

    internal static string PresetManifestText(string id, string name, params string[] layers)
    {
        string list = string.Join(", ", layers.Select(layer => "\"" + layer + "\""));
        return "{ \"schemaVersion\": 2, \"id\": \"" + id + "\", \"name\": \"" + name + "\", "
               + "\"seed\": 12345, \"defaultLight\": 1, \"layers\": [" + list + "] }";
    }

    internal static string PresetLayerText(string id, string name,
        string script = "scripts/генераторы.cubic", string generator = "г",
        string parameters = "{ \"высота\": 5 }", bool enabled = true, string stepId = "surface")
        => "{ \"schemaVersion\": 1, \"id\": \"" + id + "\", \"name\": \"" + name + "\", "
           + "\"enabled\": " + (enabled ? "true" : "false") + ", \"steps\": [ "
           + "{ \"id\": \"" + stepId + "\", \"name\": \"Шаг\", \"enabled\": true, "
           + "\"script\": \"" + script + "\", \"generator\": \"" + generator + "\", "
           + "\"parameters\": " + parameters + " } ] }";

    /// <summary>
    /// Writes a synthetic v2 preset folder: preset.json, layers/&lt;name&gt;/layer.json and the
    /// generator script inside that layer.
    /// </summary>
    internal static string WritePresetV2(string root, string folder, string id, string name,
        string layerFolder = "01-слой", string layerId = "layer", string layerName = "Слой",
        string? layerJson = null, string scriptText = PresetGeneratorScript, string? manifest = null)
    {
        string dir = Path.Combine(root, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, PresetJson.FileName),
            manifest ?? PresetManifestText(id, name, "layers/" + layerFolder));
        string layerDir = Path.Combine(dir, "layers", layerFolder);
        Directory.CreateDirectory(Path.Combine(layerDir, "scripts"));
        File.WriteAllText(Path.Combine(layerDir, PresetLayerFile.FileName),
            layerJson ?? PresetLayerText(layerId, layerName));
        if (scriptText.Length > 0)
            File.WriteAllText(Path.Combine(layerDir, "scripts", "генераторы.cubic"), scriptText);
        return dir;
    }

    static string CheckPresetModel()
    {
        using TestWorld root = TestWorld.Create("preset-model", seed: null);
        string folder = WritePresetV2(root.Root, "surface", "surface", "Поверхность",
            layerJson: "{ \"schemaVersion\": 1, \"id\": \"surface\", \"name\": \"Рельеф\", \"steps\": [ "
                       + "{ \"id\": \"surface\", \"script\": \"scripts/генераторы.cubic\", \"generator\": \"г\", "
                       + "\"parameters\": { \"высота\": 5 } } ], \"customLayer\": { \"keep\": [1, 2] } }",
            manifest:
                "{ \"schemaVersion\": 2, \"id\": \"surface\", \"name\": \"Поверхность\", "
                + "\"custom\": { \"keep\": [1, 2] }, \"run\": { \"customRun\": 7 }, "
                + "\"layers\": [ \"layers/01-слой\" ] }");

        if (!PresetJson.TryReadManifest(Path.Combine(folder, PresetJson.FileName),
                out PresetManifest? manifest, out IReadOnlyList<PresetDiagnostic> diagnostics))
            return "presets: манифест не прочитан: " + string.Join("; ", diagnostics);
        if (manifest!.SchemaVersion != 2 || manifest.IsLegacyV1)
            return "presets: v2 не распознан";
        if (manifest.Extra == null || !manifest.Extra.ContainsKey("custom"))
            return "presets: неизвестное поле манифеста не сохранено";
        if (manifest.Run.Extra == null || !manifest.Run.Extra.ContainsKey("customRun"))
            return "presets: неизвестное поле run не сохранено";
        if (manifest.Run.Overwrite != true || manifest.Run.Backup != PresetBackupMode.Touched)
            return "presets: run по умолчанию неверен";

        string text = PresetJson.Serialize(manifest);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName), text);
        if (!PresetJson.TryReadManifest(Path.Combine(folder, PresetJson.FileName),
                out PresetManifest? again, out _) || again == null)
            return "presets: манифест не читается после записи";
        if (again.Id != "surface" || again.Name != "Поверхность"
            || again.Extra == null || !again.Extra.ContainsKey("custom"))
        {
            return "presets: round-trip манифеста потерял поля";
        }

        PresetLoadResult load = PresetLoader.Load(folder, PresetSource.User);
        if (!load.Ok || load.Layers.Count != 1 || load.Layers[0].Layer == null)
            return "presets: слой не загрузился: " + string.Join("; ", load.Diagnostics);
        PresetLayerFile layer = load.Layers[0].Layer!;
        if (layer.Id != "surface" || layer.Steps.Count != 1)
            return "presets: layer.json не разобран";
        if (layer.Extra == null || !layer.Extra.ContainsKey("customLayer"))
            return "presets: неизвестное поле layer.json потеряно";
        if (layer.Steps[0].Parameters["высота"] is not long height || height != 5)
            return "presets: параметр шага не разобран";

        PresetJson.SaveLayer(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName), layer);
        if (!PresetJson.TryReadLayer(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName),
                out PresetLayerFile? layerAgain, out _) || layerAgain == null)
            return "presets: layer.json не читается после записи";
        if (layerAgain.Steps[0].Script != "scripts/генераторы.cubic"
            || layerAgain.Extra == null || !layerAgain.Extra.ContainsKey("customLayer"))
        {
            return "presets: round-trip layer.json потерял поля";
        }

        return "ok";
    }

    static string CheckPresetCatalog()
    {
        using TestWorld root = TestWorld.Create("preset-catalog", seed: null);
        string builtIn = Path.Combine(root.Root, "builtin");
        string user = Path.Combine(root.Root, "user");
        Directory.CreateDirectory(builtIn);
        Directory.CreateDirectory(user);

        WritePresetV2(builtIn, "surface", "surface", "Встроенная");
        WritePresetV2(user, "surface-user", "surface", "Пользовательская");
        Directory.CreateDirectory(Path.Combine(user, "broken"));
        File.WriteAllText(Path.Combine(user, "broken", PresetJson.FileName), "{ это не json");

        // One broken layer must not hide the healthy layer of the same preset.
        string mixed = WritePresetV2(user, "mixed", "mixed", "Смешанный",
            layerFolder: "01-good", layerId: "good", layerName: "Хороший");
        File.WriteAllText(Path.Combine(mixed, PresetJson.FileName),
            PresetManifestText("mixed", "Смешанный", "layers/01-good", "layers/02-broken"));
        Directory.CreateDirectory(Path.Combine(mixed, "layers", "02-broken"));
        File.WriteAllText(Path.Combine(mixed, "layers", "02-broken", PresetLayerFile.FileName), "{ битый");

        // A layer path escaping the preset root is rejected by the loader.
        string escape = WritePresetV2(user, "escape", "escape", "Побег");
        File.WriteAllText(Path.Combine(escape, PresetJson.FileName),
            PresetManifestText("escape", "Побег", "../outside"));

        var catalog = new PresetCatalog(new[] { builtIn, user });

        List<PresetEntry> surfaces = catalog.Entries.Where(e => e.Id == "surface").ToList();
        if (surfaces.Count != 2)
            return "presets: ожидалось две записи surface, получено " + surfaces.Count;
        if (surfaces.Single(e => e.ShadowedBy == null).Source != PresetSource.User)
            return "presets: пользовательский пресет не победил встроенный";

        PresetEntry? broken = catalog.Entries.SingleOrDefault(e => e.Id == "broken");
        if (broken == null || !broken.IsBroken || broken.Diagnostics.Count == 0)
            return "presets: битый манифест не помечен";

        PresetEntry? mixedEntry = catalog.Entries.SingleOrDefault(e => e.Id == "mixed");
        if (mixedEntry == null || mixedEntry.IsBroken)
            return "presets: битый слой сломал весь пресет";
        PresetLoadResult mixedLoad = catalog.Load(mixedEntry);
        if (mixedLoad.Layers.Count != 2 || mixedLoad.Layers[0].Layer == null
            || mixedLoad.Layers[1].Layer != null)
        {
            return "presets: битый layer.json не изолирован";
        }

        if (!mixedLoad.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.LayerInvalid))
            return "presets: битый layer.json не дал preset-layer-invalid";

        PresetEntry? escapeEntry = catalog.Entries.SingleOrDefault(e => e.Id == "escape");
        if (escapeEntry == null || !escapeEntry.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.PathInvalid))
            return "presets: побег пути слоя не отклонён";

        // A symlinked folder pointing outside the root is skipped with a diagnostic.
        string outside = Path.Combine(root.Root, "outside");
        Directory.CreateDirectory(outside);
        string link = Path.Combine(user, "link");
        try
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "ok"; // no symlink support on this platform/account
        }

        catalog.Refresh();
        if (!catalog.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.PathInvalid
                                          && d.Message.Contains("Симлинк", StringComparison.Ordinal)))
            return "presets: symlink наружу не отклонён";

        return "ok";
    }

    static string CheckPresetRun()
    {
        using TestWorld root = TestWorld.Create("preset-run", seed: null);
        string presets = Path.Combine(root.Root, "presets");
        string world = Path.Combine(root.Root, "world");
        Directory.CreateDirectory(world);

        string folder = WritePresetV2(presets, "p", "p", "П");
        // A shared script proves that shared/ is readable through the preset root.
        Directory.CreateDirectory(Path.Combine(folder, "shared", "scripts"));
        File.WriteAllText(Path.Combine(folder, "shared", "scripts", "общий.cubic"),
            "@генератор(\"о\")\nфункция о(чанк):\n    чанк.поставить(\"gold\", 0, 0, 0)\n");
        string secondLayer = Path.Combine(folder, "layers", "02-общий");
        Directory.CreateDirectory(Path.Combine(secondLayer, "scripts"));
        File.WriteAllText(Path.Combine(secondLayer, PresetLayerFile.FileName),
            PresetLayerText("shared", "Общий", script: "shared/scripts/общий.cubic", generator: "о",
                parameters: "{}"));
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            PresetManifestText("p", "П", "layers/01-слой", "layers/02-общий"));

        var paths = new PresetPaths(Path.Combine(root.Root, "data"), presets);
        var service = new PresetService(paths);
        PresetLoadResult load = service.Load(folder);
        if (!load.Ok || load.Manifest == null)
            return "presets: валидный пресет не загрузился: " + string.Join("; ", load.Diagnostics);

        PresetManifest manifest = load.Manifest;
        PresetCompileResult compiled = PresetCompiler.Compile(folder, manifest);
        if (!compiled.Ok || compiled.Program == null)
            return "presets: пресет не компилируется: " + string.Join("; ", compiled.Diagnostics);
        if (compiled.Layers.Count != 2 || compiled.Instances.Count != 2)
            return "presets: слои/экземпляры не собраны";
        if (compiled.Instances[0].Name != "layer.surface"
            || compiled.Instances[1].Name != "shared.surface")
        {
            return "presets: имена экземпляров " + string.Join(", ", compiled.Instances.Select(i => i.Name));
        }

        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);
        string[] before = Directory.GetFiles(root.Root, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Heightmap map = PresetPreview.Run(new PresetPreviewOptions
        {
            PresetRoot = folder,
            Manifest = manifest,
            Span = span,
            Seed = 5
        });
        string[] after = Directory.GetFiles(root.Root, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).ToArray();
        if (!before.SequenceEqual(after))
            return "presets: превью пишет на диск";
        if (map.Width != 32 || map.Depth != 32)
            return "presets: размер превью " + map.Width + "x" + map.Depth;
        if (map.SurfaceY[map.Index(0, 0)] != 6 || map.TopBlockId[map.Index(0, 0)] != WorldGenerator.Stone)
            return "presets: высота превью " + map.SurfaceY[map.Index(0, 0)]
                   + ", блок " + map.TopBlockId[map.Index(0, 0)];

        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            try
            {
                PresetPreview.Run(new PresetPreviewOptions
                {
                    PresetRoot = folder,
                    Manifest = manifest,
                    Span = span,
                    Seed = 5,
                    CancellationToken = cancellation.Token
                });
                return "presets: отмена не прервала превью";
            }
            catch (OperationCanceledException)
            {
            }
        }

        var data = new DataPaths(Path.Combine(root.Root, "data"));
        PresetRunOptions Options(bool dryRun, bool overwrite) => new()
        {
            PresetRoot = folder,
            Manifest = manifest,
            WorldPath = world,
            Span = span,
            Seed = 5,
            OverwriteExisting = overwrite,
            DryRun = dryRun,
            DataPaths = data
        };

        OperationResult dry = PresetOperation.Run(Options(dryRun: true, overwrite: false));
        if (dry.Status != "dry-run")
            return "presets: dry-run статус " + dry.Status + ": " + string.Join("; ", dry.Errors);
        string chunkPath = ChunkFiles.ChunkPath(world, 0, 0, 0);
        if (File.Exists(chunkPath))
            return "presets: dry-run записал чанк";

        OperationResult first = PresetOperation.Run(Options(dryRun: false, overwrite: false));
        if (first.Status != "ok")
            return "presets: прогон " + first.Status + ": " + string.Join("; ", first.Errors);
        byte[] firstBytes = File.ReadAllBytes(chunkPath);

        OperationResult second = PresetOperation.Run(Options(dryRun: false, overwrite: true));
        if (second.Status != "ok")
            return "presets: второй прогон " + second.Status + ": " + string.Join("; ", second.Errors);
        if (!firstBytes.AsSpan().SequenceEqual(File.ReadAllBytes(chunkPath)))
            return "presets: два прогона с одним seed дали разные байты";

        PresetPlan plan = PresetOperation.BuildPlan(folder, manifest, span, world, overwrite: false);
        if (!plan.Ok || plan.TotalChunks != 1 || plan.SkipChunks != 1)
            return "presets: BuildPlan " + plan.TotalChunks + "/" + plan.SkipChunks;

        return "ok";
    }
}
