using System.Text.Json;
using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

/// <summary>Model, validator, compiler, drafts and names of the gen01 preset rework.</summary>
public class GenerationReworkTests
{
    static TerrainPresetSettings Terrain() => new()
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

    static PresetManifest TerrainManifest(bool node, bool fallback, int scriptNodes = 0)
    {
        var manifest = new PresetManifest
        {
            SchemaVersion = 1,
            Id = "t",
            Name = "T",
            Runtime = PresetRuntime.Terrain,
            Terrain = fallback ? Terrain() : null
        };
        var layer = new PresetLayer { Id = "terrain", Name = "Рельеф" };
        if (node)
        {
            layer.Nodes.Add(new PresetNode
            {
                Id = "terrain", Kind = PresetNodeKind.Terrain, Terrain = Terrain()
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

        if (node || scriptNodes > 0)
            manifest.Layers.Add(layer);
        return manifest;
    }

    [Fact]
    public void Manifest_DefaultsAndNestedExtrasSurviveRoundTrip()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "model");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, PresetJson.FileName);
        File.WriteAllText(path, """
        {
          "schemaVersion": 1,
          "id": "model",
          "name": "Модель",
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
        """);

        Assert.True(PresetJson.TryReadManifest(path, out PresetManifest? manifest, out _));
        PresetNode node = manifest!.Layers[0].Nodes[0];
        Assert.True(node.Enabled);
        Assert.Equal(PresetNodeKind.Terrain, node.Kind);
        Assert.NotNull(node.Terrain);
        Assert.Contains("customNode", node.Extra!);
        Assert.Contains("customTerrain", node.Terrain!.Extra!);
        Assert.True(manifest.Run.Overwrite);
        Assert.Contains("customRun", manifest.Run.Extra!);
        Assert.Empty(manifest.Layers[0].DisabledBuilds);

        node.Enabled = false;
        manifest.Run.Overwrite = false;
        PresetJson.Save(path, manifest);
        Assert.True(PresetJson.TryReadManifest(path, out PresetManifest? again, out _));
        Assert.False(again!.Layers[0].Nodes[0].Enabled);
        Assert.False(again.Run.Overwrite);
        Assert.Contains("customNode", again.Layers[0].Nodes[0].Extra!);
    }

    [Fact]
    public void TerrainNode_ResolvesBeforeFallback_AndParityWithLegacy()
    {
        using var fixture = new PresetFixture();
        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);

        PresetManifest nodeManifest = TerrainManifest(node: true, fallback: false);
        Assert.DoesNotContain(PresetValidator.Validate(nodeManifest, fixture.Root.Root),
            d => d.Severity == PresetSeverity.Error);
        TerrainPresetSettings? resolved = PresetOperation.ResolveTerrain(nodeManifest);
        Assert.NotNull(resolved);
        Assert.Equal(Terrain().Seed, resolved!.Seed);

        PresetManifest both = TerrainManifest(node: true, fallback: true);
        both.Terrain!.BaseHeight = 99;
        Assert.Contains(PresetValidator.Validate(both, fixture.Root.Root),
            d => d.Code == PresetDiagnosticCodes.TerrainDuplicate && d.Severity == PresetSeverity.Error);
        Assert.Equal(20, PresetOperation.ResolveTerrain(both)!.BaseHeight);

