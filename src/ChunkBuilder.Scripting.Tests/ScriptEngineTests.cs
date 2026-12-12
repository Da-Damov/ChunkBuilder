using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class ScriptEngineTests
{
    static ScriptUnit Compile(string source, string? recipe = null)
    {
        using TestWorld root = TestWorld.Create("cubic-engine", seed: null);
        File.WriteAllText(Path.Combine(root.Root, "генераторы.cubic"), source);
        if (recipe != null)
            File.WriteAllText(Path.Combine(root.Root, "рецепт.cubic"), recipe);
        ScriptCompileResult result = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        Assert.True(result.Ok, string.Join("\n", result.Diagnostics));
        return result.Program!.Unit!;
    }

    static ChunkStore Run(ScriptUnit unit, int seed, params (int X, int Y, int Z)[] chunks)
    {
        var store = new ChunkStore();
        var engine = new ScriptEngine(new ScriptEngineOptions
        {
            Unit = unit,
            Seed = seed,
            TotalChunks = chunks.Length
        });
        foreach ((int x, int y, int z) in chunks)
            engine.ExecuteChunk(x, y, z, store);
        return store;
    }

    static (ushort Id, byte Data) Cell(ChunkStore store, int cx, int cy, int cz, int x, int y, int z)
        => store.Get(cx, cy, cz)!.Get(x, y, z);

    static byte[] Packed(ChunkStore store, int cx, int cy, int cz) => store.Get(cx, cy, cz)!.Pack();

    // ------------------------------------------------------------ determinism

    [Fact]
    public void TwoRunsWithSameSeed_AreByteIdentical()
    {
        const string source =
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    для x в 0..31:\n" +
            "        если чанк.случайно(0, 3) == 0:\n" +
            "            чанк.поставить(\"stone\", x, 0, 0)\n" +
            "        иначе:\n" +
            "            чанк.поставить(\"dirt\", x, 0, 0)\n";
        ScriptUnit unit = Compile(source);

        Assert.Equal(Packed(Run(unit, 42, (0, 0, 0)), 0, 0, 0), Packed(Run(unit, 42, (0, 0, 0)), 0, 0, 0));
    }

    [Fact]
    public void DifferentSeed_ChangesRandomOutput()
    {
        const string source =
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    для i в 0..31:\n" +
            "        чанк.поставить(\"stone\", i, чанк.случайно(0, 31), 0)\n";
        ScriptUnit unit = Compile(source);

        Assert.NotEqual(Packed(Run(unit, 1, (0, 0, 0)), 0, 0, 0),
            Packed(Run(unit, 2, (0, 0, 0)), 0, 0, 0));
    }

    [Fact]
    public void Random_IsPerInstanceAndChunk_AndStaysInRange()
    {
        const string source =
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    для i в 0..31:\n" +
            "        чанк.поставить(\"stone\", i, чанк.случайно(0, 31), 0)\n";
        ScriptUnit unit = Compile(source);
        ChunkStore store = Run(unit, 7, (0, 0, 0), (1, 0, 0));

        foreach ((int cx, int cy, int cz) in new[] { (0, 0, 0), (1, 0, 0) })
        {
            (ushort Id, byte Data)[] blocks = store.Get(cx, cy, cz)!.Blocks;
            for (int x = 0; x < 32; x++)
            {
                int stones = 0;
                for (int y = 0; y < 32; y++)
                {
                    if (blocks[ChunkBuffer.Index(x, y, 0)].Id == 8)
                    {
                        stones++;
                        Assert.InRange(y, 0, 31);
                    }
                }

                Assert.Equal(1, stones);
            }
        }

        // Different chunk coordinates give a different stream; the same coordinates repeat.
        Assert.NotEqual(Packed(store, 0, 0, 0), Packed(store, 1, 0, 0));
        Assert.Equal(Packed(Run(unit, 7, (0, 0, 0)), 0, 0, 0), Packed(store, 0, 0, 0));
    }

    // ------------------------------------------------------------ layers and overwrite

    [Fact]
    public void LaterLayerAndInstance_OverwriteEarlier()
    {
        const string source =
            "@генератор(\"низ\", слой=\"а\", порядок=1)\n" +
            "функция низ(чанк):\n" +
            "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
            "@генератор(\"верх\", слой=\"а\", порядок=2)\n" +
            "функция верх(чанк):\n" +
            "    чанк.поставить(\"dirt\", 0, 0, 0)\n";
        ChunkStore store = Run(Compile(source), 0, (0, 0, 0));

        Assert.Equal(7, Cell(store, 0, 0, 0, 0, 0, 0).Id);
    }

    [Fact]
    public void LayerOrder_FollowsRecipe()
    {
        const string source =
            "@генератор(\"а\", слой=\"а\")\n" +
            "функция а(чанк):\n" +
            "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
            "@генератор(\"б\", слой=\"б\")\n" +
            "функция б(чанк):\n" +
            "    чанк.поставить(\"dirt\", 0, 0, 0)\n";
        const string recipe =
            "слои = [\"б\", \"а\"]\n" +
            "б1 = использовать \"генераторы::б\"\n" +
            "а1 = использовать \"генераторы::а\"\n";
        ChunkStore store = Run(Compile(source, recipe), 0, (0, 0, 0));

        Assert.Equal(8, Cell(store, 0, 0, 0, 0, 0, 0).Id); // а executes last
    }

    // ------------------------------------------------------------ isolation

    const string IsolationSource =
        "@генератор(\"база\", слой=\"а\", порядок=1)\n" +
        "функция база(чанк):\n" +
        "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
        "@генератор(\"изо\", слой=\"а\", порядок=2{0})\n" +
        "функция изо(чанк):\n" +
        "    если чанк.блок(0, 0, 0) == \"stone\":\n" +
        "        чанк.поставить(\"gold\", 1, 0, 0)\n" +
        "    иначе:\n" +
        "        чанк.поставить(\"dirt\", 1, 0, 0)\n" +
        "    чанк.поставить(\"gold\", 2, 0, 0)\n";

    [Fact]
    public void IsolatedInstance_DoesNotSeeOtherLayers()
    {
        ChunkStore isolated = Run(Compile(string.Format(IsolationSource, ", изолированно=истина")), 0, (0, 0, 0));

        Assert.Equal(7, Cell(isolated, 0, 0, 0, 1, 0, 0).Id); // dirt: base's stone invisible
        Assert.Equal(12, Cell(isolated, 0, 0, 0, 2, 0, 0).Id); // but its write merges into the buffer
    }

    [Fact]
    public void NonIsolatedInstance_SeesEarlierLayer()
    {
        ChunkStore shared = Run(Compile(string.Format(IsolationSource, "")), 0, (0, 0, 0));
        Assert.Equal(12, Cell(shared, 0, 0, 0, 1, 0, 0).Id); // gold: stone was visible
    }

    // ------------------------------------------------------------ state

    const string StateSource =
        "@генератор(\"счёт\", состояние=\"{0}\")\n" +
        "функция счёт(чанк):\n" +
        "    параметр n = 0\n" +
        "    n = n + 1\n" +
        "    чанк.поставить(\"stone\", n, 0, 0)\n";

    [Fact]
    public void StateRun_KeepsVariablesBetweenChunks()
    {
        ChunkStore store = Run(Compile(string.Format(StateSource, "прогон")), 0, (0, 0, 0), (1, 0, 0));

        Assert.Equal(8, Cell(store, 0, 0, 0, 1, 0, 0).Id);
        Assert.Equal(8, Cell(store, 1, 0, 0, 2, 0, 0).Id);
    }

    [Fact]
    public void StateChunk_ResetsVariablesEveryChunk()
    {
        ChunkStore store = Run(Compile(string.Format(StateSource, "чанк")), 0, (0, 0, 0), (1, 0, 0));

        Assert.Equal(8, Cell(store, 0, 0, 0, 1, 0, 0).Id);
        Assert.Equal(8, Cell(store, 1, 0, 0, 1, 0, 0).Id);
    }

    // ------------------------------------------------------------ parameters

    [Fact]
    public void InstanceParameters_AreIndependent()
    {
        const string source =
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    параметр n = 1\n" +
            "    чанк.поставить(\"stone\", n, 0, 0)\n";
        const string recipeA =
            "а = использовать \"генераторы::г\" с { n: 1 }\n" +
            "б = использовать \"генераторы::г\" с { n: 2 }\n";
        const string recipeB =
            "а = использовать \"генераторы::г\" с { n: 1 }\n" +
            "б = использовать \"генераторы::г\" с { n: 3 }\n";

        ChunkStore a = Run(Compile(source, recipeA), 0, (0, 0, 0));
        ChunkStore b = Run(Compile(source, recipeB), 0, (0, 0, 0));

        Assert.Equal(8, Cell(a, 0, 0, 0, 1, 0, 0).Id);
        Assert.Equal(8, Cell(a, 0, 0, 0, 2, 0, 0).Id);
        Assert.Equal(8, Cell(b, 0, 0, 0, 1, 0, 0).Id); // instance "а" unchanged
        Assert.Equal(8, Cell(b, 0, 0, 0, 3, 0, 0).Id);
        Assert.Equal(1, Cell(b, 0, 0, 0, 2, 0, 0).Id);
    }

    // ------------------------------------------------------------ noise and hash

    [Fact]
    public void Noise_IsDeterministicAndInUnitRange()
    {
        for (int i = -20; i <= 20; i++)
        {
            double value = ScriptNoise.Noise3(123, i * 0.37, i * -0.11, i * 0.53);
            Assert.InRange(value, 0.0, 1.0);
            Assert.Equal(value, ScriptNoise.Noise3(123, i * 0.37, i * -0.11, i * 0.53));
        }

        Assert.NotEqual(ScriptNoise.Noise(1, 3.5), ScriptNoise.Noise(2, 3.5));
        Assert.Equal(ScriptNoise.Noise(1, 3.5), ScriptNoise.Noise(1, 3.5));
    }

    [Fact]
    public void Hash_IsInRangeAndDeterministic()
    {
        long value = ScriptNoise.Hash(-5, 6, 7);
        Assert.InRange(value, 0, int.MaxValue);
        Assert.Equal(value, ScriptNoise.Hash(-5, 6, 7));
        Assert.NotEqual(value, ScriptNoise.Hash(-5, 6, 8));
    }

    [Fact]
    public void ScriptNoiseBuiltins_AreAvailable()
    {
        const string source =
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    n = шум3(1.5, 2.5, 3.5)\n" +
            "    h = хеш(1, 2, 3)\n" +
            "    если n >= 0 и n < 1 и h >= 0:\n" +
            "        чанк.поставить(\"stone\", 0, 0, 0)\n";
        Assert.Equal(8, Cell(Run(Compile(source), 0, (0, 0, 0)), 0, 0, 0, 0, 0, 0).Id);
    }

    [Fact]
    public void XorShift_RangeHandlesFullLongRange()
    {
        var random = new XorShift64(ScriptNoise.SeedFor(1, "и", 0, 0, 0));
        for (int i = 0; i < 100; i++)
        {
            long value = random.Range(long.MinValue, long.MaxValue);
            Assert.InRange(value, long.MinValue, long.MaxValue);
            Assert.InRange(random.Range(-3, 3), -3, 3);
        }
    }
}
