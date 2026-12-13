using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

/// <summary>SF1: the shipped built-in presets are still v1: read-only legacy, not runnable.</summary>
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
    public void BuiltInPreset_IsLegacyV1_ReadOnlyAndNotCompiled(string name)
    {
        string folder = Path.Combine(PresetsRoot(), name);
        PresetLoadResult load = PresetCatalog.LoadFolder(folder, PresetSource.BuiltIn);

        Assert.True(load.Ok, name + ":\n" + string.Join("\n", load.Diagnostics));
        Assert.True(load.Entry.IsLegacyV1, name + ": встроенный пресет должен быть legacy v1");
        Assert.True(load.ReadOnly);
        Assert.NotNull(load.Manifest);

        // The new compiler refuses v1 presets.
        PresetCompileResult compiled = PresetCompiler.Compile(load.Manifest!, folder);
        Assert.False(compiled.Ok);
        Assert.Contains(compiled.Diagnostics, d => d.Code == PresetDiagnosticCodes.V1Legacy
                                                  && d.Severity == PresetSeverity.Error);
    }
}
