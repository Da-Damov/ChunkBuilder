using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class ScriptPreviewTests
{
    static PresetLoadResult Load(PresetFixture fixture, string folder)
    {
        PresetLoadResult load = fixture.Service.Load(folder);
        Assert.NotNull(load.Manifest);
        return load;
    }

    static Heightmap Preview(PresetFixture fixture, string folder, ChunkSpan span, int seed = 5,
        int step = 1, CancellationToken token = default)
    {
        PresetLoadResult load = Load(fixture, folder);
        return PresetPreview.Run(new PresetPreviewOptions
        {
            PresetRoot = folder,
            Manifest = load.Manifest!,
            Span = span,
            Seed = seed,
            Step = step,
            CancellationToken = token
        });
    }

    [Fact]
    public void Preview_BuildsHeightmap_WithoutWriting()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        string[] before = Directory.GetFiles(fixture.Root.Root, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).ToArray();

        Heightmap map = Preview(fixture, folder, new ChunkSpan(0, 0, 0, 0, 0, 0), token: TestContext.Current.CancellationToken);

        string[] after = Directory.GetFiles(fixture.Root.Root, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Assert.Equal(before, after);
        Assert.Equal((32, 32), (map.Width, map.Depth));
        Assert.Equal(1, map.Step);
        Assert.Equal(6, map.SurfaceY[map.Index(0, 0)]);
        Assert.Equal(WorldGenerator.Stone, map.TopBlockId[map.Index(0, 0)]);
        Assert.Equal(int.MinValue, map.WaterLevel);
        Assert.Equal((6, 6), (map.MinY, map.MaxY));
    }

    [Fact]
    public void Preview_RecordsWaterLevelAndTopBlock()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p",
            PresetTestData.Manifest("p",
                layers: PresetTestData.ScriptLayer(script: "scripts/вода.cubic", generator: "вода", parameters: "{}")),
            scriptName: "scripts/вода.cubic",
            script: "@генератор(\"вода\")\n" +
                    "функция вода(чанк):\n" +
                    "    чанк.поставить(\"water\", 5, 10, 5)\n");

        Heightmap map = Preview(fixture, folder, new ChunkSpan(0, 0, 0, 0, 0, 0), token: TestContext.Current.CancellationToken);

        Assert.Equal(10, map.WaterLevel);
        Assert.False(map.WaterLevelTint);
        Assert.Equal(WorldGenerator.Water, map.TopBlockId[map.Index(5, 5)]);
        Assert.Equal(11, map.SurfaceY[map.Index(5, 5)]);
    }

    [Fact]
    public void Preview_IgnoresNeighbourWritesOutsideTheRunSpan()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p",
            PresetTestData.Manifest("p",
                layers: PresetTestData.ScriptLayer(script: "scripts/сосед.cubic", generator: "сосед", parameters: "{}")),
            scriptName: "scripts/сосед.cubic",
            script: "@генератор(\"сосед\", радиус=1)\n" +
                    "функция сосед(чанк):\n" +
                    "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
                    "    чанк.поставить(\"gold\", 0, 32, 0)\n");

        Heightmap map = Preview(fixture, folder, new ChunkSpan(0, 0, 0, 0, 0, 0),
            token: TestContext.Current.CancellationToken);

        // The gold block goes to chunk (0,1,0), outside the span: the runner never saves it,
        // so the preview must not show it either.
        Assert.Equal(WorldGenerator.Stone, map.TopBlockId[map.Index(0, 0)]);
        Assert.Equal(1, map.SurfaceY[map.Index(0, 0)]);
    }

    [Fact]
    public void Preview_StepIsRaisedToKeepTheMapSmall()
    {
        var span = new ChunkSpan(0, 0, 0, 15, 0, 15); // 16x16 chunks = 512 blocks per side

        Assert.Equal(2, ScriptPreview.EffectiveStep(span, 1));
        Assert.Equal(4, ScriptPreview.EffectiveStep(span, 4));
        Assert.Equal(1, ScriptPreview.EffectiveStep(new ChunkSpan(0, 0, 0, 0, 0, 0), 1));
    }

    [Fact]
    public void Preview_StepSamplesTheMap()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        var span = new ChunkSpan(0, 0, 0, 1, 0, 1);

        Heightmap map = Preview(fixture, folder, span, step: 4, token: TestContext.Current.CancellationToken);

        Assert.Equal(4, map.Step);
        Assert.Equal(63 / 4 + 1, map.Width);
        Assert.Equal(63 / 4 + 1, map.Depth);
    }

    [Fact]
    public void Preview_IsCancellable()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            Preview(fixture, folder, new ChunkSpan(0, 0, 0, 0, 0, 0), token: cancellation.Token));
    }

    [Fact]
    public void TerrainPreview_MatchesTheGeneratorHeightmap()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "terrain");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"terrain\", \"name\": \"Рельеф\", \"runtime\": \"terrain\", "
            + "\"terrain\": { \"mode\": \"beautiful\", \"seed\": 9, \"baseHeight\": 30, \"amplitude\": 55, "
            + "\"frequency\": 0.04, \"fadeWidth\": 10, \"flatHeight\": 0, \"waterLevel\": 0, "
            + "\"riverDepth\": 5, \"coalPercent\": 1, \"ironPercent\": 1, \"goldPercent\": 1, "
            + "\"waterfalls\": true, \"sunLevel\": 1 } }");
        PresetLoadResult load = Load(fixture, folder);
        var span = new ChunkSpan(0, 0, 0, 1, 0, 1);

        Heightmap preset = PresetPreview.Run(new PresetPreviewOptions
        {
            PresetRoot = folder,
            Manifest = load.Manifest!,
            Span = span,
            Seed = 9,
            Step = 3
        });
        GenerationRequest request = load.Manifest!.Terrain!.ToRequest(span, 9, 1);
        Heightmap direct = WorldGenerator.SampleHeightmap(request, 3, TestContext.Current.CancellationToken);

        Assert.Equal(direct.SurfaceY, preset.SurfaceY);
        Assert.Equal(direct.TopBlockId, preset.TopBlockId);
        Assert.Equal((direct.Width, direct.Depth, direct.Step), (preset.Width, preset.Depth, preset.Step));
    }
}
