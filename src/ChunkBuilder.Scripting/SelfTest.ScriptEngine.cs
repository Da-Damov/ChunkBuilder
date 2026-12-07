namespace ChunkBuilder.Scripting;

public static partial class ScriptSelfTest
{
    static string CheckScriptEngine()
    {
        using TestWorld root = TestWorld.Create("cubic-engine", seed: null);
        File.WriteAllText(Path.Combine(root.Root, "генераторы.cubic"),
            "@генератор(\"низ\", слой=\"а\", порядок=1)\n" +
            "функция низ(чанк):\n" +
            "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
            "@генератор(\"верх\", слой=\"а\", порядок=2, изолированно=истина)\n" +
            "функция верх(чанк):\n" +
            "    если чанк.блок(0, 0, 0) == \"stone\":\n" +
            "        чанк.поставить(\"gold\", 1, 0, 0)\n" +
            "    иначе:\n" +
            "        чанк.поставить(\"dirt\", 1, 0, 0)\n" +
            "@генератор(\"счёт\", слой=\"б\", состояние=\"прогон\")\n" +
            "функция счёт(чанк):\n" +
            "    параметр n = 0\n" +
            "    n = n + 1\n" +
            "    чанк.поставить(\"stone\", n, 1, 0)\n" +
            "    чанк.поставить(\"stone\", чанк.случайно(0, 31), 2, 0)\n");

        ScriptCompileResult compiled = ScriptCompiler.Compile(new ScriptCompileOptions { ScriptRoot = root.Root });
        if (!compiled.Ok || compiled.Program?.Unit == null)
            return "cubic engine: скрипт не собрался: " + FirstError(compiled.Diagnostics);
        ScriptUnit unit = compiled.Program.Unit;
        if (unit.LayerPlan.Count != 2
            || unit.LayerPlan.First(l => l.Name == "а").Instances.Count != 2)
            return "cubic engine: план слоёв";

        ChunkStore first = Execute(unit, 7, (0, 0, 0), (1, 0, 0));
        ChunkStore second = Execute(unit, 7, (0, 0, 0), (1, 0, 0));
        if (!Pack(first, 0, 0, 0).AsSpan().SequenceEqual(Pack(second, 0, 0, 0))
            || !Pack(first, 1, 0, 0).AsSpan().SequenceEqual(Pack(second, 1, 0, 0)))
            return "cubic engine: два прогона с одним seed различаются";

        ChunkBuffer chunk0 = first.Get(0, 0, 0)!;
        if (chunk0.Get(0, 0, 0).Id != 8)
            return "cubic engine: базовый слой";
        if (chunk0.Get(1, 0, 0).Id != 7)
            return "cubic engine: изолированный слой видит чужие правки";
        if (chunk0.Get(1, 1, 0).Id != 8 || first.Get(1, 0, 0)!.Get(2, 1, 0).Id != 8)
            return "cubic engine: состояние «прогон» не сохраняется между чанками";

        if (!ChunkRle.TryValidate(Pack(first, 0, 0, 0), out string packError))
            return "cubic engine: чанк не bs-code-5: " + packError;

        double noise = ScriptNoise.Noise3(1, 0.5, 1.5, 2.5);
        if (noise < 0 || noise >= 1 || noise != ScriptNoise.Noise3(1, 0.5, 1.5, 2.5))
            return "cubic engine: шум не детерминирован или вне 0..1";
        if (ScriptNoise.Noise3(1, 0.5, 1.5, 2.5) == ScriptNoise.Noise3(2, 0.5, 1.5, 2.5))
            return "cubic engine: seed не влияет на шум";
        if (ScriptNoise.Hash(1, 2, 3) < 0 || ScriptNoise.Hash(1, 2, 3) != ScriptNoise.Hash(1, 2, 3))
            return "cubic engine: хеш";
        if (ScriptNoise.SeedFor(1, "и", 0, 0, 0) == ScriptNoise.SeedFor(1, "и", 0, 0, 1))
            return "cubic engine: seed экземпляра не зависит от чанка";

        return "ok";
    }

    static ChunkStore Execute(ScriptUnit unit, int seed, params (int X, int Y, int Z)[] chunks)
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

    static byte[] Pack(ChunkStore store, int cx, int cy, int cz) => store.Get(cx, cy, cz)!.Pack();
}
