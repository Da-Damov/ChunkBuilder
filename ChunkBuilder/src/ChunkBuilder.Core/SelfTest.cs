using System.Text.Json;
using System.Text.Json.Nodes;

namespace ChunkBuilder;

public static partial class SelfTest
{
    public static string Run()
    {
        byte[] payload = ChunkFiles.CreatePayload(8, 3);
        if (payload.Length != 7)
            return "payload length " + payload.Length;

        using (var reader = new BinaryReader(new MemoryStream(payload)))
        {
            if (reader.ReadUInt16() != 1)
                return "run count";
            if (reader.ReadUInt16() != 32768)
                return "run length";
            if (reader.ReadUInt16() != 8)
                return "block id";
            if (reader.ReadByte() != 3)
                return "block data";
            if (reader.BaseStream.Position != reader.BaseStream.Length)
                return "trailing bytes";
        }

        if (ChunkFiles.ChunkIndex(0) != 0 || ChunkFiles.ChunkIndex(31) != 0 || ChunkFiles.ChunkIndex(32) != 1)
            return "positive chunk index";
        if (ChunkFiles.ChunkIndex(-1) != -1 || ChunkFiles.ChunkIndex(-32) != -1 || ChunkFiles.ChunkIndex(-33) != -2)
            return "negative chunk index";

        if (!HudPoint.TryParse("(120, -30, 64)", out HudPoint point, out string error))
            return error;
        if (point.WorldX != 120 || point.WorldY != 64 || point.WorldZ != -30)
            return "hud axis swap";
        if (point.ChunkX != 3 || point.ChunkY != 2 || point.ChunkZ != -1)
            return "hud chunk";

        if (!HudPoint.TryParse("0, 0, 0", out HudPoint origin, out error))
            return error;
        if (!HudPoint.TryParse("(32, 0, 0)", out HudPoint next, out error))
            return error;
        if (HudPoint.TryParse("1, 2", out _, out error) || !error.Contains("(X, Z, Y)", StringComparison.Ordinal)
            || !error.Contains("глубина Z", StringComparison.Ordinal)
            || !error.Contains("высота Y", StringComparison.Ordinal))
            return "hud prompt axes " + error;

        ChunkSpan span = ChunkSpan.Between(origin, next);
        if (span.Count != 2 || span.Cx0 != 0 || span.Cx1 != 1 || span.Cy0 != 0 || span.Cz0 != 0)
            return "span count " + span.Count;

        string root = Path.Combine(Path.GetTempPath(), "ChunkEditorSelfTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            string first = ChunkFiles.WriteFilled(root, point.ChunkX, point.ChunkY, point.ChunkZ, 8, 3);
            string expectedDir = Path.Combine(root, "0_0_-1");
            string expectedFile = Path.Combine(expectedDir, "3_2_-1.chunk");
            if (!string.Equals(first, expectedFile, StringComparison.OrdinalIgnoreCase))
                return "path " + first;
            if (Directory.Exists(Path.Combine(expectedDir, "dummy")))
                return "dummy left behind";

            byte[] written = File.ReadAllBytes(first);
            if (!written.AsSpan().SequenceEqual(payload))
                return "file bytes";

            ChunkFiles.WriteFilled(root, 3, 2, -2, 1, 0);
            if (Directory.Exists(Path.Combine(expectedDir, "dummy")))
                return "dummy left after second save";
            if (!File.Exists(Path.Combine(expectedDir, "3_2_-2.chunk")))
                return "second chunk";
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }

        string copy = CheckCopy();
        if (copy != "ok")
            return copy;

        if (BlockCatalog.All.Length != 559)
            return "catalog length";
        if (BlockCatalog.All[0].Name != "Unknown" || BlockCatalog.All[1].Name != "Air" || BlockCatalog.All[8].Name != "Stone")
            return "catalog names";
        if (BlockCatalog.All[1].ToString() != "Воздух (Name: Air) (Type: None) (ID: 1)")
            return "air title " + BlockCatalog.All[1].ToString();
        if (BlockCatalog.All[8].ToString() != "Камень (Name: Stone) (Type: Rock) (ID: 8)")
            return "stone title " + BlockCatalog.All[8].ToString();
        if (BlockCatalog.All[3].Label != "Трава")
            return "grass title";
        if (BlockCatalog.All[558].Id != 558 || BlockCatalog.All[558].Name != "Web")
            return "catalog end";
        if (AirLights.All.Length != 13 || AirLights.All[0].Data != 0 || AirLights.All[1].Name != "SUN" || AirLights.All[12].Data != 12 || AirLights.All[12].Name != "SPACE_AMBER")
            return "air lights";

        string resolver = CheckResolver();
        if (resolver != "ok")
            return resolver;

        string info = CheckChunkInfo();
        if (info != "ok")
            return info;

        string fill = CheckFill();
        if (fill != "ok")
            return fill;

        string validation = CheckValidation();
        if (validation != "ok")
            return validation;

        string backup = CheckBackupRestore();
        if (backup != "ok")
            return backup;

        string cancel = CheckCancel();
        if (cancel != "ok")
            return cancel;

        string dryRun = CheckDryRun();
        if (dryRun != "ok")
            return dryRun;

        string lockCheck = CheckLock();
        if (lockCheck != "ok")
            return lockCheck;

        string continueOnError = CheckContinueOnError();
        if (continueOnError != "ok")
            return continueOnError;

        string export = CheckExport();
        if (export != "ok")
            return export;

        string read = CheckBsBuildImport();
        if (read != "ok")
            return read;

        string offset = CheckBsBuildImportOffset();
        if (offset != "ok")
            return offset;

        string reject = CheckBsBuildReject();
        if (reject != "ok")
            return reject;

        string conflicts = CheckBsBuildConflicts();
        if (conflicts != "ok")
            return conflicts;

        string ask = CheckBsBuildConflictAsk();
        if (ask != "ok")
            return ask;

        string importDryRun = CheckBsBuildImportDryRun();
        if (importDryRun != "ok")
            return importDryRun;

        string copyBs = CheckBsBuildCopy();
        if (copyBs != "ok")
            return copyBs;

        string preview = CheckBsBuildPreview();
        if (preview != "ok")
            return preview;

        string cut = CheckCut();
        if (cut != "ok")
            return cut;

        string worldActions = CheckWorldActions();
        if (worldActions != "ok")
            return worldActions;

        string sign = CheckSign();
        if (sign != "ok")
            return sign;

        string chest = CheckChest();
        if (chest != "ok")
            return chest;

        string stage10 = CheckStage10Settings();
        if (stage10 != "ok")
            return stage10;

        string worldMeta = CheckWorldMeta();
        if (worldMeta != "ok")
            return worldMeta;

        string coreApi = CheckCoreApi();
        if (coreApi != "ok")
            return coreApi;

        string generator = CheckGenerator();
        if (generator != "ok")
            return generator;

        return "ok";
    }

    // ---------------------------------------------------------------- export (.bsbuild)

    static string CheckExport()
    {
        string bytesCheck = CheckExportBytes();
        if (bytesCheck != "ok")
            return bytesCheck;

        string filters = CheckExportFilters();
        if (filters != "ok")
            return filters;

        string negative = CheckExportNegativeChests();
        if (negative != "ok")
            return negative;

        return "ok";
    }

    static string CheckExportBytes()
    {
        using TestWorld world = TestWorld.Create("export");
        using TestWorld data = TestWorld.Create("exportdata");
        var paths = new DataPaths(data.Root);

        try
        {
            var expected = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (int cx = 0; cx <= 1; cx++)
            {
                for (int cz = 0; cz <= 1; cz++)
                {
                    ushort id = (ushort)(8 + cx * 2 + cz);
                    byte value = (byte)(cx * 2 + cz);
                    string file = ChunkFiles.WriteFilled(world.Root, cx, 0, cz, id, value);
                    string relative = ChunkFiles.RegionName(cx, 0, cz) + "/" + ChunkFiles.ChunkName(cx, 0, cz);
                    expected[relative] = File.ReadAllBytes(file);
                }
            }

            File.WriteAllBytes(Path.Combine(world.Root, "Sign"), SignFile.Build(new[] { new SignEntry(40, 5, 40, "export-sign") }));
            byte[] chestBytes = { 0, 0, 0, 0 };
            WriteChest(world.Root, 40, 5, 40, chestBytes);
            WriteChest(world.Root, 200, 5, 40, new byte[] { 9, 9, 9, 9 }); // outside span

            if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
                return error;
            if (!HudPoint.TryParse("63, 63, 31", out HudPoint to, out error))
                return error;
            ChunkSpan span = ChunkSpan.Between(from, to);
            if (span.Count != 4)
                return "export span " + span.Count;

            Dictionary<string, byte[]> before = SnapshotWorld(world.Root);

            BsBuildPlan plan = BsBuildWriter.BuildPlan(world.Root, span);
            if (!plan.Ok)
                return "export plan: " + string.Join("; ", plan.Errors);
            if (plan.ChunkCount != 4 || plan.ChestCount != 1 || !plan.HasSign)
                return "export plan selection " + plan.ChunkCount + "/" + plan.ChestCount + "/" + plan.HasSign;

            string outPath = Path.Combine(data.Root, "out.bsbuild");
            BsBuildResult result = BsBuildWriter.Write(plan, outPath, paths, new OperationOptions());
            if (!result.Ok)
                return "export write: " + string.Join("; ", result.Errors);
            if (result.Chunks != 4 || result.Chests != 1 || !result.HasSign || !result.HasSigns)
                return "export result counts " + result.Chunks + "/" + result.Chests + "/" + result.HasSign + "/" + result.HasSigns;

            if (!File.Exists(outPath))
                return "export archive missing";
            if (HasTempFiles(world.Root) || HasTempFiles(data.Root))
                return "export tmpwrite left";

            Dictionary<string, byte[]> zip = ReadZip(outPath);
            if (!zip.TryGetValue("manifest.json", out byte[]? manifestBytes))
                return "export manifest missing";
            if (zip.Count != 8)
                return "export zip entry count " + zip.Count;

            foreach (KeyValuePair<string, byte[]> pair in expected)
            {
                string archivePath = "chunks/" + pair.Key;
                if (!zip.TryGetValue(archivePath, out byte[]? packed) || !packed.AsSpan().SequenceEqual(pair.Value))
                    return "export chunk bytes " + archivePath;
            }

            if (!zip.TryGetValue("chests/0_0_0/40_5_40.chest", out byte[]? chestPacked) || !chestPacked.AsSpan().SequenceEqual(chestBytes))
                return "export chest bytes";
            if (zip.ContainsKey("chests/0_0_0/200_5_40.chest"))
                return "export outside chest packed";
            byte[] expectedSign = SignFile.Build(new[] { new SignEntry(40, 5, 40, "export-sign") });
            if (!zip.TryGetValue("Sign", out byte[]? signPacked) || !signPacked.AsSpan().SequenceEqual(expectedSign))
                return "export sign bytes";

            if (!zip.ContainsKey("signs.json"))
                return "export signs.json missing";
            string manifestError = CheckManifest(manifestBytes, zip, world.Root, expected.Count, 1, true, hasSigns: true);
            if (manifestError != "ok")
                return manifestError;

            Dictionary<string, byte[]> after = SnapshotWorld(world.Root);
            if (!SameSnapshot(before, after))
                return "export changed world";

            List<JournalRecord> journal = Journal.ReadAll(paths);
            if (journal.Count != 1)
                return "export journal lines " + journal.Count;
            if (journal[0].Type != "export" || journal[0].Status != "ok")
                return "export journal record " + journal[0].Type + "/" + journal[0].Status;
        }
        finally
        {
            world.Dispose();
            data.Dispose();
        }

        return "ok";
    }

