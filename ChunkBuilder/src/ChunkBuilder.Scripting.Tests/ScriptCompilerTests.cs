using System;
using System.IO;
using System.Linq;
using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class ScriptCompilerTests
{
    [Fact]
    public void EmptyFolder_ReportsMissingScripts()
    {
        using var root = TestWorld.Create("cubic-empty", seed: null);

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });

        Assert.False(result.Ok);
        Assert.Null(result.Program);
        ScriptDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(ScriptDiagnosticCodes.ScriptsNotFound, diagnostic.Code);
        Assert.Equal(ScriptSeverity.Error, diagnostic.Severity);
        Assert.Contains("Скрипты не найдены", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(root.Root, diagnostic.File);
    }

    [Fact]
    public void MissingFolder_ReportsRootNotFound()
    {
        using var root = TestWorld.Create("cubic-missing", seed: null);
        string missing = Path.Combine(root.Root, "нет-папки");

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = missing });

        Assert.False(result.Ok);
        ScriptDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(ScriptDiagnosticCodes.ScriptRootNotFound, diagnostic.Code);
        Assert.Contains(missing, diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingEntryFile_ReportsEntryNotFound()
    {
        using var root = TestWorld.Create("cubic-entry", seed: null);

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = root.Root,
            EntryFile = Path.Combine(root.Root, "нет.cubic")
        });

        Assert.False(result.Ok);
        ScriptDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(ScriptDiagnosticCodes.EntryFileNotFound, diagnostic.Code);
    }

    [Fact]
    public void MissingRecipe_ReportsRecipeNotFound()
    {
        using var root = TestWorld.Create("cubic-recipe", seed: null);

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = root.Root,
            RecipePath = Path.Combine(root.Root, "рецепт.cubic")
        });

        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptDiagnosticCodes.RecipeNotFound);
    }

    [Fact]
    public void ValidScript_ParsesAndCompiles()
    {
        using var root = TestWorld.Create("cubic-skeleton", seed: null);
        File.WriteAllText(Path.Combine(root.Root, "пещеры.cubic"), "функция пещеры(чанк):\n    вернуть\n");

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });

        Assert.True(result.Ok);
        Assert.NotNull(result.Program);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ScriptDiscovery_IsRecursiveAndOrdinalSorted()
    {
        using var root = TestWorld.Create("cubic-order", seed: null);
        Directory.CreateDirectory(Path.Combine(root.Root, "подпапка"));
        File.WriteAllText(Path.Combine(root.Root, "b.cubic"), "");
        File.WriteAllText(Path.Combine(root.Root, "a.cubic"), "");
        File.WriteAllText(Path.Combine(root.Root, "подпапка", "c.cubic"), "");
        File.WriteAllText(Path.Combine(root.Root, "не-скрипт.txt"), "");

        List<string> files = ScriptCompiler.FindScripts(root.Root, null, null);

        Assert.Equal(new[] { "a.cubic", "b.cubic", "c.cubic" },
            files.Select(Path.GetFileName).ToArray());
    }

    [Fact]
    public void RecipeFile_IsNotATopLevelModule()
    {
        using var root = TestWorld.Create("cubic-recipe-skip", seed: null);
        File.WriteAllText(Path.Combine(root.Root, "генератор.cubic"),
            "функция г(чанк):\n    вернуть\n");
        File.WriteAllText(Path.Combine(root.Root, "рецепт.cubic"), "режим = авто\n");

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
    }

    [Fact]
    public void SingleEntryFile_UsesEntryInsteadOfFolder()
    {
        using var root = TestWorld.Create("cubic-single", seed: null);
        string script = Path.Combine(root.Root, "один.cubic");
        File.WriteAllText(script, "");

        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = root.Root,
            EntryFile = script
        });

        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        Assert.Empty(result.Diagnostics);
    }
}
