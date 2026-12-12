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
        string world, ChunkSpan span, bool dryRun = false, bool overwrite = false, bool rebuild = false,
        long? limit = null, CancellationToken token = default,
        IProgress<ScriptProgress>? progress = null) => new()
    {
        PresetRoot = folder,
        Manifest = manifest,
        WorldPath = world,
        Span = span,
        Seed = 7,
        OverwriteExisting = overwrite,
        DeleteExisting = rebuild,
        Limit = limit,
        CancellationToken = token,
        Progress = progress,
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

    [Fact]
    public void ToRequest_UsesTerrainSeedAndSun_UnlessOverridden()
    {
        var settings = new TerrainPresetSettings { Seed = 111, SunLevel = 7 };

        GenerationRequest fromTerrain = settings.ToRequest(new ChunkSpan(0, 0, 0, 0, 0, 0));
        Assert.Equal((111, 7), (fromTerrain.Seed, fromTerrain.SunLevel));

        GenerationRequest overridden = settings.ToRequest(new ChunkSpan(0, 0, 0, 0, 0, 0),
            seed: 5, sunLevel: 2);
        Assert.Equal((5, 2), (overridden.Seed, overridden.SunLevel));
    }

    [Fact]
    public void ToRequest_NormalizesFieldsAndBeautifulLikeTheOldUi()
    {
        var fields = new TerrainPresetSettings
        {
            Mode = GenerationMode.Fields,
            Amplitude = 42,
            FlatHeight = 9,
            Waterfalls = true
        };
        GenerationRequest fieldsRequest = fields.ToRequest(new ChunkSpan(0, 0, 0, 0, 0, 0));
        Assert.Equal(0, fieldsRequest.Amplitude);
        Assert.Equal(9, fieldsRequest.FlatHeight); // flat height belongs to Fields
        Assert.False(fieldsRequest.Waterfalls);

        var beautiful = new TerrainPresetSettings
        {
            Mode = GenerationMode.Beautiful,
            Amplitude = 55,
            FlatHeight = 9,
            Waterfalls = true
        };
        GenerationRequest beautifulRequest = beautiful.ToRequest(new ChunkSpan(0, 0, 0, 0, 0, 0));
        Assert.Equal(55, beautifulRequest.Amplitude);
        Assert.Equal(0, beautifulRequest.FlatHeight);
        Assert.True(beautifulRequest.Waterfalls);
    }

    [Fact]
    public void BuildPlan_Terrain_AppliesTheSoftLimit()
    {
        using var fixture = new PresetFixture();
        string folder = WriteTerrainPreset(fixture);
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        var span = new ChunkSpan(0, 0, 0, 9, 0, 0); // ten chunks

        PresetPlan full = PresetOperation.BuildPlan(folder, manifest, span);
        Assert.False(full.Limited);
        Assert.Equal(10, full.TotalChunks);

        PresetPlan limited = PresetOperation.BuildPlan(folder, manifest, span, limit: 4);
        Assert.True(limited.Limited);
        Assert.Equal(4, limited.Limit);
        Assert.Equal(4, limited.CreateChunks);
        Assert.Equal(10, limited.TotalChunks);
    }

    [Fact]
    public void TerrainRun_ReportsProgressAndUsesTerrainSeed()
    {
        using var fixture = new PresetFixture();
        string folder = WriteTerrainPreset(fixture);
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string world = World(fixture);
        var reports = new List<ScriptProgress>();

        OperationResult result = PresetOperation.Run(new PresetRunOptions
        {
            PresetRoot = folder,
            Manifest = manifest,
            WorldPath = world,
            Span = new ChunkSpan(0, 0, 0, 0, 0, 0),
            Progress = new SyncProgress(reports),
            DataPaths = new DataPaths(fixture.DataRoot)
        });

        Assert.Equal("ok", result.Status);
        Assert.NotEmpty(reports);
        Assert.All(reports, r => Assert.Equal("terrain", r.CurrentLayer));

        GenerationRequest request = manifest.Terrain!.ToRequest(new ChunkSpan(0, 0, 0, 0, 0, 0));
        Assert.Equal(7, request.Seed);
        Assert.Equal(4, request.SunLevel);
    }

    static string WriteTerrainPreset(PresetFixture fixture)
    {
        string folder = Path.Combine(fixture.PresetsRoot, "terrain");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"terrain\", \"name\": \"Рельеф\", \"runtime\": \"terrain\", "
            + "\"seed\": 99, \"defaultLight\": 3, "
            + "\"terrain\": { \"mode\": \"fields\", \"seed\": 7, \"baseHeight\": 10, \"amplitude\": 2, "
            + "\"frequency\": 0.1, \"fadeWidth\": 4, \"flatHeight\": 0, \"waterLevel\": 0, "
            + "\"riverDepth\": 3, \"coalPercent\": 0, \"ironPercent\": 0, \"goldPercent\": 0, "
            + "\"waterfalls\": false, \"sunLevel\": 4 } }");
        return folder;
    }

    sealed class SyncProgress : IProgress<ScriptProgress>
    {
        readonly List<ScriptProgress> reports;

        public SyncProgress(List<ScriptProgress> reports) => this.reports = reports;

        public void Report(ScriptProgress value) => reports.Add(value);
    }

    [Fact]
    public void TerrainRun_RebuildRecreatesExistingChunks()
    {
        using var fixture = new PresetFixture();
        string folder = WriteTerrainPreset(fixture);
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string world = World(fixture);
        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);
        string chunk = ChunkFiles.ChunkPath(world, 0, 0, 0);

        Assert.Equal("ok", PresetOperation.Run(Options(fixture, folder, manifest, world, span)).Status);
        byte[] expected = File.ReadAllBytes(chunk);

        ChunkFiles.WriteFilled(world, 0, 0, 0, 1, 0);
        byte[] corrupted = File.ReadAllBytes(chunk);
        Assert.NotEqual(expected, corrupted);

        OperationResult skipped = PresetOperation.Run(Options(fixture, folder, manifest, world, span));
        Assert.Equal("ok", skipped.Status);
        Assert.Equal(corrupted, File.ReadAllBytes(chunk));

        OperationResult rebuilt = PresetOperation.Run(
            Options(fixture, folder, manifest, world, span, rebuild: true));
        Assert.Equal("ok", rebuilt.Status);
        Assert.Equal(expected, File.ReadAllBytes(chunk));
        Assert.True(rebuilt.Deleted > 0);
    }

    [Fact]
    public void TerrainRun_LimitMatchesGenerateOperation()
    {
        using var fixture = new PresetFixture();
        string folder = WriteTerrainPreset(fixture);
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string presetWorld = World(fixture, "preset-world");
        string generateWorld = World(fixture, "generate-world");
        var span = new ChunkSpan(0, 0, 0, 9, 0, 0); // ten chunks
        const long limit = 4;

        OperationResult preset = PresetOperation.Run(
            Options(fixture, folder, manifest, presetWorld, span, limit: limit));
        Assert.Equal("ok", preset.Status);

        GenerationRequest request = manifest.Terrain!.ToRequest(span);
        GeneratePlan plan = GenerateOperation.BuildPlan(generateWorld, request, limit);
        Assert.True(plan.Ok, string.Join("; ", plan.Errors));
        OperationPlan operation = GenerateOperation.BuildOperation(generateWorld, request, plan);
        OperationResult generated = new OperationRunner(new DataPaths(fixture.DataRoot))
            .Run(operation, new OperationOptions());
        Assert.Equal("ok", generated.Status);

        int presetFiles = 0;
        for (int cx = 0; cx <= 9; cx++)
        {
            string presetChunk = ChunkFiles.ChunkPath(presetWorld, cx, 0, 0);
            string generateChunk = ChunkFiles.ChunkPath(generateWorld, cx, 0, 0);
            Assert.Equal(File.Exists(generateChunk), File.Exists(presetChunk));
            if (File.Exists(presetChunk))
            {
                presetFiles++;
                Assert.Equal(File.ReadAllBytes(generateChunk), File.ReadAllBytes(presetChunk));
            }
        }

        Assert.Equal(limit, presetFiles);
    }

    [Fact]
    public void TerrainRun_CancellationMatchesGenerateOperation()
    {
        using var fixture = new PresetFixture();
        string folder = WriteTerrainPreset(fixture);
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string presetWorld = World(fixture, "preset-world");
        string generateWorld = World(fixture, "generate-world");
        var span = new ChunkSpan(0, 0, 0, 1, 0, 0);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        OperationResult preset = PresetOperation.Run(Options(fixture, folder, manifest, presetWorld, span,
            token: cancellation.Token));
        Assert.Equal("cancelled", preset.Status);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(presetWorld, 0, 0, 0)));

        GenerationRequest request = manifest.Terrain!.ToRequest(span);
        GeneratePlan plan = GenerateOperation.BuildPlan(generateWorld, request);
        Assert.True(plan.Ok, string.Join("; ", plan.Errors));
        OperationPlan operation = GenerateOperation.BuildOperation(generateWorld, request, plan, 1,
            cancellation.Token);
        OperationResult generated = new OperationRunner(new DataPaths(fixture.DataRoot))
            .Run(operation, new OperationOptions { CancellationToken = cancellation.Token });
        Assert.Equal("cancelled", generated.Status);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(generateWorld, 0, 0, 0)));
    }

    [Fact]
    public void TerrainRun_ProgressMatchesGenerateOperation()
    {
        using var fixture = new PresetFixture();
        string folder = WriteTerrainPreset(fixture);
        PresetManifest manifest = Load(fixture, folder).Manifest!;
        string presetWorld = World(fixture, "preset-world");
        string generateWorld = World(fixture, "generate-world");
        var span = new ChunkSpan(0, 0, 0, 1, 0, 1); // four chunks
        var presetReports = new List<ScriptProgress>();

        OperationResult preset = PresetOperation.Run(Options(fixture, folder, manifest, presetWorld, span,
            progress: new SyncProgress(presetReports)));
        Assert.Equal("ok", preset.Status);

        var generateReports = new List<OperationProgress>();
        GenerationRequest request = manifest.Terrain!.ToRequest(span);
        GeneratePlan plan = GenerateOperation.BuildPlan(generateWorld, request);
        Assert.True(plan.Ok, string.Join("; ", plan.Errors));
        OperationPlan operation = GenerateOperation.BuildOperation(generateWorld, request, plan);
        OperationResult generated = new OperationRunner(new DataPaths(fixture.DataRoot))
            .Run(operation, new OperationOptions { Progress = new OperationSyncProgress(generateReports) });
        Assert.Equal("ok", generated.Status);

        Assert.NotEmpty(presetReports);
        Assert.Equal(
            generateReports.Select(r => (r.TotalFiles, r.DoneFiles)),
            presetReports.Select(r => (r.TotalChunks, r.DoneChunks)));
        Assert.All(presetReports, r => Assert.Equal("terrain", r.CurrentLayer));
    }

    sealed class OperationSyncProgress : IProgress<OperationProgress>
    {
        readonly List<OperationProgress> reports;

        public OperationSyncProgress(List<OperationProgress> reports) => this.reports = reports;

        public void Report(OperationProgress value) => reports.Add(value);
    }
}
