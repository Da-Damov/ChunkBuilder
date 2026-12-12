using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

/// <summary>
/// P8 acceptance: every shipped built-in preset is valid, compiles (scripts) and runs on a
/// synthetic one-chunk world.
/// </summary>
public class BuiltInPresetTests
{
    static string PresetsRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "Presets");
            if (Directory.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Папка Presets не найдена от " + AppContext.BaseDirectory);
    }

    public static IEnumerable<object[]> Folders() =>
        Directory.GetDirectories(PresetsRoot())
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new object[] { Path.GetFileName(path) });

    [Theory]
    [MemberData(nameof(Folders))]
    public void BuiltInPreset_IsValidAndRuns(string name)
    {
        string folder = Path.Combine(PresetsRoot(), name);
        PresetLoadResult load = PresetCatalog.LoadFolder(folder, PresetSource.BuiltIn);

        Assert.True(load.Ok, name + ":\n" + string.Join("\n", load.Diagnostics));
        Assert.False(load.ReadOnly);
        PresetManifest manifest = load.Manifest!;
        Assert.Equal(name, manifest.Id);

        if (manifest.Runtime == PresetRuntime.Scripts)
        {
            PresetCompileResult compiled = PresetCompiler.Compile(manifest, folder);
            Assert.True(compiled.Ok, name + ":\n" + string.Join("\n", compiled.Diagnostics));
            Assert.NotEmpty(compiled.Instances);
        }
        else
        {
            Assert.NotNull(manifest.Terrain);
            Assert.Empty(manifest.Layers);
        }

        using TestWorld world = TestWorld.Create("builtin-" + name, seed: null);
        using TestWorld data = TestWorld.Create("builtin-data-" + name, seed: null);
        OperationResult result = PresetOperation.Run(new PresetRunOptions
        {
            PresetRoot = folder,
            Manifest = manifest,
            WorldPath = world.Root,
            Span = new ChunkSpan(0, 0, 0, 0, 0, 0),
            Threads = 2,
            DataPaths = new DataPaths(data.Root)
        });

        Assert.True(result.Status == "ok", name + ": " + result.Status + " " + string.Join("; ", result.Errors));
        string chunk = ChunkFiles.ChunkPath(world.Root, 0, 0, 0);
        Assert.True(File.Exists(chunk), name + ": чанк не записан");
        Assert.True(ChunkRle.TryValidate(File.ReadAllBytes(chunk), out string error), name + ": " + error);
    }
}
