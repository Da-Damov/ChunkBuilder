namespace ChunkBuilder;

public static partial class SelfTest
{
    // ---------------------------------------------------------------- generator (stage 13)

    static string CheckGenerator()
    {
        string noise = CheckSimpleNoise();
        if (noise != "ok")
            return noise;

        string chunk = CheckGenerateChunk();
        if (chunk != "ok")
            return chunk;

        string heightmap = CheckHeightmap();
        if (heightmap != "ok")
            return heightmap;

        string ores = CheckGeneratedOres();
        if (ores != "ok")
            return ores;

        string snow = CheckGeneratedSnow();
        if (snow != "ok")
            return snow;

        string plan = CheckGeneratePlan();
        if (plan != "ok")
            return plan;

        string backups = CheckGenerateExecution();
        if (backups != "ok")
            return backups;

        string relight = CheckRelight();
        if (relight != "ok")
            return relight;

        string limit = CheckGenerateLimit();
        if (limit != "ok")
            return limit;

        string threads = CheckGenerateThreads();
        if (threads != "ok")
            return threads;

        return "ok";
    }

    static string CheckGenerateThreads()
    {
        int cpu = Math.Max(1, Environment.ProcessorCount);
        int expectedMax = OperatingSystem.IsAndroid() ? Math.Min(cpu, 4) : cpu;

        // «Все» = all available cores (Android ≤ 4); the same value is the explicit upper bound.
        if (GenerateOperation.MaxThreads != expectedMax)
            return "threads: MaxThreads " + GenerateOperation.MaxThreads + " != " + expectedMax;
        if (GenerateOperation.ResolveThreads(0) != expectedMax)
            return "threads: 0 (все) не равно MaxThreads";
        if (GenerateOperation.ResolveThreads(-5) != expectedMax)
            return "threads: negative should mean все";
        if (GenerateOperation.ResolveThreads(1) != 1)
            return "threads: explicit 1";
        if (GenerateOperation.ResolveThreads(expectedMax) != expectedMax)
            return "threads: explicit max";
        if (GenerateOperation.ResolveThreads(expectedMax + 10) != expectedMax)
            return "threads: explicit above max is not clamped";

        // The settings JSON is clamped to the same bound and keeps «Все» as 0.
        using TestWorld world = TestWorld.Create("gen-threads", seed: null);
        var settingsService = new SettingsService(new ConfigPaths(world.Root));
        settingsService.Update(settings => settings.GenerationThreads = expectedMax + 100);
        int clamped = settingsService.GetCurrent().GenerationThreads;
        if (clamped != expectedMax)
            return "threads: settings clamp " + clamped;
        settingsService.Update(settings => settings.GenerationThreads = 0);
        if (settingsService.GetCurrent().GenerationThreads != 0)
            return "threads: settings lost «все»";

        return "ok";
    }

    static string CheckSimpleNoise()
    {
        var first = new SimpleNoise(12345);
        var second = new SimpleNoise(12345);
        double[] xs = { -100.5, -1.0, 0.0, 3.7, 127.25, 4096.0 };
        double[] ys = { -37.75, 0.0, 11.5, 255.0, 9999.0 };
        foreach (double x in xs)
        {
            foreach (double y in ys)
            {
                double a = first.Noise2D(x, y);
                if (a != second.Noise2D(x, y))
                    return "noise not deterministic";
                if (double.IsNaN(a) || double.IsInfinity(a) || Math.Abs(a) > 2.0)
                    return "noise range " + a;
            }
        }

        double negative = first.Noise2D(-5.5, -7.25);
        if (double.IsNaN(negative) || double.IsInfinity(negative))
            return "noise negative coords";

        var other = new SimpleNoise(54321);
        bool differs = false;
        foreach (double x in xs)
        {
            foreach (double y in ys)
            {
                if (first.Noise2D(x, y) != other.Noise2D(x, y))
                    differs = true;
            }
        }

        if (!differs)
            return "noise seed ignored";

        // FractalNoise must be exactly the sum of its octaves (same operation order).
        double total = 0;
        double amp = 25;
        double freq = 0.05;
        for (int i = 0; i < 4; i++)
        {
            total += first.Noise2D(31.5 * freq, -7.25 * freq) * amp;
            amp *= 0.5;
            freq *= 2.0;
        }

        if (first.FractalNoise(31.5, -7.25, 4, 0.05, 25) != total)
            return "fractal noise != octaves";

        return "ok";
    }

