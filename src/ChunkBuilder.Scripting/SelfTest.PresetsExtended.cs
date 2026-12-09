namespace ChunkBuilder.Scripting;

/// <summary>
/// Headless checks of the gen01 additions: enabled flags, terrain node, drafts, names and the
/// terrain resolver (preset-format.md §4, §9, §11). Synthetic folders only.
/// </summary>
public static partial class ScriptSelfTest
{
    static string CheckPresetNodes()
    {
        using TestWorld root = TestWorld.Create("preset-nodes", seed: null);
        string folder = Path.Combine(root.Root, "nodes");
        Directory.CreateDirectory(folder);
        const string json = """
        {
          "schemaVersion": 1,
          "id": "nodes",
          "name": "Узлы",
          "runtime": "terrain",
          "run": { "backup": "touched", "customRun": 7 },
          "layers": [
            {
              "id": "terrain",
              "name": "Рельеф",
              "nodes": [
                {
                  "id": "gen",
                  "kind": "terrain",
                  "terrain": { "mode": "terrain", "customTerrain": "t" },
                  "customNode": [1, 2]
                }
              ]
            }
          ]
        }
        """;
        string path = Path.Combine(folder, PresetJson.FileName);
        File.WriteAllText(path, json);
        if (!PresetJson.TryReadManifest(path, out PresetManifest? manifest, out _) || manifest == null)
            return "preset nodes: манифест не прочитан";

        PresetNode node = manifest.Layers[0].Nodes[0];
        if (node.Kind != PresetNodeKind.Terrain || node.Terrain == null)
            return "preset nodes: kind=terrain не разобран";
        if (!node.Enabled)
            return "preset nodes: отсутствующий enabled должен быть true";
        if (node.Extra == null || !node.Extra.ContainsKey("customNode"))
            return "preset nodes: неизвестное поле узла потеряно";
        if (node.Terrain.Extra == null || !node.Terrain.Extra.ContainsKey("customTerrain"))
            return "preset nodes: неизвестное поле terrain потеряно";
        if (manifest.Run.Overwrite != true)
            return "preset nodes: run.overwrite по умолчанию должен быть true";
        if (manifest.Run.Extra == null || !manifest.Run.Extra.ContainsKey("customRun"))
            return "preset nodes: неизвестное поле run потеряно";
        if (manifest.Layers[0].DisabledBuilds.Count != 0)
            return "preset nodes: disabledBuilds по умолчанию пуст";

        // Explicit false must survive a write/read round-trip, both for the node and for run.
        node.Enabled = false;
        manifest.Run.Overwrite = false;
        PresetJson.Save(path, manifest);
        if (!PresetJson.TryReadManifest(path, out PresetManifest? again, out _) || again == null)
            return "preset nodes: манифест не читается после записи";
        if (again.Layers[0].Nodes[0].Enabled)
            return "preset nodes: enabled=false не сохранился";
        if (again.Run.Overwrite)
            return "preset nodes: run.overwrite=false не сохранился";
        if (again.Layers[0].Nodes[0].Extra == null
            || !again.Layers[0].Nodes[0].Extra!.ContainsKey("customNode"))
        {
            return "preset nodes: неизвестное поле узла потеряно после round-trip";
        }

        // Unknown placement fields are kept as well.
        var placementManifest = new PresetManifest
        {
            SchemaVersion = 1,
            Id = "placement",
            Name = "P",
            Layers =
            {
                new PresetLayer
                {
                    Id = "builds", Name = "B",
                    Nodes =
                    {
                        new PresetNode
                        {
                            Id = "v", Kind = PresetNodeKind.Build, Build = "builds/дом.bsbuild",
                            Placement = new BuildPlacement
                            {
                                Extra = new Dictionary<string, System.Text.Json.JsonElement>
                                {
                                    ["customPlacement"] = System.Text.Json.JsonDocument
                                        .Parse("{\"x\":1}").RootElement.Clone()
                                }
                            }
                        }
                    }
                }
            }
        };
        string text = PresetJson.Serialize(placementManifest);
        File.WriteAllText(path, text);
        if (!PresetJson.TryReadManifest(path, out PresetManifest? placementBack, out _)
            || placementBack == null)
        {
            return "preset nodes: placement round-trip не читается";
        }

        if (placementBack.Layers[0].Nodes[0].Placement?.Extra == null
            || !placementBack.Layers[0].Nodes[0].Placement!.Extra!.ContainsKey("customPlacement"))
        {
            return "preset nodes: неизвестное поле placement потеряно";
        }

        return "ok";
    }

