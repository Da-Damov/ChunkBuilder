using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

/// <summary>
/// S9 acceptance: every shipped example compiles, and every example runs on a synthetic
/// TestWorld chunk (including the village that reads a real .bsbuild).
/// </summary>
public class ExamplesTests
{
    static string ExamplesRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "примеры");
            if (Directory.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Папка примеры не найдена от " + AppContext.BaseDirectory);
    }

    public static IEnumerable<object[]> Folders() =>
        Directory.GetDirectories(ExamplesRoot())
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new object[] { Path.GetFileName(path) });

    [Theory]
    [MemberData(nameof(Folders))]
    public void Example_Compiles(string name)
    {
        string folder = Path.Combine(ExamplesRoot(), name);
        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = folder });

        Assert.True(result.Ok, name + ":\n" + string.Join("\n", result.Diagnostics));
        Assert.NotEmpty(result.Program!.Generators);
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void Example_RunsOnSyntheticWorld(string name)
    {
        using TestWorld world = TestWorld.Create("example-" + name, seed: null);
        using TestWorld data = TestWorld.Create("example-data-" + name, seed: null);

        OperationResult result = ScriptOperation.Run(new ScriptRunOptions
        {
            ScriptRoot = Path.Combine(ExamplesRoot(), name),
            WorldPath = world.Root,
            Span = new ChunkSpan(0, 0, 0, 0, 0, 0),
            Seed = 42,
            DataPaths = new DataPaths(data.Root)
        });

        Assert.True(result.Status == "ok",
            name + ": " + result.Status + " " + string.Join("; ", result.Errors));
        Assert.True(File.Exists(ChunkFiles.ChunkPath(world.Root, 0, 0, 0)), name + ": чанк не записан");
        byte[] bytes = File.ReadAllBytes(ChunkFiles.ChunkPath(world.Root, 0, 0, 0));
        Assert.True(ChunkRle.TryValidate(bytes, out string error), name + ": " + error);
    }

    [Fact]
    public void Village_PlacesChestAndSignFromTheArchive()
    {
        using TestWorld world = TestWorld.Create("example-village", seed: null);
        using TestWorld data = TestWorld.Create("example-village-data", seed: null);

        OperationResult result = ScriptOperation.Run(new ScriptRunOptions
        {
            ScriptRoot = Path.Combine(ExamplesRoot(), "деревня"),
            WorldPath = world.Root,
            Span = new ChunkSpan(0, 0, 0, 0, 0, 0),
            Seed = 1,
            DataPaths = new DataPaths(data.Root)
        });

        Assert.Equal("ok", result.Status);
        Assert.True(File.Exists(ChestFile.ChestPath(world.Root, 9, 1, 9)), "сундук не размещён");
        SignEntry sign = Assert.Single(SignFile.ReadFile(SignFile.SignPath(world.Root)).Signs);
        Assert.Equal((11, 1, 7, "Деревня"), (sign.X, sign.Y, sign.Z, sign.Text));
    }
}