    static string CheckGenerateChunk()
    {
        using TestWorld world = TestWorld.Create("generatechunk");
        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
            return error;
        if (!HudPoint.TryParse("63, 63, 63", out HudPoint to, out error))
            return error;
        ChunkSpan span = ChunkSpan.Between(from, to);

        var request = new GenerationRequest
        {
            Span = span,
            Mode = GenerationMode.Terrain,
            Seed = 4242,
            BaseHeight = 10,
            Amplitude = 3,
            Frequency = 0.05,
            FadeWidth = 0,
            FlatHeight = 0,
            WaterLevel = 10,
            RiverDepth = 5,
            CoalPercent = 0,
            IronPercent = 0,
            GoldPercent = 0,
            Waterfalls = false,
            SunLevel = 4
        };

        byte[] bytes = WorldGenerator.BuildChunk(request, 0, 0, 0);
        if (!ChunkRle.TryValidate(bytes, out string validateError))
            return "generated chunk invalid: " + validateError;

        int runCount = bytes[0] | (bytes[1] << 8);
        if (bytes.Length != 2 + 5 * runCount)
            return "generated size " + bytes.Length + " runCount " + runCount;

        if (!ChunkRle.TryUnpack(bytes, out (ushort Id, byte Data)[] blocks, out string unpackError))
            return "generated unpack: " + unpackError;

        bool sawAir = false;
        bool sawSolid = false;
        bool sawWater = false;
        foreach ((ushort id, byte data) in blocks)
        {
            if (id == 0)
                return "generated id 0";
            if (id == 13)
                return "generated bark 13";
            if (id == WorldGenerator.Water)
            {
                sawWater = true;
                if (data != 0)
                    return "water data " + data;
                continue;
            }

            if (data != 4)
                return "block data " + data + " id " + id;
            if (id == WorldGenerator.Air)
                sawAir = true;
            else
                sawSolid = true;
        }

        if (!sawAir || !sawSolid || !sawWater)
            return "chunk composition air/solid/water " + sawAir + "/" + sawSolid + "/" + sawWater;

        // Deeply below and high above the surface the chunk must be one solid run (7 bytes).
        byte[] above = WorldGenerator.BuildChunk(request, 0, 2, 0);
        if (!above.AsSpan().SequenceEqual(ChunkFiles.CreatePayload(WorldGenerator.Air, 4)))
            return "above surface not solid air (" + above.Length + " bytes)";

        byte[] deep = WorldGenerator.BuildChunk(request, 0, -2, 0);
        if (!deep.AsSpan().SequenceEqual(ChunkFiles.CreatePayload(WorldGenerator.Stone, 4)))
            return "deep chunk not solid stone (" + deep.Length + " bytes)";

        return "ok";
    }