        PresetManifest legacy = TerrainManifest(node: false, fallback: true);
        byte[] expected = WorldGenerator.BuildChunk(legacy.Terrain!.ToRequest(span, 5, 1), 0, 0, 0);
        byte[] actual = WorldGenerator.BuildChunk(resolved.ToRequest(span, 5, 1), 0, 0, 0);
        Assert.Equal(expected, actual);
        Assert.Equal(5, PresetOperation.EffectiveSeed(nodeManifest, 5));
        Assert.Equal(1, PresetOperation.EffectiveLight(nodeManifest, null));
    }

    [Fact]
    public void TerrainNode_RulesAreEnforcedWithStableCodes()
    {
        using var fixture = new PresetFixture();

        PresetManifest missing = TerrainManifest(node: false, fallback: false);
        Assert.Contains(PresetValidator.Validate(missing, fixture.Root.Root),
            d => d.Code == PresetDiagnosticCodes.TerrainMissing);

        PresetManifest duplicate = TerrainManifest(node: true, fallback: false);
        duplicate.Layers[0].Nodes.Add(new PresetNode
        {
            Id = "second", Kind = PresetNodeKind.Terrain, Terrain = Terrain()
        });
        Assert.Contains(PresetValidator.Validate(duplicate, fixture.Root.Root),
            d => d.Code == PresetDiagnosticCodes.TerrainNodeInvalid);

        PresetManifest withScript = TerrainManifest(node: true, fallback: false, scriptNodes: 1);
        Assert.Contains(PresetValidator.Validate(withScript, fixture.Root.Root),
            d => d.Code == PresetDiagnosticCodes.TerrainNodeInvalid);

        PresetManifest valid = TerrainManifest(node: true, fallback: false);
        PresetCompileResult compiled = PresetCompiler.Compile(valid, fixture.Root.Root);
        Assert.False(compiled.Ok);
        Assert.Contains(compiled.Diagnostics, d => d.Code == PresetDiagnosticCodes.TerrainNotScripts);
    }

    [Fact]
    public void Compiler_SkipsDisabledLayersAndNodes()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("compile");

        var manifest = new PresetManifest
        {
            SchemaVersion = 1,
            Id = "compile",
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

        PresetCompileResult result = PresetCompiler.Compile(manifest, folder);

        Assert.True(result.Ok, string.Join("; ", result.Diagnostics));
        Assert.Equal(new[] { "Включён" }, result.Layers);
        ScriptInstance instance = Assert.Single(result.Instances);
        Assert.Equal("on.a", instance.Name);
    }

    [Fact]
    public void Drafts_LiveInFolders_AndLegacySingleFileIsMigrated()
    {
        using var fixture = new PresetFixture();
        var service = fixture.Service;

        // Legacy single-file draft with one asset.
        Directory.CreateDirectory(fixture.Paths.DraftDir);
        File.WriteAllText(Path.Combine(fixture.Paths.DraftDir, PresetJson.FileName),
            PresetJson.Serialize(new PresetManifest { SchemaVersion = 1, Id = "legacy", Name = "Старый" }));
        Directory.CreateDirectory(Path.Combine(fixture.Paths.DraftDir, "scripts"));
        File.WriteAllText(Path.Combine(fixture.Paths.DraftDir, "scripts", "старый.cubic"), "x = 1\n");

        IReadOnlyList<PresetDraftInfo> migrated = service.ListDrafts(out IReadOnlyList<PresetDiagnostic> messages);
        Assert.Contains(migrated, d => d.Id == "legacy");
        Assert.Contains(messages, d => d.Code == PresetDiagnosticCodes.DraftMigration);
        Assert.True(File.Exists(Path.Combine(service.DraftPath("legacy"), "scripts", "старый.cubic")));
        Assert.False(File.Exists(Path.Combine(fixture.Paths.DraftDir, PresetJson.FileName)));

        string first = service.FreeDraftId("draft");
        Assert.Equal("draft", first);
        Assert.True(service.SaveDraft(new PresetManifest { SchemaVersion = 1, Name = "Первый" }, first).Ok);
        Assert.Null(service.LoadDraft("нет-такого"));
        Assert.Equal("Первый", service.LoadDraft(first)!.Manifest!.Name);

        string second = service.FreeDraftId("draft");
        Assert.Equal("draft-2", second);
        service.SaveDraft(new PresetManifest { SchemaVersion = 1, Name = "Второй" }, second);
        Assert.Equal(2, service.ListDrafts().Count(d => d.Id is "draft" or "draft-2"));

        service.DeleteDraft(second);
        Assert.Null(service.LoadDraft(second));
    }

    [Fact]
    public void Names_AreCaseInsensitive_AndFreeIdSeesFiles()
    {
        using var fixture = new PresetFixture();
        var service = fixture.Service;
        fixture.WritePreset("busy", PresetTestData.Manifest("busy", "Занято"));

        Assert.True(service.NameExists("Занято"));
        Assert.True(service.NameExists("зАнЯтО"));
        Assert.False(service.NameExists("Свободно"));
        Assert.False(service.NameExists("занято", exceptId: "busy"));
        Assert.Equal("Занято-0001", service.FreeName("Занято"));

        File.WriteAllText(Path.Combine(fixture.Paths.UserRoot, "surface-copy"), "x");
        Assert.Equal("surface-copy-2", service.FreeId("surface"));
        Directory.CreateDirectory(Path.Combine(fixture.Paths.UserRoot, "surface-copy-2"));
        Assert.Equal("surface-copy-3", service.FreeId("surface"));
    }

    [Fact]
    public void Promote_MovesDraftIntoUserRoot()
    {
        using var fixture = new PresetFixture();
        var manifest = new PresetManifest { SchemaVersion = 1, Id = "draft", Name = "Черновик" };
        fixture.Service.SaveDraft(manifest);
        string draftFolder = fixture.Service.DraftPath("draft");
        Directory.CreateDirectory(Path.Combine(draftFolder, "scripts"));
        File.WriteAllText(Path.Combine(draftFolder, "scripts", "x.cubic"),
            PresetTestData.GeneratorScript);

        PresetEntry? promoted = fixture.Service.PromoteDraft(manifest, "promoted", "Итог", false,
            out IReadOnlyList<PresetDiagnostic> diagnostics);

        Assert.NotNull(promoted);
        Assert.DoesNotContain(diagnostics, d => d.Severity == PresetSeverity.Error);
        Assert.Equal("promoted", promoted!.Id);
        Assert.Equal("Итог", promoted.Name);
        Assert.False(Directory.Exists(draftFolder));
        Assert.True(File.Exists(Path.Combine(promoted.FolderPath, "scripts", "x.cubic")));
    }

    [Fact]
    public void PresetRunSettings_OverwriteDefaultsOn_ButExplicitFalseSurvives()
    {
        using var fixture = new PresetFixture();
        string path = Path.Combine(fixture.Root.Root, "run.json");
        File.WriteAllText(path, "{ \"schemaVersion\": 1, \"id\": \"r\", \"name\": \"R\" }");
        Assert.True(PresetJson.TryReadManifest(path, out PresetManifest? defaults, out _));
        Assert.True(defaults!.Run.Overwrite);

        File.WriteAllText(path, "{ \"schemaVersion\": 1, \"id\": \"r\", \"name\": \"R\", "
                                 + "\"run\": { \"overwrite\": false } }");
        Assert.True(PresetJson.TryReadManifest(path, out PresetManifest? explicitFalse, out _));
        Assert.False(explicitFalse!.Run.Overwrite);
    }
}