    static string CheckExportFilters()
    {
        using TestWorld world = TestWorld.Create("exportfilter");
        using TestWorld data = TestWorld.Create("exportfilterdata");
        var paths = new DataPaths(data.Root);

        try
        {
            ChunkFiles.WriteFilled(world.Root, 0, 0, 0, 8, 3);

            string md4Path = world.ChunkPath(1, 0, 0);
            Directory.CreateDirectory(Path.GetDirectoryName(md4Path)!);
            byte[] md4 = { 1, 0, 0, 128, 8, 0 };
            File.WriteAllBytes(md4Path, md4);

            string unknownPath = world.ChunkPath(0, 0, 1);
            Directory.CreateDirectory(Path.GetDirectoryName(unknownPath)!);
            File.WriteAllBytes(unknownPath, new byte[9]);

            if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
                return error;
            if (!HudPoint.TryParse("63, 63, 31", out HudPoint to, out error))
                return error;
            ChunkSpan span = ChunkSpan.Between(from, to);

            BsBuildPlan plan = BsBuildWriter.BuildPlan(world.Root, span);
            if (!plan.Ok)
                return "filter plan: " + string.Join("; ", plan.Errors);
            if (plan.ChunkCount != 2)
                return "filter packed chunks " + plan.ChunkCount;
            if (!plan.Skipped.Exists(s => s.Contains("0_0_0/0_0_1.chunk") && s.Contains("неизвестный")))
                return "filter unknown not reported";
            if (!plan.Skipped.Exists(s => s.Contains("0_0_0/1_0_1.chunk") && s.Contains("отсутствует")))
                return "filter missing not reported";
            if (!plan.Warnings.Exists(w => w.Contains("md-4")))
                return "filter md4 warning";

            string outPath = Path.Combine(data.Root, "filter.bsbuild");
            BsBuildResult result = BsBuildWriter.Write(plan, outPath, paths, new OperationOptions());
            if (!result.Ok)
                return "filter write: " + string.Join("; ", result.Errors);
            if (result.Chunks != 2 || result.Skipped.Count != 2)
                return "filter result " + result.Chunks + "/" + result.Skipped.Count;

            Dictionary<string, byte[]> zip = ReadZip(outPath);
            if (zip.ContainsKey("chunks/0_0_0/0_0_1.chunk"))
                return "filter unknown packed";
            if (!zip.TryGetValue("chunks/0_0_0/1_0_0.chunk", out byte[]? md4Packed) || !md4Packed.AsSpan().SequenceEqual(md4))
                return "filter md4 bytes";

            if (!zip.TryGetValue("manifest.json", out byte[]? manifestBytes))
                return "filter manifest missing";
            string manifestError = CheckManifest(manifestBytes, zip, world.Root, 2, 0, false, md4Expected: true);
            if (manifestError != "ok")
                return manifestError;
        }
        finally
        {
            world.Dispose();
            data.Dispose();
        }

        return "ok";
    }

    static string CheckExportNegativeChests()
    {
        using TestWorld world = TestWorld.Create("exportneg");
        using TestWorld data = TestWorld.Create("exportnegdata");
        var paths = new DataPaths(data.Root);

        try
        {
            ChunkFiles.WriteFilled(world.Root, -2, 0, -2, 8, 1);
            ChunkFiles.WriteFilled(world.Root, -1, 0, -1, 9, 2);

            WriteChest(world.Root, -40, 5, -40, new byte[] { 1, 0, 0, 0 });
            WriteChest(world.Root, -100, 5, -40, new byte[] { 2, 0, 0, 0 });

            if (!HudPoint.TryParse("-64, -64, 0", out HudPoint from, out string error))
                return error;
            if (!HudPoint.TryParse("-1, -1, 31", out HudPoint to, out error))
                return error;
            ChunkSpan span = ChunkSpan.Between(from, to);
            if (span.Cx0 != -2 || span.Cx1 != -1 || span.Cy0 != 0 || span.Cz0 != -2 || span.Cz1 != -1)
                return "negative span " + span.Cx0 + ".." + span.Cx1 + " " + span.Cz0 + ".." + span.Cz1;

            BsBuildPlan plan = BsBuildWriter.BuildPlan(world.Root, span);
            if (!plan.Ok)
                return "negative plan: " + string.Join("; ", plan.Errors);
            if (plan.ChestCount != 1)
                return "negative chest count " + plan.ChestCount;
            if (!plan.Entries.Exists(e => e.ArchivePath == "chests/-1_0_-1/-40_5_-40.chest"))
                return "negative chest path";

            string outPath = Path.Combine(data.Root, "neg.bsbuild");
            BsBuildResult result = BsBuildWriter.Write(plan, outPath, paths, new OperationOptions());
            if (!result.Ok)
                return "negative write: " + string.Join("; ", result.Errors);

            Dictionary<string, byte[]> zip = ReadZip(outPath);
            if (!zip.TryGetValue("chests/-1_0_-1/-40_5_-40.chest", out byte[]? inside) || !inside.AsSpan().SequenceEqual(new byte[] { 1, 0, 0, 0 }))
                return "negative chest bytes";
            if (zip.ContainsKey("chests/-1_0_-1/-100_5_-40.chest"))
                return "negative outside chest packed";
        }
        finally
        {
            world.Dispose();
            data.Dispose();
        }

        return "ok";
    }

    static string CheckManifest(byte[] manifestBytes, Dictionary<string, byte[]> zip, string worldRoot,
        int chunks, int chests, bool hasSign, bool md4Expected = false, bool hasSigns = false)
    {
        using JsonDocument document = JsonDocument.Parse(manifestBytes);
        JsonElement root = document.RootElement;

        int formatVersion = root.GetProperty("formatVersion").GetInt32();
        if (formatVersion != 1 && formatVersion != 2)
            return "manifest version";
        if (hasSigns && formatVersion < 2)
            return "manifest version for signs";
        if (root.GetProperty("kind").GetString() != "chunkset")
            return "manifest kind";
        if (root.GetProperty("chunkFormat").GetString() != "bs-code-5")
            return "manifest chunkFormat";
        if (root.GetProperty("sourceWorldName").GetString() != WorldPaths.WorldName(worldRoot))
            return "manifest world name";
        if (root.GetProperty("sourceWorldName").GetString()!.Contains('/')
            || root.GetProperty("sourceWorldName").GetString()!.Contains('\\'))
            return "manifest world name is a path";

        JsonElement counts = root.GetProperty("counts");
        if (counts.GetProperty("chunks").GetInt32() != chunks)
            return "manifest chunks " + counts.GetProperty("chunks").GetInt32();
        if (counts.GetProperty("chests").GetInt32() != chests)
            return "manifest chests " + counts.GetProperty("chests").GetInt32();
        if (counts.GetProperty("hasSign").GetBoolean() != hasSign)
            return "manifest hasSign";
        bool actualHasSigns = counts.TryGetProperty("hasSigns", out JsonElement hs) && hs.GetBoolean();
        if (actualHasSigns != hasSigns)
            return "manifest hasSigns " + actualHasSigns;

        JsonElement files = root.GetProperty("files");
        int expectedFiles = chunks + chests + (hasSign ? 1 : 0) + (hasSigns ? 1 : 0);
        if (files.GetArrayLength() != expectedFiles)
            return "manifest file count " + files.GetArrayLength() + " expected " + expectedFiles;

        string absoluteRoot = Path.GetFullPath(worldRoot);
        bool sawMd4 = false;
        foreach (JsonElement file in files.EnumerateArray())
        {
            string path = file.GetProperty("path").GetString() ?? "";
            if (path.Length == 0 || path.StartsWith('/') || path.StartsWith('\\'))
                return "manifest absolute path " + path;
            if (path.Contains(':'))
                return "manifest drive path " + path;
            if (path.Contains(".."))
                return "manifest parent path " + path;
            if (path.Contains(absoluteRoot) || path.Contains(worldRoot))
                return "manifest leaks world root " + path;
            if (!zip.TryGetValue(path, out byte[]? bytes))
                return "manifest path not in zip " + path;
            if (file.GetProperty("bytes").GetInt64() != bytes.Length)
                return "manifest bytes mismatch " + path;
            if (file.GetProperty("sha256").GetString() != BsBuildWriter.Sha256Hex(bytes))
                return "manifest sha256 mismatch " + path;

            bool hasFormat = file.TryGetProperty("format", out JsonElement format);
            if (hasFormat && format.GetString() == "md-4")
                sawMd4 = true;
        }

        if (md4Expected && !sawMd4)
            return "manifest md4 not marked";
        if (md4Expected && !files.EnumerateArray().Any(f => f.TryGetProperty("format", out JsonElement fmt)
                                                           && fmt.GetString() == "md-4"))
            return "manifest md4 format missing";

        return "ok";
    }