    static string CheckHeightmap()
    {
        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
            return error;
        if (!HudPoint.TryParse("31, 31, 31", out HudPoint to, out error))
            return error;
        ChunkSpan span = ChunkSpan.Between(from, to);
        if (span.Count != 1)
            return "heightmap span " + span.Count;

        var request = new GenerationRequest
        {
            Span = span,
            Mode = GenerationMode.Terrain,
            Seed = 777,
            BaseHeight = 10,
            Amplitude = 3,
            Frequency = 0.05,
            FadeWidth = 0,
            FlatHeight = 0,
            WaterLevel = 0,
            CoalPercent = 0,
            IronPercent = 0,
            GoldPercent = 0,
            Waterfalls = false,
            SunLevel = 1
        };

        Heightmap map = WorldGenerator.SampleHeightmap(request, 1);
        if (map.Width != 32 || map.Depth != 32 || map.OriginX != 0 || map.OriginZ != 0)
            return "heightmap size " + map.Width + "x" + map.Depth;
        if (map.SurfaceY.Length != 1024 || map.TopBlockId.Length != 1024)
            return "heightmap arrays";
        if (map.MinY > map.MaxY)
            return "heightmap min/max";

        byte[] bytes = WorldGenerator.BuildChunk(request, 0, 0, 0);
        if (!ChunkRle.TryUnpack(bytes, out (ushort Id, byte Data)[] blocks, out string unpackError))
            return "heightmap chunk: " + unpackError;

        for (int lx = 0; lx < 32; lx++)
        {
            for (int lz = 0; lz < 32; lz++)
            {
                int topY = -1;
                ushort topId = 0;
                for (int ly = 31; ly >= 0; ly--)
                {
                    (ushort id, _) = blocks[ly + lz * 32 + lx * 1024];
                    if (id == WorldGenerator.Air)
                        continue;
                    topY = ly;
                    topId = id;
                    break;
                }

                int index = map.Index(lx, lz);
                if (topY < 0)
                    return "no top block at " + lx + "," + lz;
                if (map.SurfaceY[index] != topY + 1)
                    return "heightmap surface " + map.SurfaceY[index] + " != chunk " + (topY + 1)
                           + " at " + lx + "," + lz;
                if (map.TopBlockId[index] != topId)
                    return "heightmap top id " + map.TopBlockId[index] + " != chunk " + topId;
            }
        }

        // The gx = 31 boundary is the last column of this chunk.
        // (Compared above against the real chunk column by column.)

        // dist = 0 (span boundary) must fall back to FlatHeight.
        if (!HudPoint.TryParse("0, 0, 0", out HudPoint flatFrom, out error))
            return error;
        if (!HudPoint.TryParse("63, 63, 0", out HudPoint flatTo, out error))
            return error;
        var flatRequest = new GenerationRequest
        {
            Span = ChunkSpan.Between(flatFrom, flatTo),
            Mode = GenerationMode.Terrain,
            Seed = 777,
            BaseHeight = 10,
            Amplitude = 3,
            Frequency = 0.05,
            FadeWidth = 8,
            FlatHeight = 100,
            WaterLevel = 0,
            CoalPercent = 0,
            IronPercent = 0,
            GoldPercent = 0,
            Waterfalls = false,
            SunLevel = 1
        };
        Heightmap flat = WorldGenerator.SampleHeightmap(flatRequest, 1);
        if (flat.SurfaceY[flat.Index(0, 0)] != 100)
            return "flat at span origin " + flat.SurfaceY[flat.Index(0, 0)];
        if (flat.SurfaceY[flat.Index(flat.Width - 1, flat.Depth - 1)] != 100)
            return "flat at span end";

        return "ok";
    }

    static string CheckGeneratedOres()
    {
        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
            return error;
        if (!HudPoint.TryParse("63, 63, 63", out HudPoint to, out error))
            return error;
        ChunkSpan span = ChunkSpan.Between(from, to);

        GenerationRequest Request(int coal, int iron, int gold) => new()
        {
            Span = span,
            Mode = GenerationMode.Fields,
            Seed = 777,
            BaseHeight = 20,
            Amplitude = 15,
            Frequency = 0.05,
            FadeWidth = 0,
            FlatHeight = 0,
            WaterLevel = 0,
            CoalPercent = coal,
            IronPercent = iron,
            GoldPercent = gold,
            Waterfalls = false,
            SunLevel = 1
        };

        byte[] none = WorldGenerator.BuildChunk(Request(0, 0, 0), 0, 0, 0);
        if (!ChunkRle.TryUnpack(none, out (ushort Id, byte Data)[] noneBlocks, out string unpackError))
            return "ores none: " + unpackError;
        foreach ((ushort id, _) in noneBlocks)
        {
            if (id == WorldGenerator.Coal || id == WorldGenerator.Iron || id == WorldGenerator.Gold)
                return "ores present at 0%";
        }

        byte[] full = WorldGenerator.BuildChunk(Request(100, 100, 100), 0, 0, 0);
        if (!ChunkRle.TryUnpack(full, out (ushort Id, byte Data)[] fullBlocks, out unpackError))
            return "ores full: " + unpackError;
        bool sawCoal = false;
        bool sawIron = false;
        bool sawGold = false;
        foreach ((ushort id, _) in fullBlocks)
        {
            if (id == 13)
                return "bark 13 in ores";
            if (id == WorldGenerator.Coal)
                sawCoal = true;
            else if (id == WorldGenerator.Iron)
                sawIron = true;
            else if (id == WorldGenerator.Gold)
                sawGold = true;
        }

        if (!sawCoal || !sawIron || !sawGold)
            return "ores at 100% coal/iron/gold " + sawCoal + "/" + sawIron + "/" + sawGold;

        return "ok";
    }

