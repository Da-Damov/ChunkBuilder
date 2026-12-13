using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

/// <summary>Model, validator and names of the v2 preset rework (SF1).</summary>
public class GenerationReworkTests
{
    [Fact]
    public void Manifest_DefaultsAndNestedExtrasSurviveRoundTrip()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "model");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, PresetJson.FileName);
        File.WriteAllText(path, """
        {
          "schemaVersion": 2,
          "id": "model",
          "name": "Модель",
          "custom": { "keep": [1, 2] },
          "run": { "customRun": 7 },
          "layers": [ "layers/01-слой" ]
        }
        """);
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-слой"));
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"l\", \"name\": \"L\", \"steps\": [ { \"id\": \"s\", \"script\": \"x.cubic\" } ], \"customLayer\": { \"keep\": true } }");

        Assert.True(PresetJson.TryReadManifest(path, out PresetManifest? manifest, out _));
        Assert.NotNull(manifest);
        Assert.NotNull(manifest!.Extra);
        Assert.True(manifest.Extra!.ContainsKey("custom"));
        Assert.NotNull(manifest.Run.Extra);
        Assert.True(manifest.Run.Extra!.ContainsKey("customRun"));
        Assert.Equal(2, manifest.SchemaVersion);

        string text = PresetJson.Serialize(manifest);
        File.WriteAllText(path, text);
        Assert.True(PresetJson.TryReadManifest(path, out PresetManifest? again, out _));
        Assert.NotNull(again);
        Assert.NotNull(again!.Extra);
        Assert.True(again.Extra!.ContainsKey("custom"));
    }

    [Fact]
    public void Layer_Validation_ReportsFieldAndPathProblems()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "bad");
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-слой"));
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 2, \"id\": \"bad\", \"name\": \"Bad\", \"layers\": [ \"layers/01-слой\" ] }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"Bad Id\", \"name\": \"L\", \"color\": \"red\", \"steps\": [ "
            + "{ \"id\": \"s\", \"script\": \"missing.cubic\" }, "
            + "{ \"id\": \"s\", \"script\": \"missing.cubic\" } ] }");

        PresetLoadResult load = PresetLoader.Load(folder);
        Assert.True(load.Entry.IsBroken);
        Assert.Contains(load.Diagnostics, d => d.Code == PresetDiagnosticCodes.FieldInvalid
                                              && d.Message.Contains("layer.id"));
        Assert.Contains(load.Diagnostics, d => d.Code == PresetDiagnosticCodes.FieldInvalid
                                              && d.Message.Contains("layer.color"));
        Assert.Contains(load.Diagnostics, d => d.Code == PresetDiagnosticCodes.FileMissing);
        Assert.Contains(load.Diagnostics, d => d.Code == PresetDiagnosticCodes.StepDuplicate);
    }

    [Fact]
    public void SharedPath_Escape_IsRejected()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "escape");
        Directory.CreateDirectory(Path.Combine(folder, "layers", "01-слой"));
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 2, \"id\": \"escape\", \"name\": \"Escape\", \"layers\": [ \"layers/01-слой\" ] }");
        File.WriteAllText(Path.Combine(folder, "layers", "01-слой", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"l\", \"name\": \"L\", \"steps\": [ "
            + "{ \"id\": \"s\", \"script\": \"shared/../outside.cubic\" } ] }");

        PresetLoadResult load = PresetLoader.Load(folder);
        Assert.True(load.Entry.IsBroken);
        Assert.Contains(load.Diagnostics, d => d.Code == PresetDiagnosticCodes.SharedPathInvalid);
    }

    [Fact]
    public void Names_And_FreeNames()
    {
        using var fixture = new PresetFixture();
        var manifest = new PresetManifest { SchemaVersion = 2, Id = "busy", Name = "Занято" };
        fixture.Service.Save(manifest);
        Assert.True(fixture.Service.NameExists("Занято"));
        Assert.True(fixture.Service.NameExists("зАнЯтО"));
        Assert.False(fixture.Service.NameExists("Свободно"));
        Assert.Equal("Занято-0001", fixture.Service.FreeName("Занято"));
        string blocker = Path.Combine(fixture.Paths.UserRoot, "surface-copy");
        File.WriteAllText(blocker, "x");
        Assert.Equal("surface-copy-2", fixture.Service.FreeId("surface"));
    }
}
