namespace ChunkBuilder.Scripting;

/// <summary>
/// Headless checks of the preset model, catalog and pipeline (P2/P3). Synthetic folders only.
/// </summary>
public static partial class ScriptSelfTest
{
    const string PresetGeneratorScript =
        "@генератор(\"г\")\n" +
        "функция г(чанк):\n" +
        "    параметр высота = 10\n" +
        "    чанк.заполнить(\"stone\", 0, высота)\n";

    static string PresetJsonText(string id, string name, string? layers = null, string extra = "")
    {
        string layerText = layers
            ?? "[ { \"id\": \"terrain\", \"name\": \"Рельеф\", \"nodes\": [ { \"id\": \"surface\", "
               + "\"kind\": \"script\", \"script\": \"scripts/генераторы.cubic\", \"generator\": \"г\", "
               + "\"parameters\": { \"высота\": 5 } } ] } ]";
        return "{ \"schemaVersion\": 1, \"id\": \"" + id + "\", \"name\": \"" + name + "\", "
               + "\"runtime\": \"scripts\", \"layers\": " + layerText
               + (extra.Length == 0 ? "" : ", " + extra) + " }";
    }

    static string WritePresetFolder(string root, string folder, string manifest, bool withScript = true)
    {
        string dir = Path.Combine(root, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, PresetJson.FileName), manifest);
        if (withScript)
        {
            Directory.CreateDirectory(Path.Combine(dir, "scripts"));
            File.WriteAllText(Path.Combine(dir, "scripts", "генераторы.cubic"), PresetGeneratorScript);
        }

