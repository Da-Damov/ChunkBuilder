using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class ResolverTests
{
    static void Write(TestWorld root, string relative, string text)
    {
        string path = Path.Combine(root.Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    static ScriptCompileResult Compile(TestWorld root, string? recipe = null)
        => ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root, RecipePath = recipe });

    static void AssertOk(ScriptCompileResult result)
        => Assert.True(result.Ok, string.Join("\n", result.Diagnostics));

    static GeneratorDescriptor Generator(ScriptCompileResult result, string name)
        => Assert.Single(result.Program!.Generators, g => g.Name == name);

    // ------------------------------------------------------------ auto mode

    [Fact]
    public void AutoMode_OneInstancePerGenerator_InOrder()
    {
        using var root = TestWorld.Create("cubic-auto", seed: null);
        Write(root, "a.cubic",
            "@генератор(\"горы\", слой=\"рельеф\", порядок=2)\n" +
            "функция горы(чанк):\n    вернуть\n");
        Write(root, "b.cubic",
            "@генератор(\"пещеры\", слой=\"пещеры\", порядок=1)\n" +
            "функция пещеры(чанк):\n    параметр плотность = 0.5\n    вернуть\n");

        ScriptCompileResult result = Compile(root);

        AssertOk(result);
        Assert.Equal(new[] { "пещеры", "горы" }, result.Program!.Instances.Select(i => i.Name));
        Assert.Equal(new[] { "пещеры", "рельеф" }, result.Program.Layers);
        Assert.False(result.Program.RecipeIsManual);
        GeneratorDescriptor caves = Generator(result, "пещеры");
        Assert.Equal("b::пещеры", caves.QualifiedName);
        Assert.Equal(new[] { "плотность" },
            caves.Parameters.Select(p => p.Name));
        Assert.Equal("number", caves.Parameters[0].Type);
    }

    [Fact]
    public void DuplicateShortNames_GetQualifiedInstanceNames()
    {
        using var root = TestWorld.Create("cubic-dupe", seed: null);
        Write(root, "a.cubic", "@генератор(\"г\")\nфункция г(чанк):\n    вернуть\n");
        Write(root, "b.cubic", "@генератор(\"г\")\nфункция г(чанк):\n    вернуть\n");

        ScriptCompileResult result = Compile(root);

        AssertOk(result);
        Assert.Equal(new[] { "a::г", "b::г" }, result.Program!.Instances.Select(i => i.Name));
    }

    // ------------------------------------------------------------ recipe

    [Fact]
    public void ManualRecipe_BuildsInstancesAndKeepsManualFlag()
    {
        using var root = TestWorld.Create("cubic-recipe", seed: null);
        Write(root, "лес/деревья.cubic",
            "@генератор(\"деревья\", слой=\"растительность\")\n" +
            "функция деревья(чанк):\n    параметр плотность = 2\n    вернуть\n");
        Write(root, "рецепт.cubic",
            "режим = ручной\n" +
            "слои = [\"постройки\"]\n" +
            "тайга = использовать \"лес/деревья::деревья\" с { плотность: 20 }\n");

        ScriptCompileResult result = Compile(root);

        AssertOk(result);
        ScriptInstance instance = Assert.Single(result.Program!.Instances);
        Assert.Equal("тайга", instance.Name);
        Assert.Equal("растительность", instance.Layer);
        Assert.Equal(20L, instance.Parameters["плотность"]);
        Assert.True(result.Program.RecipeIsManual);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.LayerNotInRecipe
                                                && d.Severity == ScriptSeverity.Warning);
    }

    [Fact]
    public void RecipeLayerList_OrdersLayers()
    {
        using var root = TestWorld.Create("cubic-layers", seed: null);
        Write(root, "a.cubic",
            "@генератор(\"г\", слой=\"б\", порядок=1)\nфункция г(чанк):\n    вернуть\n");
        Write(root, "рецепт.cubic",
            "слои = [\"б\", \"а\"]\n" +
            "г1 = использовать \"a::г\"\n" +
            "г2 = использовать \"a::г\" в слое \"а\"\n");

        ScriptCompileResult result = Compile(root);

        AssertOk(result);
        Assert.Equal(new[] { "б", "а" }, result.Program!.Layers);
        Assert.Equal(new[] { "г1", "г2" }, result.Program.Instances.Select(i => i.Name));
    }

    [Fact]
    public void RecipeParameterDefaults_AreFilledAndNotShared()
    {
        using var root = TestWorld.Create("cubic-defaults", seed: null);
        Write(root, "a.cubic",
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    параметр теги = [\"a\", \"b\"]\n" +
            "    вернуть\n");
        Write(root, "рецепт.cubic",
            "один = использовать \"a::г\"\n" +
            "два = использовать \"a::г\"\n");

        ScriptCompileResult result = Compile(root);

        AssertOk(result);
        var one = result.Program!.Instances[0].Parameters["теги"] as List<object?>;
        var two = result.Program.Instances[1].Parameters["теги"] as List<object?>;
        Assert.NotNull(one);
        Assert.NotNull(two);
        Assert.NotSame(one, two);
    }

    // ------------------------------------------------------------ errors

    [Fact]
    public void UnknownGenerator_IsAnErrorWithSuggestion()
    {
        using var root = TestWorld.Create("cubic-unknown-gen", seed: null);
        Write(root, "a.cubic", "@генератор(\"пещеры\")\nфункция пещеры(чанк):\n    вернуть\n");
        Write(root, "рецепт.cubic", "х = использовать \"пещер\"\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        ScriptDiagnostic diagnostic = Assert.Single(result.Diagnostics,
            d => d.Code == ScriptDiagnosticCodes.UnknownGenerator);
        Assert.Contains("пещеры", diagnostic.Message);
    }

    [Fact]
    public void AmbiguousShortName_IsAnError()
    {
        using var root = TestWorld.Create("cubic-ambiguous", seed: null);
        Write(root, "a.cubic", "@генератор(\"г\")\nфункция г(чанк):\n    вернуть\n");
        Write(root, "b.cubic", "@генератор(\"г\")\nфункция г(чанк):\n    вернуть\n");
        Write(root, "рецепт.cubic", "х = использовать \"г\"\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.UnknownGenerator
                                                && d.Message.Contains("неоднозначен"));
    }

    [Fact]
    public void ModulePathWithSingleGenerator_MayOmitName()
    {
        using var root = TestWorld.Create("cubic-module-path", seed: null);
        Write(root, "лес/деревья.cubic", "@генератор(\"деревья\")\nфункция деревья(чанк):\n    вернуть\n");
        Write(root, "рецепт.cubic", "х = использовать \"лес/деревья\"\n");

        ScriptCompileResult result = Compile(root);

        AssertOk(result);
        Assert.Equal("лес/деревья::деревья", Assert.Single(result.Program!.Instances).Generator);
    }

    [Fact]
    public void UnknownParameter_IsAnErrorWithSuggestion()
    {
        using var root = TestWorld.Create("cubic-unknown-param", seed: null);
        Write(root, "a.cubic",
            "@генератор(\"г\")\nфункция г(чанк):\n    параметр плотность = 1\n    вернуть\n");
        Write(root, "рецепт.cubic", "х = использовать \"a::г\" с { плотностьь: 2 }\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        ScriptDiagnostic diagnostic = Assert.Single(result.Diagnostics,
            d => d.Code == ScriptDiagnosticCodes.UnknownParameter);
        Assert.Contains("плотность", diagnostic.Message);
    }

    [Fact]
    public void ParameterTypeMismatch_IsAnError()
    {
        using var root = TestWorld.Create("cubic-param-type", seed: null);
        Write(root, "a.cubic",
            "@генератор(\"г\")\nфункция г(чанк):\n    параметр n = 1\n    вернуть\n");
        Write(root, "рецепт.cubic", "х = использовать \"a::г\" с { n: \"строка\" }\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.ParameterTypeMismatch);
    }

    [Fact]
    public void DuplicateGeneratorInModule_IsAnError()
    {
        using var root = TestWorld.Create("cubic-dup-gen", seed: null);
        Write(root, "a.cubic",
            "@генератор(\"г\")\nфункция г(чанк):\n    вернуть\n" +
            "@генератор(\"г\")\nфункция д(чанк):\n    вернуть\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.DuplicateGenerator);
    }

    [Fact]
    public void ImportCycle_IsAnError()
    {
        using var root = TestWorld.Create("cubic-cycle", seed: null);
        Write(root, "a.cubic", "импорт \"b\"\n");
        Write(root, "b.cubic", "импорт \"a\"\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.ImportCycle);
    }

    [Fact]
    public void ImportOutsideRoot_IsAnError()
    {
        using var root = TestWorld.Create("cubic-outside", seed: null);
        Write(root, "a.cubic", "импорт \"../секрет\"\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.ImportOutsideRoot);
    }

    [Fact]
    public void MissingImport_IsAnError()
    {
        using var root = TestWorld.Create("cubic-missing-import", seed: null);
        Write(root, "a.cubic", "импорт \"нет/такого\"\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.ImportNotFound);
    }

    [Fact]
    public void ImportedModule_IsLoadedInEntryMode()
    {
        using var root = TestWorld.Create("cubic-entry-import", seed: null);
        Write(root, "библиотека.cubic",
            "@генератор(\"либа\", слой=\"с\")\nфункция либа(чанк):\n    вернуть\n");
        Write(root, "основной.cubic", "импорт \"библиотека\"\n");

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = root.Root,
            EntryFile = Path.Combine(root.Root, "основной.cubic")
        });

        AssertOk(result);
        Assert.Contains(result.Program!.Generators, g => g.Name == "либа");
    }

    // ------------------------------------------------------------ signatures

    [Fact]
    public void ClassGenerator_ExposesParametersAndExecuteMethod()
    {
        using var root = TestWorld.Create("cubic-class", seed: null);
        Write(root, "a.cubic",
            "@генератор(\"дом\", слой=\"постройки\")\n" +
            "класс дом(база):\n" +
            "    параметр высота = 3\n" +
            "    функция выполнить(себя, чанк):\n" +
            "        вернуть\n");

        ScriptCompileResult result = Compile(root);

        AssertOk(result);
        GeneratorDescriptor descriptor = Generator(result, "дом");
        Assert.Equal(new[] { "высота" }, descriptor.Parameters.Select(p => p.Name));
        Assert.Equal("3", descriptor.Parameters[0].Default!.ToString());
        Assert.Equal("chunk", descriptor.StateMode);
    }

    [Fact]
    public void FunctionGeneratorWithTwoParameters_IsAnError()
    {
        using var root = TestWorld.Create("cubic-signature", seed: null);
        Write(root, "a.cubic", "@генератор(\"г\")\nфункция г(чанк, лишний):\n    вернуть\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.InvalidGeneratorSignature);
    }

    [Fact]
    public void ClassWithoutExecute_IsAnError()
    {
        using var root = TestWorld.Create("cubic-class-signature", seed: null);
        Write(root, "a.cubic", "@генератор(\"д\")\nкласс д:\n    параметр x = 1\n");

        ScriptCompileResult result = Compile(root);

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.InvalidGeneratorSignature);
    }

    [Fact]
    public void StateAndIsolation_FromDecorator()
    {
        using var root = TestWorld.Create("cubic-state", seed: null);
        Write(root, "a.cubic",
            "@генератор(\"г\", состояние=\"прогон\", изолированно=истина, радиус=2)\n" +
            "функция г(чанк):\n    вернуть\n");

        ScriptCompileResult result = Compile(root);

        AssertOk(result);
        GeneratorDescriptor descriptor = Generator(result, "г");
        Assert.Equal("run", descriptor.StateMode);
        Assert.True(descriptor.Isolated);
        Assert.Equal(2, descriptor.Radius);
        Assert.Equal(Resolver.DefaultLayer, descriptor.Layer);
    }
}
