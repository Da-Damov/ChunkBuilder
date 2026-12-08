using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

/// <summary>P7: the result never depends on the thread count.</summary>
public class ParallelGenerationTests
{
    static readonly ChunkSpan Span = new(0, 0, 0, 2, 0, 1);

    [Fact]
    public void Terrain_IsByteIdenticalForOneTwoAndFourThreads()
    {
        using var fixture = new PresetFixture("threads-terrain");
        var request = new GenerationRequest
        {
            Span = Span,
            Mode = GenerationMode.Terrain,
            Seed = 77,
            BaseHeight = 25,
            Amplitude = 30,
            Frequency = 0.05,
            FadeWidth = 8,
            WaterLevel = 0,
            RiverDepth = 5,
            CoalPercent = 10,
            IronPercent = 5,
            GoldPercent = 2,
            Waterfalls = true,
            SunLevel = 3
        };

        var results = new Dictionary<int, Dictionary<string, byte[]>>();
        foreach (int threads in new[] { 1, 2, 4 })
        {
            string world = Path.Combine(fixture.Root.Root, "world-" + threads);
            Directory.CreateDirectory(world);
            GeneratePlan plan = GenerateOperation.BuildPlan(world, request);
            Assert.True(plan.Ok, string.Join("; ", plan.Errors));
            OperationPlan operation = GenerateOperation.BuildOperation(world, request, plan, threads);
            OperationResult result = new OperationRunner(new DataPaths(Path.Combine(fixture.Root.Root, "data")))
                .Run(operation, new OperationOptions { CancellationToken = TestContext.Current.CancellationToken });
            Assert.Equal("ok", result.Status);
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach ((int cx, int cy, int cz) in Span.Enumerate())
            {
                string path = ChunkFiles.ChunkPath(world, cx, cy, cz);
                files[ChunkFiles.RegionName(cx, cy, cz) + "/" + ChunkFiles.ChunkName(cx, cy, cz)] =
                    File.ReadAllBytes(path);
            }

            results[threads] = files;
        }

        foreach (int threads in new[] { 2, 4 })
        {
            Assert.Equal(results[1].Keys, results[threads].Keys);
            foreach (string path in results[1].Keys)
                Assert.Equal(results[1][path], results[threads][path]);
        }
    }

    [Fact]
    public void Scripts_AreByteIdenticalForOneTwoAndFourThreads()
    {
        using var fixture = new PresetFixture("threads-scripts");
        string scripts = Path.Combine(fixture.Root.Root, "scripts");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(scripts, "генераторы.cubic"),
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    для x в 0..31:\n" +
            "        чанк.поставить(\"stone\", x, чанк.случайно(0, 31), 0)\n" +
            "    чанк.сундук(1, 0, 0, { Apple: чанк.случайно(1, 3) })\n" +
            "    чанк.табличка(2, 0, 0, \"т\")\n");

        var results = new Dictionary<int, Dictionary<string, byte[]>>();
        foreach (int threads in new[] { 1, 2, 4 })
        {
            string world = Path.Combine(fixture.Root.Root, "world-" + threads);
            Directory.CreateDirectory(world);
            OperationResult result = ScriptOperation.Run(new ScriptRunOptions
            {
                ScriptRoot = scripts,
                WorldPath = world,
                Span = Span,
                Seed = 9,
                Threads = threads,
                DataPaths = new DataPaths(Path.Combine(fixture.Root.Root, "data-" + threads))
            });
            Assert.Equal("ok", result.Status);

            // Every produced file (all chunks, chests and Sign), not just the first chunk.
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(world, "*", SearchOption.AllDirectories)
                         .OrderBy(path => path, StringComparer.Ordinal))
            {
                string relative = Path.GetRelativePath(world, file).Replace('\\', '/');
                files[relative] = File.ReadAllBytes(file);
            }