    static string CheckPresetTerrainNode()
    {
        using TestWorld root = TestWorld.Create("preset-terrain-node", seed: null);
        TerrainPresetSettings settings = TerrainSettings();

        PresetManifest NodeManifest(bool withNode, bool withFallback, int scriptNodes = 0)
        {
            var manifest = new PresetManifest
            {
                SchemaVersion = 1,
                Id = "t",
                Name = "T",
                Runtime = PresetRuntime.Terrain,
                Terrain = withFallback ? TerrainSettings() : null
            };
            var layer = new PresetLayer { Id = "terrain", Name = "Рельеф" };
            if (withNode)
            {
                layer.Nodes.Add(new PresetNode
                {
                    Id = "terrain", Kind = PresetNodeKind.Terrain, Terrain = TerrainSettings()
                });
            }

            for (int i = 0; i < scriptNodes; i++)
            {
                layer.Nodes.Add(new PresetNode
                {
                    Id = "s" + i, Kind = PresetNodeKind.Script,
                    Script = "scripts/генераторы.cubic", Generator = "г"
                });
            }

            if (withNode || scriptNodes > 0)
                manifest.Layers.Add(layer);
            return manifest;
        }

        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);

        // Valid terrain node: no errors, the resolver prefers the node over the fallback.
        PresetManifest valid = NodeManifest(withNode: true, withFallback: false);
        if (PresetValidator.Validate(valid, root.Root).Any(d => d.Severity == PresetSeverity.Error))
            return "terrain node: валидный пресет дал ошибки";
        TerrainPresetSettings? resolved = PresetOperation.ResolveTerrain(valid);
        if (resolved == null || !resolved.Matches(settings))
            return "terrain node: резолвер не вернул настройки узла";

        // The node wins over the fallback. Identical values are a warning, different values an error.
        PresetManifest same = NodeManifest(withNode: true, withFallback: true);
        IReadOnlyList<PresetDiagnostic> sameDiagnostics = PresetValidator.Validate(same, root.Root);
        if (!sameDiagnostics.Any(d => d.Code == PresetDiagnosticCodes.TerrainDuplicate
                                      && d.Severity == PresetSeverity.Warning))
        {
            return "terrain node: совпадающий fallback не дал warning";
        }
        if (sameDiagnostics.Any(d => d.Severity == PresetSeverity.Error))
            return "terrain node: совпадающий fallback не должен быть ошибкой";

        PresetManifest both = NodeManifest(withNode: true, withFallback: true);
        both.Terrain!.BaseHeight = 99;
        IReadOnlyList<PresetDiagnostic> bothDiagnostics = PresetValidator.Validate(both, root.Root);
        if (!bothDiagnostics.Any(d => d.Code == PresetDiagnosticCodes.TerrainDuplicate
                                      && d.Severity == PresetSeverity.Error))
        {
            return "terrain node: расхождение с fallback не стало ошибкой";
        }
        if (PresetOperation.ResolveTerrain(both)?.BaseHeight != settings.BaseHeight)
            return "terrain node: fallback перебил узел";

        // Two terrain nodes, a script node in a terrain preset and a disabled node are errors.
        PresetManifest twoNodes = NodeManifest(withNode: true, withFallback: false);
        twoNodes.Layers[0].Nodes.Add(new PresetNode
        {
            Id = "second", Kind = PresetNodeKind.Terrain, Terrain = TerrainSettings()
        });
        if (!PresetValidator.Validate(twoNodes, root.Root)
                .Any(d => d.Code == PresetDiagnosticCodes.TerrainNodeInvalid
                          && d.Severity == PresetSeverity.Error))
        {
            return "terrain node: два узла не отклонены";
        }

        PresetManifest withScript = NodeManifest(withNode: true, withFallback: false, scriptNodes: 1);
        if (!PresetValidator.Validate(withScript, root.Root)
                .Any(d => d.Code == PresetDiagnosticCodes.TerrainNodeInvalid))
        {
            return "terrain node: script-узел не отклонён";
        }

        PresetManifest disabledNode = NodeManifest(withNode: true, withFallback: false);
        disabledNode.Layers[0].Nodes[0].Enabled = false;
        if (!PresetValidator.Validate(disabledNode, root.Root)
                .Any(d => d.Code == PresetDiagnosticCodes.TerrainNodeInvalid))
        {
            return "terrain node: выключенный узел не отклонён";
        }

        // A terrain preset without any source is invalid.
        PresetManifest empty = NodeManifest(withNode: false, withFallback: false);
        if (!PresetValidator.Validate(empty, root.Root)
                .Any(d => d.Code == PresetDiagnosticCodes.TerrainMissing
                          && d.Severity == PresetSeverity.Error))
        {
            return "terrain node: отсутствие источника не отклонено";
        }