    static string CheckGeneratedSnow()
    {
        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
            return error;
        if (!HudPoint.TryParse("127, 127, 127", out HudPoint to, out error))
            return error;
        ChunkSpan span = ChunkSpan.Between(from, to);

        var request = new GenerationRequest
        {
            Span = span,
            Mode = GenerationMode.Terrain,
            Seed = 12345,
            BaseHeight = 30,
            Amplitude = 55,
            Frequency = 0.04,
            FadeWidth = 0,
            FlatHeight = 0,
            WaterLevel = 0,
            CoalPercent = 0,
            IronPercent = 0,
            GoldPercent = 0,
            Waterfalls = false,
            SunLevel = 1
        };

        Heightmap map = WorldGenerator.SampleHeightmap(request, 1);
        double threshold = request.BaseHeight + request.Amplitude * 0.7;
        int found = -1;
        for (int xi = 0; xi < map.Width && found < 0; xi++)
        {
            for (int zi = 0; zi < map.Depth; zi++)
            {
                int surf = map.SurfaceY[map.Index(xi, zi)];
                if (surf - 1 > threshold && map.TopBlockId[map.Index(xi, zi)] == WorldGenerator.Snow)
                {
                    found = map.Index(xi, zi);
                    break;
                }
            }
        }

        if (found < 0)
            return "no snow column above BaseH+Amp*0.7";

        for (int xi = 0; xi < map.Width; xi++)
        {
            for (int zi = 0; zi < map.Depth; zi++)
            {
                int surf = map.SurfaceY[map.Index(xi, zi)];
                bool expected = surf - 1 > threshold;
                bool actual = map.TopBlockId[map.Index(xi, zi)] == WorldGenerator.Snow;
                if (expected != actual)
                    return "heightmap snow mismatch at surf " + surf;
            }
        }

        // Every snow top is Snow(11) in the real chunk that contains it.
        int index = found;
        int gx = map.OriginX + index / map.Depth;
        int gz = map.OriginZ + index % map.Depth;
        int surface = map.SurfaceY[index];
        int cx = ChunkFiles.ChunkIndex(gx);
        int cz = ChunkFiles.ChunkIndex(gz);
        int cy = ChunkFiles.ChunkIndex(surface - 1);
        byte[] bytes = WorldGenerator.BuildChunk(request, cx, cy, cz);
        if (!ChunkRle.TryUnpack(bytes, out (ushort Id, byte Data)[] blocks, out string unpackError))
            return "snow chunk: " + unpackError;

        int lx = gx - cx * 32;
        int lz = gz - cz * 32;
        int ly = surface - 1 - cy * 32;
        ushort top = blocks[ly + lz * 32 + lx * 1024].Id;
        if (top != WorldGenerator.Snow)
            return "snow chunk top " + top + " at y " + (surface - 1);

        return "ok";
    }

    static ChunkSpan FiveChunks()
    {
        HudPoint.TryParse("0, 0, 0", out HudPoint from, out _);
        HudPoint.TryParse("159, 0, 0", out HudPoint to, out _);
        return ChunkSpan.Between(from, to);
    }

    static GenerationRequest FiveChunkRequest(ChunkSpan span, bool overwrite = false, bool rebuild = false) => new()
    {
        Span = span,
        Mode = GenerationMode.Terrain,
        Seed = 12345,
        BaseHeight = 20,
        Amplitude = 15,
        Frequency = 0.05,
        FadeWidth = 8,
        FlatHeight = 0,
        WaterLevel = 0,
        CoalPercent = 30,
        IronPercent = 20,
        GoldPercent = 10,
        Waterfalls = true,
        SunLevel = 0,
        OverwriteExisting = overwrite,
        DeleteExisting = rebuild
    };

