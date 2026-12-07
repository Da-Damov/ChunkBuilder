using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class PresetCompilerTests
{
    static PresetLoadResult Load(PresetFixture fixture, string folder)
    {
        PresetLoadResult load = fixture.Service.Load(folder);
        Assert.NotNull(load.Manifest);
        return load;
    }

    [Fact]
    public void Compile_BuildsLayersAndInstances()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p", PresetTestData.Manifest("p", "П",
            layers: "[ { \"id\": \"terrain\", \"name\": \"Рельеф\", \"nodes\": [ "
                    + "{ \"id\": \"surface\", \"kind\": \"script\", \"script\": \"scripts/генераторы.cubic\", "
                    + "\"generator\": \"г\", \"parameters\": { \"высота\": 5 } } ] }, "
                    + "{ \"id\": \"empty\", \"name\": \"Пустой\", \"nodes\": [] } ]"));

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.Equal(new[] { "Рельеф", "Пустой" }, result.Layers);
        ScriptInstance instance = Assert.Single(result.Instances);
        Assert.Equal("terrain.surface", instance.Name);
        Assert.Equal("scripts/генераторы::г", instance.Generator);
        Assert.Equal("Рельеф", instance.Layer);
        Assert.Equal(5L, instance.Parameters["высота"]);
        Assert.Equal("stone", instance.Parameters["блок"]);
    }

    [Fact]
    public void Compile_IsEquivalentToAManualRecipe()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        string recipePath = Path.Combine(fixture.Root.Root, "manual-recipe.cubic");
        File.WriteAllText(recipePath,
            "режим = ручной\n" +
            "слои = [\"Рельеф\"]\n" +
            "surface1 = использовать \"scripts/генераторы::г\" в слое \"Рельеф\" с { \"высота\": 5 }\n");

        PresetCompileResult preset = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);
        ScriptCompileResult manual = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = folder,
            RecipePath = recipePath
        });

        Assert.True(preset.Ok, string.Join("\n", preset.Diagnostics));
        Assert.True(manual.Ok, string.Join("\n", manual.Diagnostics));
        Assert.Equal(manual.Program!.Layers, preset.Layers);
        Assert.Equal(manual.Program.Instances.Count, preset.Instances.Count);
        Assert.Equal("terrain.surface", preset.Instances[0].Name);
        for (int i = 0; i < preset.Instances.Count; i++)
        {
            ScriptInstance expected = manual.Program.Instances[i];
            ScriptInstance actual = preset.Instances[i];
            Assert.Equal(expected.Generator, actual.Generator);
            Assert.Equal(expected.Layer, actual.Layer);
            Assert.Equal(expected.Parameters.Keys.OrderBy(k => k, StringComparer.Ordinal),
                actual.Parameters.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (string key in expected.Parameters.Keys)
                Assert.Equal(expected.Parameters[key], actual.Parameters[key]);
        }

        // The script uses no randomness, so the instance name cannot change the bytes:
        // preset and manual recipe must write the same chunk.
        string worldA = Path.Combine(fixture.Root.Root, "world-a");
        string worldB = Path.Combine(fixture.Root.Root, "world-b");
        Directory.CreateDirectory(worldA);
        Directory.CreateDirectory(worldB);
        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);
        var data = new DataPaths(fixture.DataRoot);
        OperationResult presetRun = PresetOperation.Run(new PresetRunOptions
        {
            PresetRoot = folder,
            Manifest = Load(fixture, folder).Manifest!,
            WorldPath = worldA,
            Span = span,
            Seed = 7,
            DataPaths = data
        });
        OperationResult manualRun = ScriptOperation.Run(new ScriptRunOptions
        {
            ScriptRoot = folder,
            RecipePath = recipePath,
            WorldPath = worldB,
            Span = span,
            Seed = 7,
            DataPaths = data
        });
        Assert.Equal("ok", presetRun.Status);
        Assert.Equal("ok", manualRun.Status);
        Assert.Equal(
            File.ReadAllBytes(ChunkFiles.ChunkPath(worldB, 0, 0, 0)),
            File.ReadAllBytes(ChunkFiles.ChunkPath(worldA, 0, 0, 0)));
    }

    [Fact]
    public void ParameterKeys_AreSortedOrdinalInTheRecipe()
    {
        SourceSpan at = SourceSpan.At(1, 1);
        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["z"] = 1L,
            ["a"] = "x",
            ["m"] = new List<object?> { true, null }
        };

        DictExpr expr = PresetCompiler.ParametersExpr(parameters, at);

        Assert.Equal(new[] { "a", "m", "z" }, expr.Entries.Select(e => e.Key).ToArray());
        Assert.IsType<StringExpr>(expr.Entries[0].Value);
        Assert.IsType<ListExpr>(expr.Entries[1].Value);
        Assert.IsType<NumberExpr>(expr.Entries[2].Value);
    }

    [Fact]
    public void Compile_IsDeterministic()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        PresetManifest manifest = Load(fixture, folder).Manifest!;

        PresetCompileResult first = PresetCompiler.Compile(manifest, folder);
        PresetCompileResult second = PresetCompiler.Compile(manifest, folder);

        Assert.Equal(first.Instances.Select(i => i.Name), second.Instances.Select(i => i.Name));
        Assert.Equal(first.Layers, second.Layers);
        Assert.Equal(
            AstPrinter.Print(PresetCompiler.ParametersExpr(first.Instances[0].Parameters, SourceSpan.At(1, 1))),
            AstPrinter.Print(PresetCompiler.ParametersExpr(second.Instances[0].Parameters, SourceSpan.At(1, 1))));
    }

    [Fact]
    public void MissingGenerator_IsMappedToPresetCode()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p", PresetTestData.Manifest("p",
            layers: PresetTestData.ScriptLayer(generator: "нет-такого")));

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.GeneratorMissing);
    }

    [Fact]
    public void UnknownParameter_IsMappedToPresetCode()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p", PresetTestData.Manifest("p",
            layers: PresetTestData.ScriptLayer(parameters: "{ \"нет\": 1 }")));

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.ParameterUnknown);
    }

    [Fact]
    public void EmptyPreset_CompilesWithWarningOnly()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p", PresetTestData.Manifest("p", layers: "[]"));

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.Null(result.Program);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.Empty
                                               && d.Severity == PresetSeverity.Warning);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == PresetSeverity.Error);
    }

    [Fact]
    public void AutoBuild_TemplateContainsHeaderDecoratorAndPlacement()
    {
        var layer = new PresetLayer { Id = "builds", Name = "Постройки" };
        var node = new PresetNode
        {
            Id = "village",
            Kind = PresetNodeKind.Build,
            Build = "builds/дом.bsbuild",
            Placement = new BuildPlacement
            {
                Mode = BuildPlacementMode.Random,
                ChancePercent = 7,
                Anchor = BuildAnchor.Surface,
                Offset = new[] { 3, 4, 5 },
                MinY = 2,
                MaxY = 30,
                Radius = 2
            }
        };

        string wrapper = AutoBuildTemplateV1.Render(layer, node);

        Assert.StartsWith(AutoBuildTemplateV1.Header, wrapper, StringComparison.Ordinal);
        Assert.Contains("@генератор(\"place\", слой=\"Постройки\", радиус=2)", wrapper, StringComparison.Ordinal);
        Assert.Contains("если чанк.случайно(0, 99) >= 7:", wrapper, StringComparison.Ordinal);
        Assert.Contains("x = 3", wrapper, StringComparison.Ordinal);
        Assert.Contains("y = 4", wrapper, StringComparison.Ordinal);
        Assert.Contains("z = 5", wrapper, StringComparison.Ordinal);
        Assert.Contains("h = чанк.высота(x, z)", wrapper, StringComparison.Ordinal);
        Assert.Contains("если y < 2 или y > 30:", wrapper, StringComparison.Ordinal);
        Assert.Contains("дом = постройка(\"builds/дом.bsbuild\")", wrapper, StringComparison.Ordinal);
        Assert.Contains("чанк.сундук(", wrapper, StringComparison.Ordinal);
        Assert.Contains("чанк.табличка(", wrapper, StringComparison.Ordinal);
        Assert.Equal("_preset/auto/builds.village", AutoBuildTemplateV1.ModulePath(layer, node));
    }

    [Fact]
    public void AutoBuild_PlacesBlocksChestAndSign_AcrossChunkBoundary()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("village",
            PresetTestData.Manifest("village", "Деревня", layers: PresetTestData.BuildLayer()));
        PresetTestData.WriteBuild(Path.Combine(folder, "builds", "дом.bsbuild"));
        PresetLoadResult load = fixture.Service.Load(folder);
        Assert.True(load.Ok, string.Join("\n", load.Diagnostics));

        string world = Path.Combine(fixture.Root.Root, "world");
        Directory.CreateDirectory(world);
        var span = new ChunkSpan(0, 0, 0, 1, 0, 1);
        OperationResult result = PresetOperation.Run(new PresetRunOptions
        {
            PresetRoot = folder,
            Manifest = load.Manifest!,
            WorldPath = world,
            Span = span,
            Seed = 1,
            DataPaths = new DataPaths(fixture.DataRoot)
        });

        Assert.Equal("ok", result.Status);
        (ushort Id, byte Data)[] center = PresetTestData.Unpack(ChunkFiles.ChunkPath(world, 0, 0, 0));
        Assert.Equal((8, (byte)1), center[ChunkBuffer.Index(16, 0, 16)]);
        (ushort Id, byte Data)[] neighbour = PresetTestData.Unpack(ChunkFiles.ChunkPath(world, 1, 0, 1));
        Assert.Equal((12, (byte)1), neighbour[ChunkBuffer.Index(4, 0, 4)]);
        Assert.True(File.Exists(ChestFile.ChestPath(world, 33, 0, 32)), "сундук не размещён");
        List<SignEntry> signs = SignFile.ReadFile(SignFile.SignPath(world)).Signs;
        Assert.Contains(signs, s => (s.X, s.Y, s.Z, s.Text) == (17, 0, 16, "т"));
    }

    [Fact]
    public void ExtraModules_CompileWithoutScriptFiles()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.Root.Root, "modules");
        Directory.CreateDirectory(folder);

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = folder,
            ExtraModules = new Dictionary<string, string>
            {
                ["_preset/auto/l.n"] =
                    "@генератор(\"place\")\nфункция place(чанк):\n    чанк.поставить(\"stone\", 0, 0, 0)\n"
            }
        });

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.Single(result.Program!.Instances);
        Assert.Equal("_preset/auto/l.n::place", result.Program.Instances[0].Generator);
    }

    [Fact]
    public void ExtraModules_DuplicateOfARealFile_IsRejected()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = folder,
            ExtraModules = new Dictionary<string, string>
            {
                ["scripts/генераторы"] = "функция другое(чанк):\n    вернуть\n"
            }
        });

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.ModuleDuplicate);
    }

    [Fact]
    public void RecipeAndRecipePath_AreMutuallyExclusive()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = folder,
            RecipePath = Path.Combine(folder, "recipe.cubic"),
            Recipe = new Recipe(SourceSpan.At(1, 1), Array.Empty<RecipeEntry>())
        });

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.RecipeConflict);
    }
}