        // The compiler refuses terrain with the documented code instead of a generic one.
        PresetCompileResult compiled = PresetCompiler.Compile(valid, root.Root);
        if (compiled.Ok || !compiled.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.TerrainNotScripts))
            return "terrain node: компилятор не вернул preset-terrain-not-scripts";

        // A terrain node must produce the same request as the legacy fallback (parity gate).
        PresetManifest legacy = NodeManifest(withNode: false, withFallback: true);
        byte[] expected = WorldGenerator.BuildChunk(
            legacy.Terrain!.ToRequest(span, 5, 1), 0, 0, 0);
        byte[] actual = WorldGenerator.BuildChunk(
            PresetOperation.ResolveTerrain(valid)!.ToRequest(span, 5, 1), 0, 0, 0);
        if (!expected.AsSpan().SequenceEqual(actual))
            return "terrain node: запрос узла не совпал со старым terrain";
        if (PresetOperation.EffectiveSeed(valid, null) != settings.Seed
            || PresetOperation.EffectiveLight(valid, null) != settings.SunLevel)
        {
            return "terrain node: EffectiveSeed/EffectiveLight";
        }

        PresetPlan plan = PresetOperation.BuildPlan(root.Root, valid, span,
            worldPath: null, overwrite: true, seed: 5, light: 1);
        if (!plan.Ok || plan.TotalChunks != 1 || plan.CreateChunks != 1)
            return "terrain node: BuildPlan " + plan.TotalChunks + "/" + plan.CreateChunks;

        // Disabled layers and nodes are not compiled.
        string folder = Path.Combine(root.Root, "compile");
        Directory.CreateDirectory(Path.Combine(folder, "scripts"));
        File.WriteAllText(Path.Combine(folder, "scripts", "генераторы.cubic"), PresetGeneratorScript);
        var compileManifest = new PresetManifest
        {
            SchemaVersion = 1,
            Id = "c",
            Name = "C",
            Runtime = PresetRuntime.Scripts,
            Layers =
            {
                new PresetLayer
                {
                    Id = "on", Name = "Включён",
                    Nodes =
                    {
                        new PresetNode
                        {
                            Id = "a", Kind = PresetNodeKind.Script,
                            Script = "scripts/генераторы.cubic", Generator = "г"
                        },
                        new PresetNode
                        {
                            Id = "b", Kind = PresetNodeKind.Script, Enabled = false,
                            Script = "scripts/генераторы.cubic", Generator = "г"
                        }
                    }
                },
                new PresetLayer
                {
                    Id = "off", Name = "Выключен", Enabled = false,
                    Nodes =
                    {
                        new PresetNode
                        {
                            Id = "c", Kind = PresetNodeKind.Script,
                            Script = "scripts/генераторы.cubic", Generator = "г"
                        }
                    }
                }
            }
        };
        PresetCompileResult compiledScripts = PresetCompiler.Compile(compileManifest, folder);
        if (!compiledScripts.Ok)
            return "disabled nodes: компиляция не прошла: "
                   + string.Join("; ", compiledScripts.Diagnostics);
        if (compiledScripts.Layers.Count != 1 || compiledScripts.Layers[0] != "Включён")
            return "disabled nodes: выключенный слой попал в рецепт";
        if (compiledScripts.Instances.Count != 1 || compiledScripts.Instances[0].Name != "on.a")
            return "disabled nodes: выключенный узел попал в рецепт";

        return "ok";
    }

    static TerrainPresetSettings TerrainSettings() => new()
    {
        Mode = GenerationMode.Terrain,
        Seed = 3,
        BaseHeight = 20,
        Amplitude = 0,
        Frequency = 0.05,
        FadeWidth = 0,
        FlatHeight = 0,
        WaterLevel = 0,
        RiverDepth = 5,
        CoalPercent = 0,
        IronPercent = 0,
        GoldPercent = 0,
        Waterfalls = false,
        SunLevel = 1
    };

    static string CheckPresetDrafts()
    {
        using TestWorld root = TestWorld.Create("preset-drafts", seed: null);
        string data = Path.Combine(root.Root, "data");
        string builtIn = Path.Combine(root.Root, "builtin");
        Directory.CreateDirectory(builtIn);
        var paths = new PresetPaths(data, builtIn);
        var service = new PresetService(paths);

        // A legacy single-file draft is migrated into .draft/<id>/ together with its assets.
        Directory.CreateDirectory(paths.DraftDir);
        File.WriteAllText(Path.Combine(paths.DraftDir, PresetJson.FileName),
            PresetJson.Serialize(new PresetManifest { SchemaVersion = 1, Id = "legacy", Name = "Старый" }));
        Directory.CreateDirectory(Path.Combine(paths.DraftDir, "scripts"));
        File.WriteAllText(Path.Combine(paths.DraftDir, "scripts", "старый.cubic"), "x = 1\n");
        IReadOnlyList<PresetDraftInfo> migrated = service.ListDrafts(out IReadOnlyList<PresetDiagnostic> migration);
        if (!migrated.Any(d => d.Id == "legacy"))
            return "drafts: старый одиночный черновик не перенесён";
        if (!File.Exists(Path.Combine(paths.DraftDir, "legacy", "scripts", "старый.cubic")))
            return "drafts: ассет старого черновика не перенесён";
        if (File.Exists(Path.Combine(paths.DraftDir, PresetJson.FileName)))
            return "drafts: старый preset.json остался на месте";
        if (!migration.Any(d => d.Code == PresetDiagnosticCodes.DraftMigration))
            return "drafts: миграция не дала диагностику";

        // Two draft folders with stable ids; nothing leaks into the user root.
        var first = new PresetManifest { SchemaVersion = 1, Name = "Первый", Runtime = PresetRuntime.Scripts };
        string id1 = service.FreeDraftId("draft");
        if (id1 != "draft")
            return "drafts: FreeDraftId " + id1;
        PresetSaveResult saved1 = service.SaveDraft(first, id1);
        if (!saved1.Ok || !File.Exists(Path.Combine(service.DraftPath(id1), PresetJson.FileName)))
            return "drafts: SaveDraft не записал preset.json";

        var second = new PresetManifest { SchemaVersion = 1, Name = "Второй", Runtime = PresetRuntime.Scripts };
        string id2 = service.FreeDraftId("draft");
        if (id2 != "draft-2")
            return "drafts: FreeDraftId после первого " + id2;
        service.SaveDraft(second, id2);

        IReadOnlyList<PresetDraftInfo> drafts = service.ListDrafts();
        if (drafts.Count != 3 || !drafts.Any(d => d.Id == id1) || !drafts.Any(d => d.Id == id2))
            return "drafts: ListDrafts " + drafts.Count;
        if (service.LoadDraft(id1)?.Manifest?.Name != "Первый")
            return "drafts: LoadDraft(id)";
        if (service.LoadDraft("нет-такого") != null)
            return "drafts: LoadDraft отсутствующего не null";

        // Delete one draft, keep the rest.
        service.DeleteDraft(id2);
        if (service.ListDrafts().Count != 2)
            return "drafts: DeleteDraft не удалил папку";

        // Name rules: case-insensitive, no collision with user presets or drafts.
        string busyManifest = PresetJsonText("busy", "Занято");
        WritePresetFolder(paths.UserRoot, "busy", busyManifest);
        if (!service.NameExists("Занято") || !service.NameExists("зАнЯтО"))
            return "names: NameExists не игнорирует регистр";
        if (service.NameExists("Свободно"))
            return "names: NameExists нашёл несуществующее имя";
        if (service.FreeName("Занято") != "Занято-0001")
            return "names: FreeName " + service.FreeName("Занято");
        if (!service.NameExists("Первый"))
            return "names: черновик не участвует в NameExists";
        if (service.NameExists("занято", exceptId: "busy"))
            return "names: exceptId не исключает пресет";

        // FreeId checks a file, not only folders.
        string blocker = Path.Combine(paths.UserRoot, "surface-copy");
        File.WriteAllText(blocker, "x");
        if (service.FreeId("surface") != "surface-copy-2")
            return "names: FreeId не учёл файл " + service.FreeId("surface");
        Directory.CreateDirectory(Path.Combine(paths.UserRoot, "surface-copy-2"));
        if (service.FreeId("surface") != "surface-copy-3")
            return "names: FreeId не учёл папку " + service.FreeId("surface");

        // Promote moves the draft folder into the user root and removes the draft.
        var promoteManifest = new PresetManifest
        {
            SchemaVersion = 1, Id = id1, Name = "Первый", Runtime = PresetRuntime.Scripts
        };
        string promoteId = "promoted";
        PresetEntry? promoted = service.PromoteDraft(promoteManifest, id1, promoteId, "Первый",
            overwrite: false, out IReadOnlyList<PresetDiagnostic> promoteDiagnostics);
        if (promoted == null)
            return "drafts: PromoteDraft " + string.Join("; ", promoteDiagnostics);
        if (!File.Exists(Path.Combine(paths.UserRoot, promoteId, PresetJson.FileName)))
            return "drafts: пресет не появился в пользовательском каталоге";
        if (Directory.Exists(service.DraftPath(id1)))
            return "drafts: черновик остался после переноса";
        if (!service.NameExists("Первый") || service.NameExists("Первый", exceptId: promoteId))
            return "drafts: имя перенесённого пресета";

        return "ok";
    }
}