    static string CheckGeneratePlan()
    {
        using TestWorld world = TestWorld.Create("generateplan");
        ChunkSpan span = FiveChunks();
        if (span.Count != 5)
            return "generate plan span " + span.Count;

        for (int cx = 0; cx <= 2; cx++)
            ChunkFiles.WriteFilled(world.Root, cx, 0, 0, 8, 3);

        GeneratePlan plan = GenerateOperation.BuildPlan(world.Root, FiveChunkRequest(span));
        if (!plan.Ok)
            return "generate plan errors: " + string.Join("; ", plan.Errors);
        if (plan.Skip.Count != 3 || plan.Create.Count != 2 || plan.Overwrite.Count != 0 || plan.Delete.Count != 0)
            return "generate skip plan " + plan.Skip.Count + "/" + plan.Create.Count + "/" + plan.Overwrite.Count + "/" + plan.Delete.Count;
        if (plan.NeedsBackup)
            return "generate skip needs backup";
        if (plan.Processed != 5 || plan.Planned != 5 || plan.Limited)
            return "generate plan counts";
        if (plan.Targets.Count != 2 || plan.Targets.Exists(t => t.Action != PlanAction.Create))
            return "generate skip targets";

        GeneratePlan overwrite = GenerateOperation.BuildPlan(world.Root, FiveChunkRequest(span, overwrite: true));
        if (overwrite.Overwrite.Count != 3 || overwrite.Create.Count != 2 || overwrite.Skip.Count != 0)
            return "generate overwrite plan " + overwrite.Overwrite.Count + "/" + overwrite.Create.Count;
        if (!overwrite.NeedsBackup)
            return "generate overwrite needs backup";

        GeneratePlan rebuild = GenerateOperation.BuildPlan(world.Root, FiveChunkRequest(span, rebuild: true));
        if (rebuild.Delete.Count != 3 || rebuild.Create.Count != 5 || rebuild.Overwrite.Count != 0)
            return "generate rebuild plan " + rebuild.Delete.Count + "/" + rebuild.Create.Count;
        if (!rebuild.NeedsBackup)
            return "generate rebuild needs backup";
        if (rebuild.Targets.Count != 8)
            return "generate rebuild targets " + rebuild.Targets.Count;
        for (int i = 0; i < 3; i++)
        {
            if (rebuild.Targets[i].Action != PlanAction.Delete)
                return "generate rebuild delete first";
        }

        // BuildPlan is read-only: no new chunk may appear after planning.
        for (int cx = 3; cx <= 4; cx++)
        {
            if (File.Exists(world.ChunkPath(cx, 0, 0)))
                return "generate plan wrote file";
        }

        // Warning when the base height is not above the water level.
        var low = new GenerationRequest
        {
            Span = span,
            Mode = GenerationMode.Terrain,
            Seed = 1,
            BaseHeight = 5,
            Amplitude = 15,
            Frequency = 0.05,
            FadeWidth = 8,
            FlatHeight = 0,
            WaterLevel = 10,
            CoalPercent = 0,
            IronPercent = 0,
            GoldPercent = 0,
            Waterfalls = false,
            SunLevel = 0
        };
        GeneratePlan lowPlan = GenerateOperation.BuildPlan(world.Root, low);
        if (!lowPlan.Warnings.Exists(w => w.Contains("уровня воды")))
            return "generate water warning";

        using TestWorld noSeed = TestWorld.Create("generatenoseed", seed: null);
        GeneratePlan noSeedPlan = GenerateOperation.BuildPlan(noSeed.Root, FiveChunkRequest(span));
        if (!noSeedPlan.Warnings.Exists(w => w.Contains("seed.txt")))
            return "generate seed warning";

        return "ok";
    }

