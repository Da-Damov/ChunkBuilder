using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class PresetOperationTests
{
    static PresetLoadResult Load(PresetFixture fixture, string folder)
    {
        PresetLoadResult load = fixture.Service.Load(folder);
        Assert.NotNull(load.Manifest);
        return load;
    }

    static PresetRunOptions Options(PresetFixture fixture, string folder, PresetManifest manifest,
        string world, ChunkSpan span, bool dryRun = false, bool overwrite = false) => new()
    {
        PresetRoot = folder,
        Manifest = manifest,
        WorldPath = world,
        Span = span,
        Seed = 7,
        OverwriteExisting = overwrite,
        DryRun = dryRun,
        DataPaths = new DataPaths(fixture.DataRoot)
    };

    static string World(PresetFixture fixture, string name = "world")
    {
        string world = Path.Combine(fixture.Root.Root, name);
        Directory.CreateDirectory(world);
        return world;
    }

    [Fact]
    public void DryRun_WritesNothing()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string world = World(fixture);

        OperationResult result = PresetOperation.Run(
            Options(fixture, folder, manifest, world, new ChunkSpan(0, 0, 0, 0, 0, 0), dryRun: true));

        Assert.Equal("dry-run", result.Status);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(world, 0, 0, 0)));
    }

    [Fact]
    public void Run_WritesValidChunk_AndIsDeterministic()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string world = World(fixture);
        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);

        OperationResult first = PresetOperation.Run(Options(fixture, folder, manifest, world, span));
        Assert.Equal("ok", first.Status);
        string chunk = ChunkFiles.ChunkPath(world, 0, 0, 0);
        byte[] bytes = File.ReadAllBytes(chunk);
        Assert.True(ChunkRle.TryValidate(bytes, out string error), error);

        OperationResult second = PresetOperation.Run(
            Options(fixture, folder, manifest, world, span, overwrite: true));
        Assert.Equal("ok", second.Status);
        Assert.Equal(bytes, File.ReadAllBytes(chunk));
    }

    [Fact]
    public void ExistingChunk_IsSkipped_UnlessOverwrite()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string world = World(fixture);
        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);

        Assert.Equal("ok", PresetOperation.Run(Options(fixture, folder, manifest, world, span)).Status);
        string chunk = ChunkFiles.ChunkPath(world, 0, 0, 0);
        byte[] generated = File.ReadAllBytes(chunk);

        ChunkFiles.WriteFilled(world, 0, 0, 0, 1, 0);
        byte[] filled = File.ReadAllBytes(chunk);
        Assert.NotEqual(generated, filled);

        OperationResult skipped = PresetOperation.Run(Options(fixture, folder, manifest, world, span));
        Assert.Equal("ok", skipped.Status);
        Assert.Equal(filled, File.ReadAllBytes(chunk));
        Assert.Contains(skipped.Warnings, w => w.Contains("Пропущено существующих чанков", StringComparison.Ordinal));

        OperationResult overwritten = PresetOperation.Run(
            Options(fixture, folder, manifest, world, span, overwrite: true));
        Assert.Equal("ok", overwritten.Status);
        Assert.Equal(generated, File.ReadAllBytes(chunk));
    }

    [Fact]
    public void TerrainRun_MatchesGenerateOperation()
    {
        using var fixture = new PresetFixture();
        string folder = Path.Combine(fixture.PresetsRoot, "terrain");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"terrain\", \"name\": \"Рельеф\", \"runtime\": \"terrain\", "
            + "\"terrain\": { \"mode\": \"beautiful\", \"seed\": 7, \"baseHeight\": 30, \"amplitude\": 55, "
            + "\"frequency\": 0.04, \"fadeWidth\": 10, \"flatHeight\": 0, \"waterLevel\": 0, "
            + "\"riverDepth\": 5, \"coalPercent\": 1, \"ironPercent\": 1, \"goldPercent\": 1, "
            + "\"waterfalls\": true, \"sunLevel\": 1 } }");
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        var span = new ChunkSpan(0, 0, 0, 1, 0, 1);
        string worldA = World(fixture, "a");
        string worldB = World(fixture, "b");

        OperationResult preset = PresetOperation.Run(Options(fixture, folder, manifest, worldA, span));
        Assert.Equal("ok", preset.Status);

        GenerationRequest request = manifest.Terrain!.ToRequest(span, 7, 1);
        GeneratePlan plan = GenerateOperation.BuildPlan(worldB, request);
        Assert.True(plan.Ok, string.Join("; ", plan.Errors));
        OperationPlan operation = GenerateOperation.BuildOperation(worldB, request, plan);
        OperationResult generated = new OperationRunner(new DataPaths(fixture.DataRoot))
            .Run(operation, new OperationOptions());
        Assert.Equal("ok", generated.Status);

        foreach ((int cx, int cy, int cz) in span.Enumerate())
        {
            string a = ChunkFiles.ChunkPath(worldA, cx, cy, cz);
            string b = ChunkFiles.ChunkPath(worldB, cx, cy, cz);
            Assert.True(File.Exists(a), a);
            Assert.True(File.Exists(b), b);
            Assert.Equal(File.ReadAllBytes(b), File.ReadAllBytes(a));
        }
    }

    [Fact]
    public void BuildPlan_CountsChunksWithoutWriting()
    {
        using var fixture = new PresetFixture();
        string folder = fixture.WritePreset("p");
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string world = World(fixture);
        ChunkFiles.WriteFilled(world, 0, 0, 0, 3, 0);
        var span = new ChunkSpan(0, 0, 0, 1, 0, 0); // two chunks

        PresetPlan plan = PresetOperation.BuildPlan(folder, manifest, span, world, overwrite: false);

        Assert.True(plan.Ok, string.Join("\n", plan.Diagnostics));
        Assert.Equal(2, plan.TotalChunks);
        Assert.Equal(1, plan.SkipChunks);
        Assert.Equal(1, plan.CreateChunks);
        Assert.Single(plan.Layers);
        Assert.Single(plan.Instances);

        PresetPlan overwrite = PresetOperation.BuildPlan(folder, manifest, span, world, overwrite: true);
        Assert.Equal(1, overwrite.OverwriteChunks);
        Assert.Equal(0, overwrite.SkipChunks);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(world, 1, 0, 0)));
    }
}