            Assert.NotEmpty(files);
            results[threads] = files;
        }

        foreach (int threads in new[] { 2, 4 })
        {
            Assert.Equal(results[1].Keys, results[threads].Keys);
            foreach (string path in results[1].Keys)
                Assert.Equal(results[1][path], results[threads][path]);
        }
    }

    [Fact]
    public void Scripts_WithRadiusFallBackToOneThread()
    {
        using var fixture = new PresetFixture("threads-fallback");
        string scripts = Path.Combine(fixture.Root.Root, "scripts");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(scripts, "генераторы.cubic"),
            "@генератор(\"г\", радиус=1)\n" +
            "функция г(чанк):\n" +
            "    чанк.поставить(\"stone\", 0, 0, 0)\n");
        string world = Path.Combine(fixture.Root.Root, "world");
        Directory.CreateDirectory(world);

        OperationResult result = ScriptOperation.Run(new ScriptRunOptions
        {
            ScriptRoot = scripts,
            WorldPath = world,
            Span = new ChunkSpan(0, 0, 0, 0, 0, 0),
            Seed = 1,
            Threads = 4,
            DataPaths = new DataPaths(Path.Combine(fixture.Root.Root, "data"))
        });

        Assert.Equal("ok", result.Status);
        Assert.Contains(result.Warnings, w => w.Contains("Многопоточность недоступна", StringComparison.Ordinal));
        Assert.True(File.Exists(ChunkFiles.ChunkPath(world, 0, 0, 0)));
    }

    [Fact]
    public void Scripts_ParallelCancellationStopsWithoutWriting()
    {
        using var fixture = new PresetFixture("threads-cancel");
        string scripts = Path.Combine(fixture.Root.Root, "scripts");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(scripts, "генераторы.cubic"),
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    чанк.поставить(\"stone\", 0, 0, 0)\n");
        string world = Path.Combine(fixture.Root.Root, "world");
        Directory.CreateDirectory(world);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        OperationResult result = ScriptOperation.Run(new ScriptRunOptions
        {
            ScriptRoot = scripts,
            WorldPath = world,
            Span = Span,
            Seed = 1,
            Threads = 4,
            CancellationToken = cancellation.Token,
            DataPaths = new DataPaths(Path.Combine(fixture.Root.Root, "data"))
        });

        Assert.Equal("cancelled", result.Status);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(world, 0, 0, 0)));
    }

    [Fact]
    public void IsolatedWrites_DoNotLeakBetweenChunks()
    {
        using var fixture = new PresetFixture("threads-isolated");
        string scripts = Path.Combine(fixture.Root.Root, "scripts");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(scripts, "генераторы.cubic"),
            "@генератор(\"изо\", isolated=true, радиус=1)\n" +
            "функция изо(чанк):\n" +
            "    если чанк.x == 0 и чанк.z == 0:\n" +
            "        чанк.поставить(\"stone\", 32, 5, 5)\n" +
            "    если чанк.x == 1:\n" +
            "        если чанк.блок(0, 5, 5) == \"stone\":\n" +
            "            чанк.поставить(\"gold\", 6, 5, 5)\n");
        string world = Path.Combine(fixture.Root.Root, "world");
        Directory.CreateDirectory(world);

        OperationResult result = ScriptOperation.Run(new ScriptRunOptions
        {
            ScriptRoot = scripts,
            WorldPath = world,
            Span = new ChunkSpan(0, 0, 0, 1, 0, 0),
            Seed = 1,
            DataPaths = new DataPaths(Path.Combine(fixture.Root.Root, "data"))
        });

        Assert.True(result.Status == "ok", string.Join("; ", result.Errors));
        (ushort Id, byte Data)[] blocks =
            PresetTestData.Unpack(ChunkFiles.ChunkPath(world, 1, 0, 0));
        Assert.Equal(1, blocks[ChunkBuffer.Index(6, 5, 5)].Id); // air, no leaked gold
    }
}