    static string CheckGenerateExecution()
    {
        ChunkSpan span = FiveChunks();

        // Default: create-only, journal but no backup files.
        using (TestWorld world = TestWorld.Create("generaterun"))
        using (TestWorld data = TestWorld.Create("generaterundata"))
        {
            for (int cx = 0; cx <= 2; cx++)
                ChunkFiles.WriteFilled(world.Root, cx, 0, 0, 8, 3);
            var before = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (int cx = 0; cx <= 2; cx++)
                before[world.ChunkPath(cx, 0, 0)] = File.ReadAllBytes(world.ChunkPath(cx, 0, 0));

            var paths = new DataPaths(data.Root);
            GenerationRequest request = FiveChunkRequest(span);
            GeneratePlan preview = GenerateOperation.BuildPlan(world.Root, request);
            OperationPlan operation = GenerateOperation.BuildOperation(world.Root, request, preview);
            if (operation.Type != OperationType.Generate)
                return "generate operation type";
            if (operation.NeedsBackup)
                return "generate create-only needs backup";

            OperationResult result = new OperationRunner(paths).Run(operation, new OperationOptions());
            if (result.Status != "ok" || result.Written != 2 || result.Failed != 0)
                return "generate create-only result " + result.Status + " " + result.Written;
            if (!string.IsNullOrEmpty(result.BackupPath))
                return "generate create-only backup path";
            if (!File.Exists(world.ChunkPath(3, 0, 0)) || !File.Exists(world.ChunkPath(4, 0, 0)))
                return "generate create-only files";
            foreach (KeyValuePair<string, byte[]> pair in before)
            {
                if (!File.ReadAllBytes(pair.Key).AsSpan().SequenceEqual(pair.Value))
                    return "generate overwrote an existing chunk without --overwrite";
            }

            List<JournalRecord> journal = Journal.ReadAll(paths);
            if (journal.Count != 1 || journal[0].Type != "generate" || journal[0].Status != "ok")
                return "generate journal";
            if (HasTempFiles(world.Root))
                return "generate tmpwrite";
        }

        // Overwrite: existing chunks are replaced and backed up.
        using (TestWorld world = TestWorld.Create("generateoverwrite"))
        using (TestWorld data = TestWorld.Create("generateoverwritedata"))
        {
            for (int cx = 0; cx <= 2; cx++)
                ChunkFiles.WriteFilled(world.Root, cx, 0, 0, 8, 3);
            WriteChest(world.Root, 0, 0, 0, new byte[] { 9, 0, 0, 0 });
            string chestPath = Path.Combine(world.Root, ChunkFiles.RegionName(0, 0, 0), "0_0_0.chest");
            byte[] chestBefore = File.ReadAllBytes(chestPath);
            var paths = new DataPaths(data.Root);
            GenerationRequest request = FiveChunkRequest(span, overwrite: true);
            GeneratePlan preview = GenerateOperation.BuildPlan(world.Root, request);
            OperationPlan operation = GenerateOperation.BuildOperation(world.Root, request, preview);
            if (!operation.NeedsBackup)
                return "generate overwrite operation backup flag";

            OperationResult result = new OperationRunner(paths).Run(operation, new OperationOptions());
            if (result.Status != "ok" || result.Written != 5 || result.Failed != 0)
                return "generate overwrite result " + result.Status + " " + result.Written;
            if (string.IsNullOrEmpty(result.BackupPath) || !File.Exists(Path.Combine(result.BackupPath, "snapshot.zip")))
                return "generate overwrite backup";
            if (File.ReadAllBytes(world.ChunkPath(0, 0, 0)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 3)))
                return "generate overwrite left old chunk";
            if (!File.Exists(world.ChunkPath(4, 0, 0)))
                return "generate overwrite create missing";
            if (!File.ReadAllBytes(chestPath).AsSpan().SequenceEqual(chestBefore))
                return "generate touched a .chest file";
        }

        // Rebuild: delete 3 and create 5, deleted is reported.
        using (TestWorld world = TestWorld.Create("generaterebuild"))
        using (TestWorld data = TestWorld.Create("generaterebuilddata"))
        {
            for (int cx = 0; cx <= 2; cx++)
                ChunkFiles.WriteFilled(world.Root, cx, 0, 0, 8, 3);
            var paths = new DataPaths(data.Root);
            GenerationRequest request = FiveChunkRequest(span, overwrite: true, rebuild: true);
            GeneratePlan preview = GenerateOperation.BuildPlan(world.Root, request);
            if (preview.Delete.Count != 3 || preview.Create.Count != 5)
                return "generate rebuild plan counts";

            OperationPlan operation = GenerateOperation.BuildOperation(world.Root, request, preview);
            OperationResult result = new OperationRunner(paths).Run(operation, new OperationOptions());
            if (result.Status != "ok" || result.Written != 5 || result.Deleted != 3 || result.Failed != 0)
                return "generate rebuild result " + result.Status + " " + result.Written + "/" + result.Deleted;
            if (string.IsNullOrEmpty(result.BackupPath))
                return "generate rebuild backup";
            for (int cx = 0; cx <= 4; cx++)
            {
                if (!File.Exists(world.ChunkPath(cx, 0, 0)))
                    return "generate rebuild missing " + cx;
            }
        }