        return dir;
    }

    static string CheckPresetModel()
    {
        using TestWorld root = TestWorld.Create("preset-model", seed: null);
        string folder = WritePresetFolder(root.Root, "surface",
            PresetJsonText("surface", "Поверхность", extra: "\"custom\": { \"keep\": [1, 2] }"));

        if (!PresetJson.TryReadManifest(Path.Combine(folder, PresetJson.FileName),
                out PresetManifest? manifest, out IReadOnlyList<PresetDiagnostic> diagnostics))
            return "presets: манифест не прочитан: " + string.Join("; ", diagnostics);
        if (manifest!.Extra == null || !manifest.Extra.ContainsKey("custom"))
            return "presets: неизвестное поле не сохранено";

        string text = PresetJson.Serialize(manifest);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName), text);
        if (!PresetJson.TryReadManifest(Path.Combine(folder, PresetJson.FileName),
                out PresetManifest? again, out _))
            return "presets: манифест не читается после записи";
        if (again!.Id != "surface" || again.Name != "Поверхность"
            || again.Extra == null || !again.Extra.ContainsKey("custom"))
        {
            return "presets: round-trip потерял поля";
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

        WritePresetFolder(builtIn, "surface", PresetJsonText("surface", "Встроенная"));
        WritePresetFolder(user, "surface-user", PresetJsonText("surface", "Пользовательская"));
        Directory.CreateDirectory(Path.Combine(user, "broken"));
        File.WriteAllText(Path.Combine(user, "broken", PresetJson.FileName), "{ это не json");
        WritePresetFolder(user, "escape", PresetJsonText("escape", "Побег",
            layers: "[ { \"id\": \"l\", \"name\": \"L\", \"nodes\": [ { \"id\": \"n\", "
                     + "\"kind\": \"script\", \"script\": \"../outside.cubic\" } ] } ]"));

        var catalog = new PresetCatalog(new[] { builtIn, user });

        List<PresetEntry> surfaces = catalog.Entries.Where(e => e.Id == "surface").ToList();
        if (surfaces.Count != 2)
            return "presets: ожидалось две записи surface, получено " + surfaces.Count;
        if (surfaces.Single(e => e.ShadowedBy == null).Source != PresetSource.User)
            return "presets: пользовательский пресет не победил встроенный";
        if (surfaces.Single(e => e.ShadowedBy != null).Source != PresetSource.BuiltIn)
            return "presets: встроенный пресет не скрыт";

        PresetEntry? broken = catalog.Entries.SingleOrDefault(e => e.Id == "broken");
        if (broken == null || !broken.IsBroken || broken.Diagnostics.Count == 0)
            return "presets: битый манифест не помечен";

        PresetEntry? escape = catalog.Entries.SingleOrDefault(e => e.Id == "escape");
        if (escape == null || !escape.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.PathInvalid))
            return "presets: побег пути не отклонён";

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
        WritePresetFolder(presets, "p", PresetJsonText("p", "П"));

        var paths = new PresetPaths(Path.Combine(root.Root, "data"), presets);
        var service = new PresetService(paths);
        PresetLoadResult load = service.Load(Path.Combine(presets, "p"));
        if (!load.Ok || load.Manifest == null)
            return "presets: валидный пресет не загрузился: " + string.Join("; ", load.Diagnostics);

        PresetManifest manifest = load.Manifest;
        string presetRoot = load.Entry.FolderPath;
        PresetCompileResult compiled = PresetCompiler.Compile(manifest, presetRoot);
        if (!compiled.Ok || compiled.Program == null)
            return "presets: пресет не компилируется: " + string.Join("; ", compiled.Diagnostics);
        if (compiled.Layers.Count != 1 || compiled.Instances.Count != 1)
            return "presets: слой/экземпляр не собраны";
        if (compiled.Instances[0].Name != "terrain.surface")
            return "presets: имя экземпляра: " + compiled.Instances[0].Name;

        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);
        string[] before = Directory.GetFiles(root.Root, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Heightmap map = PresetPreview.Run(new PresetPreviewOptions
        {
            PresetRoot = presetRoot,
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
                    PresetRoot = presetRoot,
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
            PresetRoot = presetRoot,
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

        // Terrain runtime goes through the same GenerationRequest as the built-in generator.
        Directory.CreateDirectory(Path.Combine(presets, "terrain"));
        File.WriteAllText(Path.Combine(presets, "terrain", PresetJson.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"terrain\", \"name\": \"Рельеф\", \"runtime\": \"terrain\", "
            + "\"terrain\": { \"mode\": \"terrain\", \"seed\": 3, \"baseHeight\": 20, \"amplitude\": 0, "
            + "\"frequency\": 0.05, \"fadeWidth\": 0, \"flatHeight\": 0, \"waterLevel\": 0, "
            + "\"riverDepth\": 5, \"coalPercent\": 0, \"ironPercent\": 0, \"goldPercent\": 0, "
            + "\"waterfalls\": false, \"sunLevel\": 1 } }");
        PresetLoadResult terrainLoad = service.Load(Path.Combine(presets, "terrain"));
        if (!terrainLoad.Ok || terrainLoad.Manifest?.Terrain == null)
            return "presets: terrain-пресет не загрузился: " + string.Join("; ", terrainLoad.Diagnostics);
        GenerationRequest request = terrainLoad.Manifest.Terrain.ToRequest(span, 3, 1);
        byte[] expected = WorldGenerator.BuildChunk(request, 0, 0, 0);

        string terrainWorld = Path.Combine(root.Root, "terrain-world");
        Directory.CreateDirectory(terrainWorld);
        OperationResult terrainRun = PresetOperation.Run(new PresetRunOptions
        {
            PresetRoot = Path.Combine(presets, "terrain"),
            Manifest = terrainLoad.Manifest,
            WorldPath = terrainWorld,
            Span = span,
            Seed = 3,
            DefaultLight = 1,
            DataPaths = data
        });
        if (terrainRun.Status != "ok")
            return "presets: terrain-прогон " + terrainRun.Status + ": " + string.Join("; ", terrainRun.Errors);
        string terrainChunk = ChunkFiles.ChunkPath(terrainWorld, 0, 0, 0);
        if (!File.Exists(terrainChunk) || !expected.AsSpan().SequenceEqual(File.ReadAllBytes(terrainChunk)))
            return "presets: terrain-пресет не совпал с WorldGenerator";

        return "ok";
    }
}