    static void WriteChest(string worldRoot, int gx, int gy, int gz, byte[] bytes)
    {
        int cx = ChunkFiles.ChunkIndex(gx);
        int cy = ChunkFiles.ChunkIndex(gy);
        int cz = ChunkFiles.ChunkIndex(gz);
        string dir = Path.Combine(worldRoot, ChunkFiles.RegionName(cx, cy, cz));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, gx + "_" + gy + "_" + gz + ".chest");
        File.WriteAllBytes(path, bytes);
    }

    static Dictionary<string, byte[]> ReadZip(string path)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var archive = System.IO.Compression.ZipFile.OpenRead(path);
        foreach (var entry in archive.Entries)
        {
            using Stream stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            entries[entry.FullName] = memory.ToArray();
        }

        return entries;
    }

    static Dictionary<string, byte[]> SnapshotWorld(string root)
    {
        var snapshot = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        string full = Path.GetFullPath(root);
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(full, file).Replace('\\', '/');
            snapshot[relative] = File.ReadAllBytes(file);
        }

        return snapshot;
    }

    static bool SameSnapshot(Dictionary<string, byte[]> before, Dictionary<string, byte[]> after)
    {
        if (before.Count != after.Count)
            return false;
        foreach (KeyValuePair<string, byte[]> pair in before)
        {
            if (!after.TryGetValue(pair.Key, out byte[]? current) || !current.AsSpan().SequenceEqual(pair.Value))
                return false;
        }

        return true;
    }

    static string CheckCopy()
    {
        if (!HudPoint.TryParse("(0, 0, 64)", out HudPoint origin, out string error))
            return error;
        if (!HudPoint.TryParse("(32, 0, 64)", out HudPoint next, out error))
            return error;
        if (!HudPoint.TryParse("(64, 0, 64)", out HudPoint shifted, out error))
            return error;

        List<ChunkMove> overlap = ChunkFiles.PlanCopy(origin, next, next);
        if (overlap.Count != 2 || overlap[0].DestX != 1 || overlap[1].SourceX != 1 || overlap[1].DestX != 2)
            return "copy plan";

        string root = Path.Combine(Path.GetTempPath(), "ChunkEditorCopy-" + Guid.NewGuid().ToString("N"));
        string other = Path.Combine(Path.GetTempPath(), "ChunkEditorCopy-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(other);
            ChunkFiles.WriteFilled(root, 0, 2, 0, 8, 3);
            ChunkFiles.WriteFilled(root, 1, 2, 0, 9, 4);

            var written = new List<string>();
            ChunkFiles.CopyAll(root, root, overlap, out int copied, out int missing, out int same, written);
            if (copied != 2 || missing != 0 || same != 0)
                return "overlap counts " + copied + " " + missing + " " + same;

            byte[] moved = File.ReadAllBytes(ChunkFiles.ChunkPath(root, 1, 2, 0));
            byte[] kept = File.ReadAllBytes(ChunkFiles.ChunkPath(root, 2, 2, 0));
            if (!moved.AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 3)))
                return "overlap first overwritten";
            if (!kept.AsSpan().SequenceEqual(ChunkFiles.CreatePayload(9, 4)))
                return "overlap second lost";

            written.Clear();
            List<ChunkMove> across = ChunkFiles.PlanCopy(origin, origin, shifted);
            ChunkFiles.CopyAll(root, other, across, out copied, out missing, out same, written);
            if (copied != 1 || missing != 0)
                return "across " + copied + " " + missing;
            if (!File.ReadAllBytes(ChunkFiles.ChunkPath(other, 2, 2, 0)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 3)))
                return "across bytes";

            ChunkFiles.CopyAll(other, root, ChunkFiles.PlanCopy(shifted, shifted, origin), out copied, out missing, out _, written);
            if (missing != 0 || copied != 1)
                return "back copy";

            written.Clear();
            ChunkFiles.CopyAll(other, root, ChunkFiles.PlanCopy(next, next, origin), out copied, out missing, out same, written);
            if (copied != 0 || missing != 1)
                return "missing source " + copied + " " + missing;
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
            if (Directory.Exists(other))
                Directory.Delete(other, true);
        }

        return "ok";
    }

    static string CheckResolver()
    {
        BlockEntry? air = BlockResolver.ResolveBlock("Air");
        if (air is null || air.Value.Id != 1)
            return "resolve Air by name";
        BlockEntry? stone = BlockResolver.ResolveBlock("8");
        if (stone is null || stone.Value.Id != 8)
            return "resolve by id";
        BlockEntry? grass = BlockResolver.ResolveBlock("Воздух");
        if (grass is null || grass.Value.Id != 1)
            return "resolve by label";
        BlockEntry? tagged = BlockResolver.ResolveBlock("Воздух (Name: Air) (Type: None) (ID: 1)");
        if (tagged is null || tagged.Value.Id != 1)
            return "resolve tagged title";
        if (BlockResolver.ResolveBlock("not-a-block") != null)
            return "resolve unknown";
        if (BlockResolver.CleanPath("  \"C:/world\"  ") != "C:/world")
            return "clean path";
        return "ok";
    }

    static string CheckChunkInfo()
    {
        using TestWorld world = TestWorld.Create("info");

        string p5 = world.ChunkPath(0, 0, 0);
        Directory.CreateDirectory(Path.GetDirectoryName(p5)!);
        File.WriteAllBytes(p5, ChunkFiles.CreatePayload(8, 3));
        ChunkInfo i5 = ChunkInfoReader.Read(p5);
        if (i5.Size != 7 || i5.RunCount != 1 || i5.Expected5N != 7 || i5.Expected4N != 6
            || i5.SumLengths != 32768 || i5.Format != "bs-code-5" || i5.Verdict != "ok")
            return "chunk-info 5N " + i5.Size + "/" + i5.Format + "/" + i5.Verdict;

        // md-4: {ushort runCount, ushort length, ushort blockId}
        string p4 = world.ChunkPath(0, 0, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(p4)!);
        byte[] md4 = { 1, 0, 0, 128, 8, 0 };
        File.WriteAllBytes(p4, md4);
        ChunkInfo i4 = ChunkInfoReader.Read(p4);
        if (i4.Size != 6 || i4.RunCount != 1 || i4.Expected5N != 7 || i4.Expected4N != 6
            || i4.SumLengths != 32768 || i4.Format != "md-4" || i4.Verdict != "warn")
            return "chunk-info 4N " + i4.Size + "/" + i4.Format + "/" + i4.Verdict;

        string pu = world.ChunkPath(0, 0, 2);
        Directory.CreateDirectory(Path.GetDirectoryName(pu)!);
        byte[] unknown = new byte[9];
        unknown[0] = 1;
        File.WriteAllBytes(pu, unknown);
        ChunkInfo iu = ChunkInfoReader.Read(pu);
        if (iu.Size != 9 || iu.RunCount != 1 || iu.Format != "unknown" || iu.Verdict != "unknown" || iu.SumLengths != 0)
            return "chunk-info unknown " + iu.Size + "/" + iu.Format + "/" + iu.Verdict;

        return "ok";
    }

    static string CheckFill()
    {
        using TestWorld world = TestWorld.Create("fill");
        using TestWorld data = TestWorld.Create("filldata");
        var runner = new OperationRunner(new DataPaths(data.Root));
        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
            return error;

        BlockEntry stone = BlockResolver.FindId(8)!.Value;
        ChunkSpan one = ChunkSpan.Between(from, from);

        FillPlan plan = FillOperation.BuildPlan(world.Root, one);
        if (plan.Count != 1 || plan.Create.Count != 1 || plan.Overwrite.Count != 0)
            return "fill plan create";
        // Plan is read-only: nothing may exist on disk yet.
        if (File.Exists(world.ChunkPath(0, 0, 0)))
            return "fill plan wrote file";

        OperationPlan createOp = FillOperation.BuildOperation(world.Root, one, stone, 0);
        if (createOp.Span is not { Count: 1 } || createOp.HudFrom != new HudPoint(0, 0, 0))
            return "fill operation span";
        OperationResult stoneResult = runner.Run(createOp, new OperationOptions());
        if (stoneResult.Status != "ok" || stoneResult.Written != 1 || stoneResult.Failed != 0)
            return "fill stone written";
        string stoneFile = world.ChunkPath(0, 0, 0);
        byte[] stoneBytes = File.ReadAllBytes(stoneFile);
        if (stoneBytes.Length != 7 || !stoneBytes.AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 0)))
            return "fill stone bytes";

        FillPlan again = FillOperation.BuildPlan(world.Root, one);
        if (again.Overwrite.Count != 1 || again.Create.Count != 0)
            return "fill plan overwrite";

        BlockEntry air = BlockResolver.FindId(1)!.Value;
        OperationPlan overwriteOp = FillOperation.BuildOperation(world.Root, one, air, 1);
        OperationResult airResult = runner.Run(overwriteOp, new OperationOptions());
        if (airResult.Status != "ok" || airResult.Written != 1 || airResult.Failed != 0)
            return "fill air written";
        byte[] airBytes = File.ReadAllBytes(stoneFile);
        if (airBytes.Length != 7 || !airBytes.AsSpan().SequenceEqual(ChunkFiles.CreatePayload(1, 1)))
            return "fill air bytes";

        return "ok";
    }

    static string CheckValidation()
    {
        using TestWorld world = TestWorld.Create("validate");
        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
            return error;
        ChunkSpan one = ChunkSpan.Between(from, from);

        BlockEntry zero = BlockResolver.FindId(0)!.Value;
        var errors = new List<string>();
        var warnings = new List<string>();
        FillOperation.Validate(world.Root, one, zero, errors, warnings);
        if (!errors.Exists(e => e.Contains("id 0")))
            return "validate id 0";

        BlockEntry stone = BlockResolver.FindId(8)!.Value;

        // 21x21x21 chunks = 9261 > 8192.
        var bigFrom = new HudPoint(0, 0, 0);
        var bigTo = new HudPoint(20 * 32 + 31, 20 * 32 + 31, 20 * 32 + 31);
        ChunkSpan big = ChunkSpan.Between(bigFrom, bigTo);
        if (big.Count != 9261)
            return "validate big span " + big.Count;
        errors.Clear();
        warnings.Clear();
        FillOperation.Validate(world.Root, big, stone, errors, warnings);
        if (!errors.Exists(e => e.Contains("максимум")))
            return "validate max chunks";

        using TestWorld noSeed = TestWorld.Create("noseed", seed: null);
        errors.Clear();
        warnings.Clear();
        FillOperation.Validate(noSeed.Root, one, stone, errors, warnings);
        if (!warnings.Exists(w => w.Contains("seed.txt")))
            return "validate seed warning";

        // No auto parent climb: a child folder without seed.txt must warn, not look at the parent.
        string child = Path.Combine(noSeed.Root, "child");
        Directory.CreateDirectory(child);
        File.WriteAllText(Path.Combine(noSeed.Root, "seed.txt"), "parent");
        errors.Clear();
        warnings.Clear();
        FillOperation.Validate(child, one, stone, errors, warnings);
        if (!warnings.Exists(w => w.Contains("seed.txt")))
            return "validate no parent climb";

        BlockEntry high = BlockResolver.FindId(300)!.Value;
        errors.Clear();
        warnings.Clear();
        FillOperation.Validate(world.Root, one, high, errors, warnings);
        if (!warnings.Exists(w => w.Contains("251")))
            return "validate high id warning";

        BlockEntry music = BlockResolver.FindId(238)!.Value;
        errors.Clear();
        warnings.Clear();
        FillOperation.Validate(world.Root, one, music, errors, warnings);
        if (!warnings.Exists(w => w.Contains("MUSIC")))
            return "validate advisory warning";

        return "ok";
    }

    // ---------------------------------------------------------------- backup / restore

    static string CheckBackupRestore()
    {
        TestWorld world = TestWorld.Create("backup");
        TestWorld dataRoot = TestWorld.Create("backupdata");
        var paths = new DataPaths(dataRoot.Root);
        var runner = new OperationRunner(paths);

        try
        {
            ChunkFiles.WriteFilled(world.Root, 0, 0, 0, 8, 3);
            ChunkFiles.WriteFilled(world.Root, 1, 0, 0, 9, 4);
            ChunkFiles.WriteFilled(world.Root, 0, 0, 1, 10, 5);
            byte[] originalA = File.ReadAllBytes(world.ChunkPath(0, 0, 0));
            byte[] originalB = File.ReadAllBytes(world.ChunkPath(1, 0, 0));
            byte[] originalC = File.ReadAllBytes(world.ChunkPath(0, 0, 1));

            // HUD (0,0,0)..(63,63,31) covers chunks (0..1, 0, 0..1): 3 existing + 1 new.
            if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
                return error;
            if (!HudPoint.TryParse("63, 63, 31", out HudPoint to, out error))
                return error;
            ChunkSpan span = ChunkSpan.Between(from, to);
            if (span.Count != 4 || span.Cy0 != 0 || span.Cy1 != 0 || span.Cz0 != 0 || span.Cz1 != 1)
                return "backup span " + span.Count;

            BlockEntry stone = BlockResolver.FindId(8)!.Value;
            OperationPlan plan = FillOperation.BuildOperation(world.Root, span, stone, 0);
            if (plan.Create.Count != 1 || plan.Overwrite.Count != 3)
                return "backup plan split " + plan.Create.Count + "/" + plan.Overwrite.Count;

            OperationResult run = runner.Run(plan, new OperationOptions());
            if (run.Status != "ok" || run.Written != 4 || run.Failed != 0)
                return "backup fill " + run.Status + " " + run.Written;
            if (string.IsNullOrEmpty(run.BackupPath) || !Directory.Exists(run.BackupPath))
                return "backup dir missing";

            // snapshot.zip must hold the three original chunks, byte for byte, and not the created one.
            string snapshot = Path.Combine(run.BackupPath, "snapshot.zip");
            var backedUp = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            using (var archive = System.IO.Compression.ZipFile.OpenRead(snapshot))
            {
                foreach (var entry in archive.Entries)
                {
                    using var stream = entry.Open();
                    using var memory = new MemoryStream();
                    stream.CopyTo(memory);
                    backedUp[entry.FullName] = memory.ToArray();
                }
            }

            if (backedUp.Count != 3)
                return "backup entry count " + backedUp.Count;
            if (!backedUp.TryGetValue("0_0_0/0_0_0.chunk", out byte[]? savedA) || !savedA.AsSpan().SequenceEqual(originalA))
                return "backup bytes A";
            if (!backedUp.TryGetValue("0_0_0/1_0_0.chunk", out byte[]? savedB) || !savedB.AsSpan().SequenceEqual(originalB))
                return "backup bytes B";
            if (!backedUp.TryGetValue("0_0_0/0_0_1.chunk", out byte[]? savedC) || !savedC.AsSpan().SequenceEqual(originalC))
                return "backup bytes C";

            if (!File.Exists(Path.Combine(run.BackupPath, "operation.json")))
                return "operation.json missing";
            if (!File.ReadAllBytes(world.ChunkPath(1, 0, 1)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 0)))
                return "fill did not write new chunk";

            if (HasTempFiles(world.Root) || HasTempFiles(dataRoot.Root))
                return "tmpwrite left after write";

            // Restore round-trip: originals come back, the created chunk is removed.
            var restoreService = new RestoreService(paths);
            RestorePlan restorePlan = restoreService.BuildPlan(run.BackupPath);
            if (!restorePlan.Ok)
                return "restore plan: " + string.Join("; ", restorePlan.Errors);
            if (restorePlan.Restore.Count != 3 || restorePlan.Delete.Count != 1)
                return "restore plan split " + restorePlan.Restore.Count + "/" + restorePlan.Delete.Count;

            RestoreResult restored = restoreService.Restore(restorePlan, new OperationOptions());
            if (restored.Status != "ok" || restored.Restored != 3 || restored.Deleted != 1)
                return "restore result " + restored.Status + " " + restored.Restored + "/" + restored.Deleted;

            if (!File.ReadAllBytes(world.ChunkPath(0, 0, 0)).AsSpan().SequenceEqual(originalA))
                return "restore bytes A";
            if (!File.ReadAllBytes(world.ChunkPath(1, 0, 0)).AsSpan().SequenceEqual(originalB))
                return "restore bytes B";
            if (!File.ReadAllBytes(world.ChunkPath(0, 0, 1)).AsSpan().SequenceEqual(originalC))
                return "restore bytes C";
            if (File.Exists(world.ChunkPath(1, 0, 1)))
                return "restore did not delete created chunk";

            if (HasTempFiles(world.Root) || HasTempFiles(dataRoot.Root))
                return "tmpwrite left after restore";

            List<JournalRecord> journal = Journal.ReadAll(paths);
            if (journal.Count != 2)
                return "journal lines " + journal.Count;
            if (journal[0].Status != "ok" || journal[1].Status != "ok")
                return "journal status " + journal[0].Status + "/" + journal[1].Status;
            if (journal[0].Type != "fill" || journal[1].Type != "restore")
                return "journal types";
            if (string.IsNullOrEmpty(journal[0].BackupPath))
                return "journal backup path";

            List<BackupInfo> history = new BackupService(paths).ListBackups(WorldPaths.WorldName(world.Root));
            if (history.Count != 2)
                return "backup list " + history.Count;
        }
        finally
        {
            world.Dispose();
            dataRoot.Dispose();
        }

        return "ok";
    }

    // ---------------------------------------------------------------- cancel / dry-run / lock

    static string CheckCancel()
    {
        TestWorld world = TestWorld.Create("cancel");
        TestWorld dataRoot = TestWorld.Create("canceldata");
        var paths = new DataPaths(dataRoot.Root);
        var runner = new OperationRunner(paths);

        try
        {
            if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
                return error;
            if (!HudPoint.TryParse("159, 0, 0", out HudPoint to, out error))
                return error;
            ChunkSpan span = ChunkSpan.Between(from, to);
            if (span.Count != 5)
                return "cancel span " + span.Count;

            BlockEntry stone = BlockResolver.FindId(8)!.Value;
            OperationPlan plan = FillOperation.BuildOperation(world.Root, span, stone, 0);

            using var cts = new CancellationTokenSource();
            var progress = new InlineProgress(p =>
            {
                if (p.DoneFiles >= 2)
                    cts.Cancel();
            });

            OperationResult result = runner.Run(plan, new OperationOptions
            {
                CancellationToken = cts.Token,
                Progress = progress
            });

            if (result.Status != "cancelled")
                return "cancel status " + result.Status;
            if (result.Written != 2)
                return "cancel written " + result.Written;
            if (result.NotWritten.Count != 3)
                return "cancel remaining " + result.NotWritten.Count;
            if (result.Cancelled != 3)
                return "cancel count " + result.Cancelled;

            int onDisk = 0;
            foreach ((int cx, int cy, int cz) in span.Enumerate())
            {
                if (File.Exists(world.ChunkPath(cx, cy, cz)))
                    onDisk++;
            }

            if (onDisk != 2)
                return "cancel files on disk " + onDisk;
            if (HasTempFiles(world.Root))
                return "cancel tmpwrite";
        }
        finally
        {
            world.Dispose();
            dataRoot.Dispose();
        }

        return "ok";
    }

    static string CheckDryRun()
    {
        TestWorld world = TestWorld.Create("dryrun");
        TestWorld dataRoot = TestWorld.Create("dryrundata");
        var paths = new DataPaths(dataRoot.Root);
        var runner = new OperationRunner(paths);

        try
        {
            ChunkFiles.WriteFilled(world.Root, 0, 0, 0, 8, 3);
            string chunk = world.ChunkPath(0, 0, 0);
            byte[] before = File.ReadAllBytes(chunk);

            if (!HudPoint.TryParse("0, 0, 0", out HudPoint point, out string error))
                return error;
            BlockEntry air = BlockResolver.FindId(1)!.Value;
            OperationPlan plan = FillOperation.BuildOperation(world.Root, ChunkSpan.Between(point, point), air, 0);

            OperationResult result = runner.Run(plan, new OperationOptions { DryRun = true });
            if (result.Status != "dry-run" || result.Written != 0)
                return "dry-run result " + result.Status + " " + result.Written;
            if (!File.ReadAllBytes(chunk).AsSpan().SequenceEqual(before))
                return "dry-run changed bytes";
            if (File.Exists(paths.JournalFile))
                return "dry-run wrote journal";
            if (Directory.Exists(paths.BackupsDir) && Directory.EnumerateFileSystemEntries(paths.BackupsDir).Any())
                return "dry-run wrote backup";
            if (HasTempFiles(world.Root))
                return "dry-run tmpwrite";
        }
        finally
        {
            world.Dispose();
            dataRoot.Dispose();
        }

        return "ok";
    }

    static string CheckLock()
    {
        TestWorld world = TestWorld.Create("lock");
        TestWorld dataRoot = TestWorld.Create("lockdata");
        var paths = new DataPaths(dataRoot.Root);

        try
        {
            WorldLock first = WorldLock.Acquire(paths, world.Root);
            bool rejected = false;
            try
            {
                using WorldLock second = WorldLock.Acquire(paths, world.Root);
            }
            catch (WorldLockedException)
            {
                rejected = true;
            }

            if (!rejected)
                return "second lock accepted";

            string lockFile = first.LockFile;
            if (!File.Exists(lockFile))
                return "lock file missing";
            first.Dispose();
            if (File.Exists(lockFile))
                return "lock file not released";

            using WorldLock third = WorldLock.Acquire(paths, world.Root);
            if (!File.Exists(lockFile))
                return "lock reacquire";
        }
        finally
        {
            world.Dispose();
            dataRoot.Dispose();
        }

        return "ok";
    }

    static string CheckContinueOnError()
    {
        TestWorld world = TestWorld.Create("continue");
        TestWorld dataRoot = TestWorld.Create("continuedata");
        var paths = new DataPaths(dataRoot.Root);
        var runner = new OperationRunner(paths);

        try
        {
            // Make the first target un-writable by placing a directory where the chunk file should be.
            string blocked = world.ChunkPath(0, 0, 0);
            Directory.CreateDirectory(blocked);
            byte[] payload = ChunkFiles.CreatePayload(8, 0);

            OperationPlan plan = new()
            {
                Type = OperationType.Fill,
                WorldPath = world.Root,
                NeedsBackup = false,
                ChunkCount = 2
            };
            plan.Files.Add(new OperationFile("0_0_0/0_0_0.chunk", PlanAction.Create, () => payload));
            plan.Files.Add(new OperationFile("0_0_0/1_0_0.chunk", PlanAction.Create, () => payload));

            OperationResult soft = runner.Run(plan, new OperationOptions { ContinueOnError = true });
            if (soft.Status != "partial" || soft.Failed != 1 || soft.Written != 1)
                return "continue-on-error " + soft.Status + " " + soft.Failed + "/" + soft.Written;
            if (!File.Exists(world.ChunkPath(1, 0, 0)))
                return "continue-on-error second file missing";
            if (HasTempFiles(world.Root))
                return "continue-on-error tmpwrite";
        }
        finally
        {
            world.Dispose();
            dataRoot.Dispose();
        }

        TestWorld strictWorld = TestWorld.Create("strict");
        TestWorld strictData = TestWorld.Create("strictdata");
        try
        {
            var strictRunner = new OperationRunner(new DataPaths(strictData.Root));
            string blocked = strictWorld.ChunkPath(0, 0, 0);
            Directory.CreateDirectory(blocked);
            byte[] payload = ChunkFiles.CreatePayload(8, 0);
            OperationPlan plan = new()
            {
                Type = OperationType.Fill,
                WorldPath = strictWorld.Root,
                NeedsBackup = false,
                ChunkCount = 2
            };
            plan.Files.Add(new OperationFile("0_0_0/0_0_0.chunk", PlanAction.Create, () => payload));
            plan.Files.Add(new OperationFile("0_0_0/1_0_0.chunk", PlanAction.Create, () => payload));

            OperationResult strict = strictRunner.Run(plan, new OperationOptions { ContinueOnError = false });
            if (strict.Status != "error" || strict.Written != 0)
                return "stop-on-error " + strict.Status + " " + strict.Written;
            if (File.Exists(strictWorld.ChunkPath(1, 0, 0)))
                return "stop-on-error wrote second file";
            if (strict.NotWritten.Count != 1)
                return "stop-on-error not written " + strict.NotWritten.Count;
        }
        finally
        {
            strictWorld.Dispose();
            strictData.Dispose();
        }

        return "ok";
    }

    // ---------------------------------------------------------------- import / copy (.bsbuild)

    static ChunkSpan SmallSpan() => new(0, 0, 0, 1, 0, 1);

    static string WriteArchive(TestWorld world, TestWorld data, string name, ChunkSpan span, out string path)
    {
        path = Path.Combine(data.Root, name + ".bsbuild");
        BsBuildPlan plan = BsBuildWriter.BuildPlan(world.Root, span);
        if (!plan.Ok)
            return "archive plan: " + string.Join("; ", plan.Errors);
        BsBuildResult result = BsBuildWriter.Write(plan, path, new DataPaths(data.Root), new OperationOptions());
        return result.Ok ? "ok" : "archive write: " + string.Join("; ", result.Errors);
    }

    static string CheckBsBuildImport()
    {
        using TestWorld src = TestWorld.Create("bsimportsrc");
        using TestWorld dst = TestWorld.Create("bsimportdst");
        using TestWorld data = TestWorld.Create("bsimportdata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        ChunkFiles.WriteFilled(src.Root, 1, 0, 0, 9, 4);
        ChunkFiles.WriteFilled(src.Root, 0, 0, 1, 10, 5);
        byte[] chestBytes = { 1, 2, 3, 4 };
        WriteChest(src.Root, 40, 5, 40, chestBytes);
        byte[] signBytes = { 7, 0, 1, 2, 3, 4 };
        File.WriteAllBytes(Path.Combine(src.Root, "Sign"), signBytes);
        string made = WriteArchive(src, data, "roundtrip", SmallSpan(), out string archive);
        if (made != "ok")
            return made;

        BsBuildReadResult read = BsBuildReader.Read(archive);
        if (!read.Ok)
            return "import read: " + string.Join("; ", read.Errors);
        using (var stream = File.OpenRead(archive))
        {
            BsBuildReadResult streamed = BsBuildReader.Read(stream);
            if (!streamed.Ok || streamed.Archive!.Files.Count != read.Archive!.Files.Count)
                return "import stream read: " + string.Join("; ", streamed.Errors);
        }

        OperationPlan plan = BsBuildImporter.BuildPlan(dst.Root, read.Archive!);
        if (plan.Errors.Count > 0)
            return "import plan: " + string.Join("; ", plan.Errors);
        if (plan.Create.Count != 5 || plan.Overwrite.Count != 0 || plan.ChunkCount != 3)
            return "import plan split " + plan.Create.Count + "/" + plan.Overwrite.Count + "/" + plan.ChunkCount;

        var paths = new DataPaths(data.Root);
        OperationResult result = new OperationRunner(paths).Run(plan, new OperationOptions());
        if (result.Status != "ok" || result.Written != 5 || result.Failed != 0)
            return "import result " + result.Status + " " + result.Written + "/" + result.Failed;

        if (!File.ReadAllBytes(dst.ChunkPath(0, 0, 0)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 3)))
            return "import chunk 0 bytes";
        if (!File.ReadAllBytes(dst.ChunkPath(1, 0, 0)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(9, 4)))
            return "import chunk 1 bytes";
        if (!File.ReadAllBytes(dst.ChunkPath(0, 0, 1)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(10, 5)))
            return "import chunk 2 bytes";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "0_0_0", "40_5_40.chest")).AsSpan().SequenceEqual(chestBytes))
            return "import chest bytes";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "Sign")).AsSpan().SequenceEqual(signBytes))
            return "import sign bytes";
        if (HasTempFiles(dst.Root) || HasTempFiles(data.Root))
            return "import tmpwrite left";

        List<JournalRecord> journal = Journal.ReadAll(paths);
        if (journal.Count != 2 || journal[0].Type != "export" || journal[1].Type != "import")
            return "import journal " + journal.Count;

        return "ok";
    }

    static string CheckBsBuildImportOffset()
    {
        using TestWorld src = TestWorld.Create("bsoffsetsrc");
        using TestWorld dst = TestWorld.Create("bsoffsetdst");
        using TestWorld data = TestWorld.Create("bsoffsetdata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        ChunkFiles.WriteFilled(src.Root, 16, 0, 0, 9, 4);
        ChunkFiles.WriteFilled(src.Root, 0, 0, 1, 10, 5);
        byte[] chestBytes = { 11, 12, 13, 14 };
        WriteChest(src.Root, 10, 5, 20, chestBytes);

        string made = WriteArchive(src, data, "offset", new ChunkSpan(0, 0, 0, 16, 0, 1), out string archive);
        if (made != "ok")
            return made;

        BsBuildReadResult read = BsBuildReader.Read(archive);
        if (!read.Ok)
            return "offset read: " + string.Join("; ", read.Errors);

        OperationPlan plan = BsBuildImporter.BuildPlan(dst.Root, read.Archive!, 1, -1, 2);
        if (plan.Errors.Count > 0)
            return "offset plan: " + string.Join("; ", plan.Errors);
        foreach (string expected in new[]
                 {
                     "0_-1_0/1_-1_2.chunk",
                     "1_-1_0/17_-1_2.chunk",
                     "0_-1_0/1_-1_3.chunk",
                     "0_-1_0/42_-27_84.chest"
                 })
        {
            if (!plan.Create.Contains(expected, StringComparer.Ordinal))
                return "offset plan missing " + expected;
        }

        OperationResult result = new OperationRunner(new DataPaths(data.Root)).Run(plan, new OperationOptions());
        if (result.Status != "ok" || result.Written != 4)
            return "offset result " + result.Status + " " + result.Written;

        if (!File.ReadAllBytes(Path.Combine(dst.Root, "0_-1_0", "1_-1_2.chunk")).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 3)))
            return "offset chunk bytes";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "1_-1_0", "17_-1_2.chunk")).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(9, 4)))
            return "offset region bytes";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "0_-1_0", "42_-27_84.chest")).AsSpan().SequenceEqual(chestBytes))
            return "offset chest bytes";

        return "ok";
    }

    static string MutateArchive(string source, string target,
        Action<Dictionary<string, byte[]>, JsonObject> mutate)
    {
        Dictionary<string, byte[]> zip = ReadZip(source);
        JsonObject manifest = JsonNode.Parse(zip[BsBuildWriter.ManifestName])!.AsObject();
        mutate(zip, manifest);
        zip[BsBuildWriter.ManifestName] = System.Text.Encoding.UTF8.GetBytes(manifest.ToJsonString());

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var stream = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
        using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: false);
        foreach (KeyValuePair<string, byte[]> pair in zip)
        {
            System.IO.Compression.ZipArchiveEntry entry = archive.CreateEntry(pair.Key);
            using Stream output = entry.Open();
            output.Write(pair.Value, 0, pair.Value.Length);
        }

        return target;
    }

    static string CheckBsBuildReject()
    {
        using TestWorld src = TestWorld.Create("bsrejectsrc");
        using TestWorld dst = TestWorld.Create("bsrejectdst");
        using TestWorld data = TestWorld.Create("bsrejectdata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        WriteChest(src.Root, 40, 5, 40, new byte[] { 1, 2, 3, 4 });
        string made = WriteArchive(src, data, "valid", SmallSpan(), out string valid);
        if (made != "ok")
            return made;

        ChunkFiles.WriteFilled(dst.Root, 0, 0, 0, 9, 4);
        File.WriteAllBytes(Path.Combine(dst.Root, "Sign"), new byte[] { 5, 5, 5 });
        Dictionary<string, byte[]> before = SnapshotWorld(dst.Root);
        var paths = new DataPaths(data.Root);
        int journalBefore = Journal.ReadAll(paths).Count;

        string evil = MutateArchive(valid, Path.Combine(data.Root, "evil.bsbuild"), (zip, manifest) =>
        {
            byte[] payload = { 9, 9, 9 };
            zip["../../evil"] = payload;
            manifest["files"]!.AsArray().Add(new JsonObject
            {
                ["path"] = "../../evil",
                ["bytes"] = payload.Length,
                ["sha256"] = BsBuildWriter.Sha256Hex(payload)
            });
        });
        BsBuildReadResult slip = BsBuildReader.Read(evil);
        if (slip.Ok || !slip.Errors.Exists(e => e.Contains("..")))
            return "zip-slip accepted: " + string.Join("; ", slip.Errors);

        string badHash = MutateArchive(valid, Path.Combine(data.Root, "badsha.bsbuild"), (zip, _) =>
        {
            zip["chunks/0_0_0/0_0_0.chunk"] = ChunkFiles.CreatePayload(9, 3);
        });
        BsBuildReadResult hash = BsBuildReader.Read(badHash);
        if (hash.Ok || !hash.Errors.Exists(e => e.Contains("sha256")))
            return "bad sha accepted: " + string.Join("; ", hash.Errors);

        string badVersion = MutateArchive(valid, Path.Combine(data.Root, "badversion.bsbuild"), (_, manifest) =>
        {
            manifest["formatVersion"] = 99;
        });
        BsBuildReadResult version = BsBuildReader.Read(badVersion);
        if (version.Ok || !version.Errors.Exists(e => e.Contains("Версия")))
            return "bad version accepted: " + string.Join("; ", version.Errors);

        string badSize = MutateArchive(valid, Path.Combine(data.Root, "badsize.bsbuild"), (zip, manifest) =>
        {
            byte[] corrupt = new byte[8];
            corrupt[0] = 1;
            zip["chunks/0_0_0/0_0_0.chunk"] = corrupt;
            foreach (JsonNode? node in manifest["files"]!.AsArray())
            {
                if (node is JsonObject file && string.Equals(file["path"]?.GetValue<string>(), "chunks/0_0_0/0_0_0.chunk", StringComparison.Ordinal))
                {
                    file["bytes"] = corrupt.Length;
                    file["sha256"] = BsBuildWriter.Sha256Hex(corrupt);
                }
            }
        });
        BsBuildReadResult size = BsBuildReader.Read(badSize);
        if (size.Ok || !size.Errors.Exists(e => e.Contains("размер чанка")))
            return "bad chunk size accepted: " + string.Join("; ", size.Errors);

        if (!SameSnapshot(before, SnapshotWorld(dst.Root)))
            return "rejected archive touched world";
        if (Journal.ReadAll(paths).Count != journalBefore)
            return "rejected archive wrote journal";
        if (File.Exists(Path.Combine(dst.Root, "evil")))
            return "zip-slip file created";

        return "ok";
    }

    static string CheckBsBuildConflicts()
    {
        using TestWorld src = TestWorld.Create("bsconflictsrc");
        using TestWorld dst = TestWorld.Create("bsconflictdst");
        using TestWorld data = TestWorld.Create("bsconflictdata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        byte[] sourceChest = { 1, 2, 3, 4 };
        WriteChest(src.Root, 10, 5, 40, sourceChest);
        byte[] sourceSign = { 7, 0, 3 };
        File.WriteAllBytes(Path.Combine(src.Root, "Sign"), sourceSign);

        byte[] oldChunk = ChunkFiles.CreatePayload(9, 4);
        ChunkFiles.WriteFilled(dst.Root, 0, 0, 0, 9, 4);
        byte[] oldChest = { 8, 8, 8, 8 };
        WriteChest(dst.Root, 10, 5, 40, oldChest);
        byte[] oldSign = { 4, 4, 4 };
        File.WriteAllBytes(Path.Combine(dst.Root, "Sign"), oldSign);

        string made = WriteArchive(src, data, "conflicts", SmallSpan(), out string archive);
        if (made != "ok")
            return made;
        BsBuildReadResult read = BsBuildReader.Read(archive);
        if (!read.Ok)
            return "conflicts read: " + string.Join("; ", read.Errors);

        var paths = new DataPaths(data.Root);
        OperationPlan plan = BsBuildImporter.BuildPlan(dst.Root, read.Archive!);
        if (!plan.Overwrite.Contains("0_0_0/0_0_0.chunk", StringComparer.Ordinal))
            return "default chunk conflict is not replace";
        if (!plan.Skip.Contains("0_0_0/10_5_40.chest", StringComparer.Ordinal))
            return "default chest conflict is not skip";
        if (!plan.Skip.Contains("Sign", StringComparer.Ordinal)
            || !plan.Warnings.Exists(w => w.Contains("Sign")))
            return "default sign conflict is not skip+warning";

        OperationResult result = new OperationRunner(paths).Run(plan, new OperationOptions());
        if (result.Status != "ok" || result.Written != 1 || string.IsNullOrEmpty(result.BackupPath))
            return "conflicts result " + result.Status + " " + result.Written;
        if (!File.ReadAllBytes(dst.ChunkPath(0, 0, 0)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 3)))
            return "conflicts chunk not replaced";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "0_0_0", "10_5_40.chest")).AsSpan().SequenceEqual(oldChest))
            return "conflicts chest changed";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "Sign")).AsSpan().SequenceEqual(oldSign))
            return "conflicts Sign changed";

        RestorePlan restorePlan = new RestoreService(paths).BuildPlan(result.BackupPath);
        if (!restorePlan.Ok)
            return "conflicts restore plan: " + string.Join("; ", restorePlan.Errors);
        RestoreResult restored = new RestoreService(paths).Restore(restorePlan, new OperationOptions());
        if (restored.Status != "ok" || restored.Restored != 1)
            return "conflicts restore " + restored.Status;
        if (!File.ReadAllBytes(dst.ChunkPath(0, 0, 0)).AsSpan().SequenceEqual(oldChunk))
            return "conflicts restore bytes";

        OperationPlan replaceChest = BsBuildImporter.BuildPlan(dst.Root, read.Archive!, 0, 0, 0,
            new BsBuildConflictOptions { ChestConflict = "replace" });
        if (!replaceChest.Overwrite.Contains("0_0_0/10_5_40.chest", StringComparer.Ordinal))
            return "explicit chest replace missing";
        OperationResult second = new OperationRunner(paths).Run(replaceChest, new OperationOptions());
        if (second.Status != "ok" || second.Written != 2)
            return "explicit chest replace result " + second.Status + " " + second.Written;
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "0_0_0", "10_5_40.chest")).AsSpan().SequenceEqual(sourceChest))
            return "explicit chest replace bytes";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "Sign")).AsSpan().SequenceEqual(oldSign))
            return "explicit chest replace changed Sign";

        return "ok";
    }

    static string CheckBsBuildConflictAsk()
    {
        // Stored vocabulary: skip | replace | ask; plan policy: skip | replace.
        if (!BsBuildConflictOptions.IsStoredPolicy("ask") || !BsBuildConflictOptions.IsStoredPolicy("ASK"))
            return "stored ask policy rejected";
        if (!BsBuildConflictOptions.IsStoredPolicy("skip") || !BsBuildConflictOptions.IsStoredPolicy("replace"))
            return "stored concrete policy rejected";
        if (BsBuildConflictOptions.IsStoredPolicy("explode"))
            return "stored unknown policy accepted";
        if (BsBuildConflictOptions.IsValid("ask") || !BsBuildConflictOptions.IsValid("replace") || !BsBuildConflictOptions.IsValid("skip"))
            return "plan policy vocabulary";

        // Stored ask resolves to the safe fallback (skip): nothing is overwritten without consent.
        if (BsBuildConflictOptions.ResolveAsk("ask", BsBuildConflictOptions.Skip) != BsBuildConflictOptions.Skip)
            return "ask resolve to fallback";
        if (BsBuildConflictOptions.ResolveAsk("replace", BsBuildConflictOptions.Skip) != "replace")
            return "concrete resolve failed";
        if (BsBuildConflictOptions.ResolveAsk(null, "replace") != "replace")
            return "null resolve failed";

        using TestWorld src = TestWorld.Create("bsconflictasksrc");
        using TestWorld dst = TestWorld.Create("bsconflictaskdst");
        using TestWorld data = TestWorld.Create("bsconflictaskdata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        byte[] sourceChest = { 1, 2, 3, 4 };
        WriteChest(src.Root, 10, 5, 40, sourceChest);
        // Целевой мир уже имеет чанк и сундук: ask должен безопасно пропустить их.
        ChunkFiles.WriteFilled(dst.Root, 0, 0, 0, 9, 4);
        WriteChest(dst.Root, 10, 5, 40, new byte[] { 8, 8, 8, 8 });
        string made = WriteArchive(src, data, "ask", SmallSpan(), out string archive);
        if (made != "ok")
            return made;
        BsBuildReadResult read = BsBuildReader.Read(archive);
        if (!read.Ok)
            return "ask read: " + string.Join("; ", read.Errors);

        // Ask → безопасный skip: существующий чанк и сундук не перезаписываются, ошибок нет.
        OperationPlan plan = BsBuildImporter.BuildPlan(dst.Root, read.Archive!, 0, 0, 0,
            new BsBuildConflictOptions { ChunkConflict = "ask", ChestConflict = "ask" });
        if (plan.Errors.Count > 0)
            return "ask plan errors: " + string.Join("; ", plan.Errors);
        if (!plan.Skip.Contains("0_0_0/0_0_0.chunk", StringComparer.Ordinal))
            return "ask plan chunk not skipped";
        if (!plan.Skip.Contains("0_0_0/10_5_40.chest", StringComparer.Ordinal))
            return "ask plan chest not skipped";

        var paths = new DataPaths(data.Root);
        BsBuildCopyResult copyAsk = BsBuildCopier.Run(src.Root, SmallSpan(), dst.Root, 0, 0, 0, paths,
            new OperationOptions { DryRun = true },
            new BsBuildConflictOptions { ChunkConflict = "ask", ChestConflict = "ask" });
        if (!copyAsk.Ok || copyAsk.Plan == null)
            return "ask copy preview: " + string.Join("; ", copyAsk.Errors);
        if (copyAsk.Conflicts is null || copyAsk.Conflicts.ChunkPolicy != "skip" || copyAsk.Conflicts.ChestPolicy != "skip")
            return "ask copy conflict policy not resolved";
        if (!copyAsk.Plan.Skip.Contains("0_0_0/0_0_0.chunk", StringComparer.Ordinal))
            return "ask copy preview chunk not skipped";

        // Неизвестная stored-политика → понятное сообщение об ошибке плана.
        OperationPlan unknown = BsBuildImporter.BuildPlan(dst.Root, read.Archive!, 0, 0, 0,
            new BsBuildConflictOptions { ChunkConflict = "explode", ChestConflict = "skip" });
        if (unknown.Errors.Count == 0 || !unknown.Errors.Exists(e => e.Contains("Неизвестная политика конфликта чанков: explode.")))
            return "unknown policy error: " + string.Join("; ", unknown.Errors);

        return "ok";
    }

    static string CheckBsBuildImportDryRun()
    {
        using TestWorld src = TestWorld.Create("bsimportdrysrc");
        using TestWorld dst = TestWorld.Create("bsimportdrydst");
        using TestWorld data = TestWorld.Create("bsimportdrydata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        string made = WriteArchive(src, data, "dry", SmallSpan(), out string archive);
        if (made != "ok")
            return made;

        BsBuildReadResult read = BsBuildReader.Read(archive);
        if (!read.Ok)
            return "import dry read: " + string.Join("; ", read.Errors);
        OperationPlan plan = BsBuildImporter.BuildPlan(dst.Root, read.Archive!);
        var paths = new DataPaths(data.Root);
        int journalBefore = Journal.ReadAll(paths).Count;
        OperationResult result = new OperationRunner(paths).Run(plan, new OperationOptions { DryRun = true });
        if (result.Status != "dry-run" || result.Written != 0)
            return "import dry result " + result.Status + " " + result.Written;
        if (File.Exists(dst.ChunkPath(0, 0, 0)))
            return "import dry wrote chunk";
        if (Journal.ReadAll(paths).Count != journalBefore)
            return "import dry wrote journal";
        if (Directory.Exists(paths.BackupsDir) && Directory.EnumerateFileSystemEntries(paths.BackupsDir).Any())
            return "import dry wrote backup";
        if (HasTempFiles(dst.Root))
            return "import dry tmpwrite";

        return "ok";
    }

    static string CheckBsBuildCopy()
    {
        using TestWorld src = TestWorld.Create("bscopyrysrc");
        using TestWorld dst = TestWorld.Create("bscopyrdst");
        using TestWorld data = TestWorld.Create("bscopyrdata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        ChunkFiles.WriteFilled(src.Root, 1, 0, 0, 9, 4);
        byte[] chestBytes = { 1, 2, 3, 4 };
        WriteChest(src.Root, 10, 5, 20, chestBytes);
        byte[] signBytes = SignFile.Build(new[] { new SignEntry(10, 5, 20, "copy-sign") });
        File.WriteAllBytes(Path.Combine(src.Root, "Sign"), signBytes);

        var paths = new DataPaths(data.Root);
        BsBuildCopyResult run = BsBuildCopier.Run(src.Root, SmallSpan(), dst.Root, 1, -1, 2, paths, new OperationOptions());
        if (!run.Ok)
            return "copy result " + (run.Result?.Status ?? "error") + ": " + string.Join("; ", run.Errors);
        if (run.Result!.Written != 4)
            return "copy written " + run.Result.Written;
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "0_-1_0", "1_-1_2.chunk")).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 3)))
            return "copy chunk bytes";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "0_-1_0", "2_-1_2.chunk")).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(9, 4)))
            return "copy second chunk bytes";
        if (!File.ReadAllBytes(Path.Combine(dst.Root, "0_-1_0", "42_-27_84.chest")).AsSpan().SequenceEqual(chestBytes))
            return "copy chest bytes";
        SignReadResult copySign = SignFile.ReadFile(Path.Combine(dst.Root, "Sign"));
        if (!copySign.CanRewrite || !copySign.Signs.Any(s => s.X == 42 && s.Y == -27 && s.Z == 84 && s.Text == "copy-sign"))
            return "copy sign bytes";
        if (Directory.EnumerateFiles(data.Root, "*.bsbuild", SearchOption.AllDirectories).Any())
            return "copy temp archive left";
        if (HasTempFiles(dst.Root) || HasTempFiles(src.Root))
            return "copy tmpwrite left";

        using TestWorld dryTarget = TestWorld.Create("bscopyrdrydst");
        using TestWorld dryData = TestWorld.Create("bscopyrdrydata");
        BsBuildCopyResult dry = BsBuildCopier.Run(src.Root, SmallSpan(), dryTarget.Root, 0, 0, 0,
            new DataPaths(dryData.Root), new OperationOptions { DryRun = true });
        if (!dry.Ok || dry.Result!.Status != "dry-run" || dry.Result.Written != 0)
            return "copy dry result " + (dry.Result?.Status ?? "none") + ": " + string.Join("; ", dry.Errors);
        if (File.Exists(dryTarget.ChunkPath(0, 0, 0)))
            return "copy dry wrote chunk";
        if (Directory.EnumerateFiles(dryData.Root, "*.bsbuild", SearchOption.AllDirectories).Any())
            return "copy dry temp archive left";

        using TestWorld same = TestWorld.Create("bscpyrsame");
        using TestWorld sameData = TestWorld.Create("bscpyrsamedata");
        ChunkFiles.WriteFilled(same.Root, 0, 0, 0, 8, 3);
        ChunkFiles.WriteFilled(same.Root, 1, 0, 0, 9, 4);
        BsBuildCopyResult overlap = BsBuildCopier.Run(same.Root, SmallSpan(), same.Root, 1, 0, 0,
            new DataPaths(sameData.Root), new OperationOptions());
        if (!overlap.Ok)
            return "copy overlap: " + string.Join("; ", overlap.Errors);
        if (!File.ReadAllBytes(same.ChunkPath(1, 0, 0)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(8, 3)))
            return "copy overlap cascade first";
        if (!File.ReadAllBytes(same.ChunkPath(2, 0, 0)).AsSpan().SequenceEqual(ChunkFiles.CreatePayload(9, 4)))
            return "copy overlap cascade second";

        return "ok";
    }

    // ---------------------------------------------------------------- cut (two phases)

    static string CheckBsBuildPreview()
    {
        using TestWorld src = TestWorld.Create("bspreviewsrc");
        using TestWorld data = TestWorld.Create("bspreviewdata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        ChunkFiles.WriteFilled(src.Root, 1, 0, 0, 9, 4);
        string made = WriteArchive(src, data, "preview", new ChunkSpan(0, 0, 0, 1, 0, 0), out string archive);
        if (made != "ok")
            return "bsbuild preview: " + made;

        string[] before = Directory.GetFiles(data.Root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Heightmap map = BsBuildPreview.Run(new BsBuildPreviewOptions { BuildPath = archive, Step = 1 });
        string[] after = Directory.GetFiles(data.Root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();
        if (!before.SequenceEqual(after))
            return "bsbuild preview: пишет на диск";

        // Two chunks along X, one along Z: the map is 64x32 blocks, the top of each filled
        // chunk is its own block (stone at x=0, sand at x=32), surface Y = 32.
        if (map.Width != 64 || map.Depth != 32 || map.Step != 1)
            return "bsbuild preview: размер " + map.Width + "x" + map.Depth + " шаг " + map.Step;
        if (map.SurfaceY[map.Index(0, 0)] != 32 || map.TopBlockId[map.Index(0, 0)] != 8)
            return "bsbuild preview: камень " + map.SurfaceY[map.Index(0, 0)]
                   + "/" + map.TopBlockId[map.Index(0, 0)];
        if (map.TopBlockId[map.Index(32, 0)] != 9)
            return "bsbuild preview: песок " + map.TopBlockId[map.Index(32, 0)];
        if (map.WaterLevelTint)
            return "bsbuild preview: постройка не должна танировать воду";

        // Step sampling keeps both sides small; a coarse step samples every Nth column.
        Heightmap coarse = BsBuildPreview.Run(new BsBuildPreviewOptions { BuildPath = archive, Step = 8 });
        if (coarse.Step != 8 || coarse.Width != 63 / 8 + 1 || coarse.Depth != 31 / 8 + 1)
            return "bsbuild preview: шаг " + coarse.Step + " " + coarse.Width + "x" + coarse.Depth;
        if (BsBuildPreview.EffectiveStep(64, 1) != 1 || BsBuildPreview.EffectiveStep(512, 1) != 2)
            return "bsbuild preview: EffectiveStep";

        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            try
            {
                BsBuildPreview.Run(new BsBuildPreviewOptions
                {
                    BuildPath = archive,
                    CancellationToken = cancellation.Token
                });
                return "bsbuild preview: отмена не сработала";
            }
            catch (OperationCanceledException)
            {
            }
        }

        return "ok";
    }

    static string CheckCut()
    {
        using TestWorld world = TestWorld.Create("cut");
        using TestWorld data = TestWorld.Create("cutdata");
        var paths = new DataPaths(data.Root);

        try
        {
            ChunkFiles.WriteFilled(world.Root, 0, 0, 0, 8, 3);
            ChunkFiles.WriteFilled(world.Root, 1, 0, 0, 9, 4);
            ChunkFiles.WriteFilled(world.Root, 0, 0, 1, 10, 5);
            // (1,0,1) is absent: cut must create an Air chunk so nothing regrows.
            string outsideChunk = ChunkFiles.WriteFilled(world.Root, 2, 0, 0, 11, 6);
            byte[] outsideBytes = File.ReadAllBytes(outsideChunk);

            byte[] insideChest = { 1, 2, 3, 4 };
            byte[] outsideChest = { 5, 6, 7, 8 };
            WriteChest(world.Root, 40, 5, 40, insideChest);
            WriteChest(world.Root, 200, 5, 40, outsideChest);
            string chestInside = Path.Combine(world.Root, "0_0_0", "40_5_40.chest");
            string chestOutside = Path.Combine(world.Root, ChunkFiles.RegionName(6, 0, 1), "200_5_40.chest");

            var signEntries = new List<SignEntry>
            {
                new SignEntry(40, 5, 40, "inside"),
                new SignEntry(200, 5, 40, "outside"),
            };
            byte[] signBytes = SignFile.Build(signEntries);
            string signPath = Path.Combine(world.Root, "Sign");
            File.WriteAllBytes(signPath, signBytes);

            Dictionary<string, byte[]> before = SnapshotWorld(world.Root);
            var originals = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["0_0_0/0_0_0.chunk"] = File.ReadAllBytes(world.ChunkPath(0, 0, 0)),
                ["0_0_0/1_0_0.chunk"] = File.ReadAllBytes(world.ChunkPath(1, 0, 0)),
                ["0_0_0/0_0_1.chunk"] = File.ReadAllBytes(world.ChunkPath(0, 0, 1))
            };

            if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string error))
                return error;
            if (!HudPoint.TryParse("63, 63, 31", out HudPoint to, out error))
                return error;
            ChunkSpan span = ChunkSpan.Between(from, to);
            if (span.Count != 4)
                return "cut span " + span.Count;

            const byte light = 1; // SUN by default

            string previewFolder = Path.Combine(data.Root, "preview-cut");
            CutPlan preview = CutOperation.BuildPlan(world.Root, span, previewFolder, light);
            if (!preview.Ok)
                return "cut plan: " + string.Join("; ", preview.Errors);
            if (preview.Replace!.Overwrite.Count != 4 || preview.Replace.Create.Count != 1
                || preview.Replace.Delete.Count != 1)
                return "cut plan split " + preview.Replace.Overwrite.Count + "/"
                       + preview.Replace.Create.Count + "/" + preview.Replace.Delete.Count;
            if (!preview.Replace.Overwrite.Contains("Sign", StringComparer.Ordinal))
                return "cut plan missing Sign overwrite";
            if (preview.Warnings.Exists(w => w.Contains("не трогается до этапа 6")))
                return "cut plan still has old stage6 warning";
            if (!SameSnapshot(before, SnapshotWorld(world.Root)))
                return "cut plan changed world";
            if (Directory.Exists(previewFolder))
                return "cut plan wrote Cut folder";
            if (!preview.Export!.Entries.All(e => !e.ArchivePath.StartsWith("chunks/", StringComparison.Ordinal)
                                                  && !e.ArchivePath.StartsWith("chests/", StringComparison.Ordinal)))
                return "cut plan uses archive paths";
            BsBuildEntry? previewSign = preview.Export.Entries.SingleOrDefault(e => e.Kind == "sign");
            if (previewSign == null || previewSign.ArchivePath != "Sign"
                || !File.ReadAllBytes(previewSign.SourcePath).AsSpan().SequenceEqual(signBytes))
                return "cut plan selected Sign";
            string previewWorld = Path.Combine(previewFolder, WorldPaths.WorldName(world.Root));
            if (!string.Equals(preview.OutPath, previewWorld, StringComparison.Ordinal))
                return "cut plan world folder: " + preview.OutPath;

            string dryFolder = Path.Combine(data.Root, "dry-cut");
            CutResult dry = CutOperation.Run(world.Root, span, dryFolder, light, paths,
                new OperationOptions { DryRun = true });
            if (!dry.Ok || dry.Replace?.Status != "dry-run")
                return "cut dry-run " + dry.Status + ": " + string.Join("; ", dry.Errors);
            if (Directory.Exists(dryFolder))
                return "cut dry-run wrote Cut folder";
            if (!SameSnapshot(before, SnapshotWorld(world.Root)))
                return "cut dry-run changed world";
            if (File.Exists(paths.JournalFile))
                return "cut dry-run wrote journal";
            if (Directory.Exists(paths.BackupsDir) && Directory.EnumerateFileSystemEntries(paths.BackupsDir).Any())
                return "cut dry-run wrote backup";
            if (HasTempFiles(world.Root))
                return "cut dry-run tmpwrite";

            // Phase A failure: a file where the Cut folder should be.
            string blocker = Path.Combine(data.Root, "not-a-dir");
            File.WriteAllText(blocker, "x");
            CutResult failed = CutOperation.Run(world.Root, span, Path.Combine(blocker, "cut"), light,
                paths, new OperationOptions());
            if (failed.Ok || failed.Replace != null || failed.Export?.Ok == true)
                return "failed cut staging accepted";
            if (!SameSnapshot(before, SnapshotWorld(world.Root)))
                return "failed cut staging touched world";
            if (HasTempFiles(world.Root) || HasTempFiles(data.Root))
                return "failed cut staging tmpwrite";
            File.Delete(blocker);

            string cutRoot = Path.Combine(data.Root, "cut");
            CutResult cut = CutOperation.Run(world.Root, span, cutRoot, light, paths, new OperationOptions());
            if (!cut.Ok || cut.Status != "ok")
                return "cut result " + cut.Status + ": " + string.Join("; ", cut.Errors);
            if (cut.Export?.Chunks != 3 || cut.Export.Chests != 1 || !cut.Export.HasSign)
                return "cut staging counts " + cut.Export?.Chunks + "/" + cut.Export?.Chests;
            if (cut.Verify?.Ok != true || !Directory.Exists(cut.ArchivePath))
                return "cut folder not verified";
            string cutFolder = Path.Combine(cutRoot, WorldPaths.WorldName(world.Root));
            if (!string.Equals(cut.ArchivePath, cutFolder, StringComparison.Ordinal))
                return "cut folder world name: " + cut.ArchivePath;
            if (string.IsNullOrEmpty(cut.BackupPath))
                return "cut has no backup";

            var stagedExpected = new Dictionary<string, byte[]>(originals, StringComparer.Ordinal)
            {
                ["0_0_0/40_5_40.chest"] = insideChest,
                ["Sign"] = signBytes
            };
            int stagedFiles = 0;
            foreach (string file in Directory.EnumerateFiles(cutFolder, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(cutFolder, file).Replace('\\', '/');
                if (!stagedExpected.TryGetValue(relative, out byte[]? expected))
                    return "unexpected file in Cut folder: " + relative;
                if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(expected))
                    return "Cut folder lost original bytes " + relative;
                stagedFiles++;
            }

            if (stagedFiles != stagedExpected.Count)
                return "Cut folder file count " + stagedFiles;
            if (Directory.EnumerateFiles(cutFolder, "*.bsbuild", SearchOption.AllDirectories).Any())
                return "cut wrote .bsbuild into Cut folder";

            byte[] air = ChunkFiles.CreatePayload(1, light);
            foreach ((int cx, int cy, int cz) in span.Enumerate())
            {
                string file = world.ChunkPath(cx, cy, cz);
                if (!File.Exists(file))
                    return "cut did not create air chunk " + file;
                byte[] bytes = File.ReadAllBytes(file);
                if (bytes.Length != 7 || !bytes.AsSpan().SequenceEqual(air))
                    return "cut chunk bytes " + file;
            }

            if (!File.ReadAllBytes(outsideChunk).AsSpan().SequenceEqual(outsideBytes))
                return "cut changed outside chunk";
            if (File.Exists(chestInside))
                return "cut left chest in span";
            if (!File.ReadAllBytes(chestOutside).AsSpan().SequenceEqual(outsideChest))
                return "cut changed outside chest";
            SignReadResult cutSignRead = SignFile.ReadFile(signPath);
            if (!cutSignRead.CanRewrite || cutSignRead.Signs.Count != 1 || cutSignRead.Signs[0].Text != "outside")
                return "cut sign not cleaned";

            Dictionary<string, byte[]> backup = ReadZip(Path.Combine(cut.BackupPath, "snapshot.zip"));
            if (backup.Count != 5)
                return "cut backup entry count " + backup.Count;
            foreach (KeyValuePair<string, byte[]> pair in originals)
            {
                if (!backup.TryGetValue(pair.Key, out byte[]? saved) || !saved.AsSpan().SequenceEqual(pair.Value))
                    return "cut backup bytes " + pair.Key;
            }

            if (!backup.TryGetValue("0_0_0/40_5_40.chest", out byte[]? savedChest)
                || !savedChest.AsSpan().SequenceEqual(insideChest))
                return "cut backup chest bytes";
            if (!backup.TryGetValue("Sign", out byte[]? savedSign) || !savedSign.AsSpan().SequenceEqual(signBytes))
                return "cut backup Sign bytes";

            OperationMetadata? metadata = new BackupService(paths).ReadOperationMetadata(cut.BackupPath);
            if (metadata == null || !metadata.Files.Contains("Sign", StringComparer.Ordinal))
                return "cut operation.json misses Sign";
            if (!metadata.Overwrite.Contains("Sign", StringComparer.Ordinal))
                return "cut operation.json should mark Sign overwrite";
            if (!metadata.Delete.Contains("0_0_0/40_5_40.chest", StringComparer.Ordinal))
                return "cut operation.json misses chest delete";
            if (!metadata.Create.Contains("0_0_0/1_0_1.chunk", StringComparer.Ordinal))
                return "cut operation.json misses air chunk create";

            // The Cut folder is usable without .bsbuild: copying its files back restores the
            // chunk/chest bytes and the pre-cut Sign.
            using TestWorld restoredFromCut = TestWorld.Create("cut-back");
            foreach (KeyValuePair<string, byte[]> pair in stagedExpected)
            {
                string source = Path.Combine(cutFolder, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                string destination = Path.Combine(restoredFromCut.Root, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination);
                if (!File.ReadAllBytes(destination).AsSpan().SequenceEqual(pair.Value))
                    return "cut copy back bytes " + pair.Key;
            }

            // Restore of the pre-phase-B backup returns chunks and chests, including Sign.
            RestoreResult restored = new RestoreService(paths).Restore(cut.BackupPath, new OperationOptions());
            if (restored.Status != "ok" || restored.Restored != 5 || restored.Deleted != 1)
                return "cut restore " + restored.Status + " " + restored.Restored + "/" + restored.Deleted;
            if (!SameSnapshot(before, SnapshotWorld(world.Root)))
                return "cut restore did not restore world";
            if (!File.ReadAllBytes(chestInside).AsSpan().SequenceEqual(insideChest))
                return "cut restore chest";

            List<JournalRecord> journal = Journal.ReadAll(paths);
            if (!journal.Exists(j => j.Type == "cut" && j.Status == "ok" && !string.IsNullOrEmpty(j.BackupPath)))
                return "cut journal record";
            if (HasTempFiles(world.Root) || HasTempFiles(data.Root))
                return "cut tmpwrite left";
        }
        finally
        {
            world.Dispose();
            data.Dispose();
        }

        return "ok";
    }

    static bool HasTempFiles(string root)
        => Directory.Exists(root)
           && Directory.EnumerateFiles(root, "*" + AtomicFile.TempSuffix, SearchOption.AllDirectories).Any();

    sealed class InlineProgress : IProgress<OperationProgress>
    {
        readonly Action<OperationProgress> handler;

        public InlineProgress(Action<OperationProgress> handler)
        {
            this.handler = handler;
        }

        public void Report(OperationProgress value) => handler(value);
    }
}