        // Dry-run: no files, no backup, no journal.
        using (TestWorld world = TestWorld.Create("generatedry"))
        using (TestWorld data = TestWorld.Create("generatedrydata"))
        {
            for (int cx = 0; cx <= 2; cx++)
                ChunkFiles.WriteFilled(world.Root, cx, 0, 0, 8, 3);
            var paths = new DataPaths(data.Root);
            Dictionary<string, byte[]> before = SnapshotWorld(world.Root);
            GenerationRequest request = FiveChunkRequest(span, overwrite: true);
            GeneratePlan preview = GenerateOperation.BuildPlan(world.Root, request);
            OperationPlan operation = GenerateOperation.BuildOperation(world.Root, request, preview);
            OperationResult result = new OperationRunner(paths).Run(operation,
                new OperationOptions { DryRun = true });
            if (result.Status != "dry-run" || result.Written != 0)
                return "generate dry-run result " + result.Status + " " + result.Written;
            if (!SameSnapshot(before, SnapshotWorld(world.Root)))
                return "generate dry-run changed world";
            if (File.Exists(paths.JournalFile))
                return "generate dry-run journal";
            if (Directory.Exists(paths.BackupsDir) && Directory.EnumerateFileSystemEntries(paths.BackupsDir).Any())
                return "generate dry-run backup";
        }

