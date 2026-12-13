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
        string folder = fixture.WritePreset("p", PresetTestData.Manifest("p", "П"));

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.Equal(new[] { "layer" }, result.Layers);
        ScriptInstance instance = Assert.Single(result.Instances);
        Assert.Equal("layer.surface", instance.Name);
        Assert.Equal("layers/01-слой/scripts/генераторы::г", instance.Generator);
        Assert.Equal("layer", instance.Layer);
        Assert.Equal(5L, instance.Parameters["высота"]);
        Assert.Equal("stone", instance.Parameters["блок"]);
    }

    [Fact]
    public void Compile_MultipleLayersAndSteps_InOrder()
    {
        using var fixture = new PresetFixture();
        string first = Path.Combine(fixture.PresetsRoot, "p");
        Directory.CreateDirectory(Path.Combine(first, "layers", "01-слой", "scripts"));
        File.WriteAllText(Path.Combine(first, PresetJson.FileName),
            "{ \"schemaVersion\": 2, \"id\": \"p\", \"name\": \"П\", \"layers\": [ \"layers/01-слой\", \"layers/02-общий\" ] }");
        File.WriteAllText(Path.Combine(first, "layers", "01-слой", PresetLayerFile.FileName),
            PresetTestData.LayerJson("first", "Первый"));
        File.WriteAllText(Path.Combine(first, "layers", "01-слой", "scripts", "генераторы.cubic"), PresetTestData.GeneratorScript);
        Directory.CreateDirectory(Path.Combine(first, "layers", "02-общий"));
        File.WriteAllText(Path.Combine(first, "layers", "02-общий", PresetLayerFile.FileName),
            PresetTestData.LayerJson("second", "Второй"));
        string shared = Path.Combine(first, "shared", "scripts");
        Directory.CreateDirectory(shared);
        File.WriteAllText(Path.Combine(shared, "общий.cubic"),
            "@генератор(\"о\")\nфункция о(чанк):\n    чанк.поставить(\"gold\", 0, 0, 0)\n");
        File.WriteAllText(Path.Combine(first, "layers", "02-общий", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"second\", \"name\": \"Второй\", \"steps\": [ { "
            + "\"id\": \"s\", \"script\": \"shared/scripts/общий.cubic\", \"generator\": \"о\" } ] }");

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, first).Manifest!, first);

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.Equal(new[] { "first", "second" }, result.Layers);
        Assert.Equal(new[] { "first.surface", "second.s" }, result.Instances.Select(i => i.Name));
        Assert.Equal("shared/scripts/общий::о", result.Instances[1].Generator);
    }

    [Fact]
    public void Compile_DisabledLayerAndStep_IsSkipped()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "p");
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-off", "scripts"));
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 2, \"id\": \"p\", \"name\": \"П\", \"layers\": [ \"layers/01-off\" ] }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-off", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"off\", \"name\": \"Выключен\", \"enabled\": false, "
            + "\"steps\": [ { \"id\": \"a\", \"script\": \"scripts/x.cubic\" } ] }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-off", "scripts", "x.cubic"),
            PresetTestData.GeneratorScript);

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.Null(result.Program);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.Empty
                                               && d.Severity == PresetSeverity.Warning);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == PresetSeverity.Error);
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
        string folder = Path.Combine(fixture.PresetsRoot, "p");
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-слой", "scripts"));
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 2, \"id\": \"p\", \"name\": \"П\", \"layers\": [ \"layers/01-слой\" ] }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"layer\", \"name\": \"Слой\", \"steps\": [ "
            + "{ \"id\": \"surface\", \"script\": \"scripts/г.cubic\" } ] }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", "scripts", "г.cubic"),
            "@генератор(\"а\")\nфункция а(чанк):\n    чанк.поставить(\"stone\", 0, 0, 0)\n"
            + "@генератор(\"б\")\nфункция б(чанк):\n    чанк.поставить(\"stone\", 0, 0, 0)\n");

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.GeneratorMissing);
    }

    [Fact]
    public void UnknownParameter_IsMappedToPresetCode()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "p");
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-слой", "scripts"));
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 2, \"id\": \"p\", \"name\": \"П\", \"layers\": [ \"layers/01-слой\" ] }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"layer\", \"name\": \"Слой\", \"steps\": [ "
            + "{ \"id\": \"surface\", \"script\": \"scripts/г.cubic\", \"generator\": \"г\", "
            + "\"parameters\": { \"нет\": 1 } } ] }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", "scripts", "г.cubic"), PresetTestData.GeneratorScript);

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.ParameterUnknown);
    }

    [Fact]
    public void EmptyPreset_CompilesWithWarningOnly()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p", PresetTestData.Manifest("p", "П", ""), withScript: false);

        PresetCompileResult result = PresetCompiler.Compile(Load(fixture, folder).Manifest!, folder);

        Assert.Null(result.Program);
        Assert.Contains(result.Diagnostics, d => d.Code == PresetDiagnosticCodes.Empty
                                               && d.Severity == PresetSeverity.Warning);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == PresetSeverity.Error);
    }

    [Fact]
    public void ScriptCompilerExtraModules_DuplicateOfARealFile_IsRejected()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = folder,
            ExtraModules = new Dictionary<string, string>
            {
                ["layers/01-слой/scripts/генераторы"] = "функция другое(чанк):\n    вернуть\n"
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