        return "ok";
    }

    static string CheckRelight()
    {
        using TestWorld world = TestWorld.Create("relight");
        using TestWorld data = TestWorld.Create("relightdata");

        var blocks = new (ushort Id, byte Data)[ChunkFiles.TotalBlocks];
        for (int i = 0; i < blocks.Length; i++)
            blocks[i] = (WorldGenerator.Stone, 0);
        for (int i = 0; i < 10; i++)
            blocks[i] = (WorldGenerator.Air, 0);
        for (int i = 10; i < 20; i++)
            blocks[i] = (WorldGenerator.Water, 0);
        string validPath = world.ChunkPath(0, 0, 0);
        Directory.CreateDirectory(Path.GetDirectoryName(validPath)!);
        File.WriteAllBytes(validPath, ChunkRle.Pack(blocks));

        // md-4, unknown and an out-of-range id must stay untouched.
        string md4Path = world.ChunkPath(1, 0, 0);
        Directory.CreateDirectory(Path.GetDirectoryName(md4Path)!);
        byte[] md4 = { 1, 0, 0, 128, 8, 0 };
        File.WriteAllBytes(md4Path, md4);

        string unknownPath = world.ChunkPath(0, 0, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(unknownPath)!);
        File.WriteAllBytes(unknownPath, new byte[9]);

        var badBlocks = new (ushort Id, byte Data)[ChunkFiles.TotalBlocks];
        for (int i = 0; i < badBlocks.Length; i++)
            badBlocks[i] = (501, 0);
        string badPath = world.ChunkPath(1, 0, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(badPath)!);
        File.WriteAllBytes(badPath, ChunkRle.Pack(badBlocks));

        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
            return error;
        if (!HudPoint.TryParse("63, 64, 0", out HudPoint to, out error))
            return error;
        ChunkSpan span = ChunkSpan.Between(from, to);
        if (span.Count != 6)
            return "relight span " + span.Count;

        RelightPlan plan = RelightOperation.BuildPlan(world.Root, span, 7);
        if (!plan.Ok)
            return "relight plan errors: " + string.Join("; ", plan.Errors);
        if (plan.Overwrite.Count != 1 || plan.Skip.Count != 5)
            return "relight plan counts " + plan.Overwrite.Count + "/" + plan.Skip.Count;
        if (plan.Warnings.Count < 3)
            return "relight warnings " + plan.Warnings.Count;
        if (!plan.Warnings.Exists(w => w.Contains("> 500")))
            return "relight id warning";
        if (!plan.Warnings.Exists(w => w.Contains("bs-code-5")))
            return "relight format warning";

        Dictionary<string, byte[]> before = SnapshotWorld(world.Root);
        var paths = new DataPaths(data.Root);
        OperationPlan operation = RelightOperation.BuildOperation(world.Root, span, 7, plan);
        if (operation.Type != OperationType.Relight)
            return "relight operation type";

        OperationResult result = new OperationRunner(paths).Run(operation, new OperationOptions());
        if (result.Status != "ok" || result.Written != 1 || result.Failed != 0)
            return "relight result " + result.Status + " " + result.Written + "/" + result.Failed;
        if (string.IsNullOrEmpty(result.BackupPath))
            return "relight backup missing";

        if (!ChunkRle.TryUnpack(File.ReadAllBytes(validPath), out (ushort Id, byte Data)[] lit, out string unpackError))
            return "relight unpack: " + unpackError;
        for (int i = 0; i < lit.Length; i++)
        {
            if (i < 10)
            {
                if (lit[i].Id != WorldGenerator.Air || lit[i].Data != 7)
                    return "relight air data";
            }
            else if (i < 20)
            {
                if (lit[i].Id != WorldGenerator.Water || lit[i].Data != 0)
                    return "relight water data";
            }
            else
            {
                if (lit[i].Id != WorldGenerator.Stone || lit[i].Data != 7)
                    return "relight stone data";
            }
        }

        if (!File.ReadAllBytes(md4Path).AsSpan().SequenceEqual(md4))
            return "relight changed md-4";
        if (!File.ReadAllBytes(unknownPath).AsSpan().SequenceEqual(before[
                ChunkFiles.RegionName(0, 0, 1) + "/" + ChunkFiles.ChunkName(0, 0, 1)]))
            return "relight changed unknown";
        if (!File.ReadAllBytes(badPath).AsSpan().SequenceEqual(before[
                ChunkFiles.RegionName(1, 0, 1) + "/" + ChunkFiles.ChunkName(1, 0, 1)]))
            return "relight changed id>500";
        if (File.Exists(world.ChunkPath(0, 0, 2)) || File.Exists(world.ChunkPath(1, 0, 2)))
            return "relight created missing chunk";

        List<JournalRecord> journal = Journal.ReadAll(paths);
        if (journal.Count != 1 || journal[0].Type != "relight" || journal[0].Status != "ok")
            return "relight journal";
        if (HasTempFiles(world.Root))
            return "relight tmpwrite";

        return "ok";
    }

    static string CheckGenerateLimit()
    {
        using TestWorld world = TestWorld.Create("generatelimit");
        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
            return error;
        if (!HudPoint.TryParse("262175, 0, 0", out HudPoint to, out error))
            return error;
        ChunkSpan span = ChunkSpan.Between(from, to);
        if (span.Count != 8193)
            return "limit span " + span.Count;
        if (!GenerateOperation.ExceedsSoftLimit(span))
            return "limit helper 8193";
        if (GenerateOperation.ExceedsSoftLimit(FiveChunks()))
            return "limit helper 5";

        GenerationRequest request = FiveChunkRequest(span);
        GeneratePlan all = GenerateOperation.BuildPlan(world.Root, request);
        if (!all.Ok || all.Limited || all.Processed != 8193 || all.Create.Count != 8193)
            return "limit unlimited plan " + all.Processed + "/" + all.Create.Count;

        GeneratePlan limited = GenerateOperation.BuildPlan(world.Root, request, ChunkSpan.MaxChunks);
        if (!limited.Limited || limited.Limit != 8192 || limited.Planned != 8193 || limited.Processed != 8192)
            return "limit capped plan " + limited.Limited + "/" + limited.Limit + "/" + limited.Planned + "/" + limited.Processed;
        if (limited.Create.Count != 8192 || limited.Targets.Count != 8192)
            return "limit capped files " + limited.Create.Count;

        OperationPlan operation = GenerateOperation.BuildOperation(world.Root, request, limited);
        if (operation.Files.Count != 8192)
            return "limit operation files " + operation.Files.Count;
        if (!operation.Span.HasValue || operation.Span.Value.Count != 8193)
            return "limit span kept for fade";
        if (!operation.Warnings.Exists(w => w.Contains("лимит")))
            return "limit warning missing";

        return "ok";
    }
}
