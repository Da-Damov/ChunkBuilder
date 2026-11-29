using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ChunkBuilder;

public static partial class SelfTest
{
    static string CheckChest()
    {
        string roundtrip = CheckChestRoundTrip();
        if (roundtrip != "ok") return roundtrip;
        string nameLimit = CheckChestNameLimit();
        if (nameLimit != "ok") return nameLimit;
        string path = CheckChestPathAndList();
        if (path != "ok") return path;
        string presets = CheckChestPresets();
        if (presets != "ok") return presets;
        string safe = CheckChestEditSafety();
        if (safe != "ok") return safe;
        return "ok";
    }

    static string CheckChestRoundTrip()
    {
        foreach (int n in new[] { 0, 1, 30 })
        {
            var items = new List<ChestItem>();
            for (int i = 0; i < n; i++)
            {
                string name = i == 0 ? "stick" : (i == 1 ? "ПриветМир" : "item" + i.ToString(CultureInfo.InvariantCulture));
                items.Add(new ChestItem(name, (byte)(i % 13), (uint)(i * 7)));
            }

            byte[] bytes = ChestFile.Build(items);
            ChestReadResult read = ChestFile.Verify(bytes);
            if (!read.CanRewrite || read.FirstDiff != null || read.Error != null)
                return "chest gate n=" + n + ": " + (read.Error ?? "diff");
            if (read.Items.Count != n)
                return "chest count n=" + n + " got=" + read.Items.Count.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < n; i++)
            {
                ChestItem a = items[i], b = read.Items[i];
                if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal) || a.Data != b.Data || a.Count != b.Count)
                    return "chest item n=" + n + " i=" + i.ToString(CultureInfo.InvariantCulture);
            }

            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, 4)) != (uint)n)
                return "chest header n=" + n;
            int expectedSize = 4 + items.Sum(i => 6 + Encoding.UTF8.GetByteCount(i.Name));
            if (bytes.Length != expectedSize)
                return "chest size n=" + n + " got=" + bytes.Length.ToString(CultureInfo.InvariantCulture);
        }

        // Boundary: 255 bytes of UTF-8 is valid (127*2 + 1), 256 is an error (no truncation).
        string maxName = new string('ф', 127) + "a";
        if (Encoding.UTF8.GetByteCount(maxName) != ChestFile.MaxNameBytes)
            return "chest boundary name bytes";
        byte[] max = ChestFile.Build(new[] { new ChestItem(maxName, 3, 9) });
        ChestReadResult maxRead = ChestFile.Verify(max);
        if (!maxRead.CanRewrite || maxRead.Items.Count != 1 || maxRead.Items[0].Name != maxName)
            return "chest multibyte boundary";
        return "ok";
    }

    static string CheckChestNameLimit()
    {
        bool threw = false;
        try
        {
            ChestFile.Build(new[] { new ChestItem(new string('a', 256), 1, 1) });
        }
        catch (ChestFormatException ex)
        {
            threw = ex.Message.Contains("255", StringComparison.Ordinal);
        }
        if (!threw)
            return "chest 256-byte name accepted";

        using TestWorld world = TestWorld.Create("chestnamelimit");
        ChestEditPlan plan = ChestService.BuildEdit(world.Root, new HudPoint(40, 5, 40), ChestEditKind.Create,
            0, new ChestItem(new string('a', 256), 1, 1));
        if (plan.Ok || plan.Error == null || !plan.Error.Contains("255", StringComparison.Ordinal))
            return "chest 256-byte plan accepted";
        if (File.Exists(plan.FullPath))
            return "chest 256-byte plan wrote file";

        byte[] broken = { 1, 0, 0, 0, 255, (byte)'a' }; // nameLen 255, truncated name
        ChestReadResult read = ChestFile.Verify(broken);
        if (read.CanRewrite || read.FirstDiff == null || read.FirstDiff.Offset < 0
            || read.FirstDiff.WindowHex.Length > 128)
            return "chest broken parse gate";
        return "ok";
    }

    static string CheckChestPathAndList()
    {
        using TestWorld world = TestWorld.Create("chestpath");
        using TestWorld data = TestWorld.Create("chestpathdata");

        if (!HudPoint.TryParse("(-40, 5, -40)", out HudPoint hud, out string error))
            return error;
        (int gx, int gy, int gz) = ChestService.ToGlobal(hud);
        if (gx != -40 || gy != -40 || gz != 5)
            return "chest HUD axis swap " + gx + "/" + gy + "/" + gz;
        string expected = Path.Combine(world.Root, "-1_-1_0", "-40_-40_5.chest");
        if (!string.Equals(ChestFile.ChestPath(world.Root, gx, gy, gz), expected, StringComparison.Ordinal))
            return "chest negative path " + ChestFile.ChestPath(world.Root, gx, gy, gz);

        ChestEditPlan create = ChestService.BuildEdit(world.Root, hud, ChestEditKind.Create,
            0, new ChestItem("stick", 1, 64));
        if (!create.Ok)
            return "chest create plan: " + create.Error;
        ChestEditResult made = ChestService.RunEdit(create, new DataPaths(data.Root), new OperationOptions());
        if (!made.Ok || !File.Exists(expected))
            return "chest create run: " + made.Error;
        if (!ChestFile.Verify(File.ReadAllBytes(expected)).CanRewrite)
            return "chest created gate";

        List<ChestInfo> all = ChestService.ListChests(world.Root);
        if (all.Count != 1 || all[0].GlobalX != -40 || all[0].GlobalY != -40 || all[0].GlobalZ != 5
            || all[0].ItemCount != 1 || !all[0].Valid
            || !string.Equals(all[0].FilePath, "-1_-1_0/-40_-40_5.chest", StringComparison.Ordinal))
            return "chest list " + all.Count;

        var span = new ChunkSpan(-2, -2, 0, -2, -2, 0);
        if (ChestService.ListChests(world.Root, span).Count != 1)
            return "chest list span inside";
        if (ChestService.ListChests(world.Root, new ChunkSpan(0, 0, 0, 1, 0, 1)).Count != 0)
            return "chest list span outside";

        ChestDetail detail = ChestService.ShowChest(world.Root, hud);
        if (!detail.Valid || detail.Items.Count != 1 || detail.Items[0].Name != "stick" || detail.Items[0].Count != 64)
            return "chest show";
        if (!detail.Warnings.Any(w => w.Contains("без чанка", StringComparison.Ordinal)))
            return "chest show no-chunk warning";
        if (ChestService.WithoutChunk(world.Root).Count != 1)
            return "chest without chunk";

        // HUD (40,5,5) -> global (40,5,5), chunk (1,0,0), region (0,0,0).
        string positive = Path.Combine(world.Root, "0_0_0", "40_5_5.chest");
        if (!string.Equals(ChestFile.ChestPath(world.Root, 40, 5, 5), positive, StringComparison.Ordinal))
            return "chest positive path";
        return "ok";
    }

    static string CheckChestPresets()
    {
        BlockPreset? chest = BlockPresets.Find("chest");
        BlockPreset? spawner = BlockPresets.Find("spawner");
        BlockPreset? air = BlockPresets.Find("air");
        BlockPreset? sign = BlockPresets.Find("sign");
        if (chest == null || spawner == null || air == null || sign == null)
            return "chest presets missing";
        if (chest.Id != 72 || chest.Data != 128 || chest.DataMeaning != "fixed")
            return "chest preset 72/128";
        if (spawner.Id != 79 || spawner.DataMeaning != "mob" || spawner.Data > 255)
            return "spawner preset 79/mob";
        if (air.Id != 1 || air.DataMeaning != "light" || air.Data < 0 || air.Data > 12)
            return "air preset 1/light";
        if (sign.Id != 150 || sign.Data != 0)
            return "sign preset 150/0";
        foreach (BlockPreset preset in BlockPresets.All)
        {
            if (preset.Hint.Length == 0 || preset.Warnings.Count == 0)
                return "preset data empty " + preset.Key;
        }
        if (BlockPresets.WarningsFor(72, 128).Count != 1
            || BlockPresets.WarningsFor(79, 0).Count != 1
            || BlockPresets.WarningsFor(1, 1).Count != 1)
            return "preset warnings separate";

        if (BlockAdvisories.All.Count != 4)
            return "advisory count";
        if (!BlockAdvisories.All[0].Contains(39) || BlockAdvisories.All[0].Ids.Count != 5)
            return "advisory UNDERWATER";
        if (!BlockAdvisories.All[1].Contains(204) || BlockAdvisories.All[1].Ids.Count != 9)
            return "advisory DOUBLE";
        if (!BlockAdvisories.All[2].Contains(240) || BlockAdvisories.All[2].Ids.Count != 4)
            return "advisory MUSIC";
        if (!BlockAdvisories.All[3].Contains(9) || BlockAdvisories.All[3].Ids.Count != 2)
            return "advisory GRAVITY";
        if (!BlockAdvisories.WarningsFor(238).Exists(w => w.Contains("MUSIC", StringComparison.Ordinal)))
            return "advisory MUSIC warning";
        if (BlockAdvisories.WarningsFor(72).Count != 0)
            return "advisory leaked into chest preset";
        return "ok";
    }

    static string CheckChestEditSafety()
    {
        using TestWorld world = TestWorld.Create("chestedit");
        using TestWorld data = TestWorld.Create("chesteditdata");
        var paths = new DataPaths(data.Root);

        // HUD (40,5,40) -> global (40,40,5) -> chunk (1,1,0) -> region (0,0,0).
        HudPoint hud = new(40, 5, 40);
        string chunk = world.ChunkPath(1, 1, 0);
        ChunkFiles.WriteFilled(world.Root, 1, 1, 0, 8, 3);
        byte[] chunkBefore = File.ReadAllBytes(chunk);

        ChestEditPlan create = ChestService.BuildEdit(world.Root, hud, ChestEditKind.Create,
            0, new ChestItem("stick", 1, 8));
        if (!create.Ok || create.Warnings.Exists(w => w.Contains("без чанка", StringComparison.Ordinal)))
            return "chest edit create plan/warning";
        if (!ChestService.RunEdit(create, paths, new OperationOptions()).Ok)
            return "chest edit create run";
        string chest = ChestFile.ChestPath(world.Root, 40, 40, 5);
        byte[] first = File.ReadAllBytes(chest);
        if (!ChestFile.Verify(first).CanRewrite)
            return "chest edit created gate";

        ChestEditPlan add = ChestService.BuildEdit(world.Root, hud, ChestEditKind.Add,
            0, new ChestItem("stone", 8, 32));
        if (!add.Ok)
            return "chest edit add plan: " + add.Error;
        ChestEditResult added = ChestService.RunEdit(add, paths, new OperationOptions());
        if (!added.Ok)
            return "chest edit add run";
        if (ChestFile.Verify(File.ReadAllBytes(chest)).Items.Count != 2)
            return "chest edit add count";

        string backup = Path.Combine(added.BackupPath, "snapshot.zip");
        if (string.IsNullOrEmpty(added.BackupPath) || !File.Exists(backup))
            return "chest edit add backup missing";
        using (var archive = System.IO.Compression.ZipFile.OpenRead(backup))
        {
            if (!archive.Entries.Any(e => e.FullName == "0_0_0/40_40_5.chest"))
                return "chest edit backup misses chest";
        }

        ChestEditPlan set = ChestService.BuildEdit(world.Root, hud, ChestEditKind.Set,
            0, new ChestItem("stick", 1, 99));
        if (!set.Ok || !ChestService.RunEdit(set, paths, new OperationOptions()).Ok)
            return "chest edit set";
        ChestReadResult afterSet = ChestFile.Verify(File.ReadAllBytes(chest));
        if (!afterSet.CanRewrite || afterSet.Items[0].Count != 99)
            return "chest edit set count";

        ChestEditPlan remove = ChestService.BuildEdit(world.Root, hud, ChestEditKind.Remove, 1);
        if (!remove.Ok || !ChestService.RunEdit(remove, paths, new OperationOptions()).Ok)
            return "chest edit remove";
        if (ChestFile.Verify(File.ReadAllBytes(chest)).Items.Count != 1)
            return "chest edit remove count";

        if (!File.ReadAllBytes(chunk).AsSpan().SequenceEqual(chunkBefore))
            return "chest edit changed chunk";

        // Gate failure: no rewrite, raw-copy warning, verify reports offset + window.
        byte[] bad = (byte[])first.Clone();
        bad[0] ^= 0xFF;
        File.WriteAllBytes(chest, bad);
        ChestEditPlan refused = ChestService.BuildEdit(world.Root, hud, ChestEditKind.Set,
            0, new ChestItem("stick", 1, 7));
        if (!refused.Ok || !refused.RawCopy || !refused.Warnings.Exists(w => w.Contains("raw-copy", StringComparison.Ordinal)))
            return "chest gate fail plan";
        if (!ChestService.RunEdit(refused, paths, new OperationOptions()).Ok)
            return "chest gate fail run";
        if (!File.ReadAllBytes(chest).AsSpan().SequenceEqual(bad))
            return "chest gate fail modified file";

        ChestVerifyResult verify = ChestService.Verify(world.Root);
        if (verify.Ok || verify.Files != 1 || verify.Failed.Count != 1)
            return "chest verify gate fail " + verify.Files + "/" + verify.Failed.Count;
        ChestVerifyFailure failure = verify.Failed[0];
        if (failure.Offset < 0 || failure.WindowHex.Length == 0 || failure.WindowHex.Length > 128
            || failure.File != "0_0_0/40_40_5.chest")
            return "chest verify failure report";
        if (ChestService.ListChests(world.Root).Any(c => c.Valid))
            return "chest gate fail marked valid";
        if (!File.ReadAllBytes(chunk).AsSpan().SequenceEqual(chunkBefore))
            return "chest gate fail changed chunk";

        // Chest without a chunk: warning only, no format failure caused by the check itself.
        string orphan = ChestFile.ChestPath(world.Root, 200, 5, 40);
        Directory.CreateDirectory(Path.GetDirectoryName(orphan)!);
        File.WriteAllBytes(orphan, ChestFile.Build(new[] { new ChestItem("stick", 1, 1) }));
        ChestVerifyResult withOrphan = ChestService.Verify(world.Root);
        if (!withOrphan.Warnings.Any(w => w.Contains("без чанка", StringComparison.Ordinal)))
            return "chest verify orphan warning";
        if (ChestService.WithoutChunk(world.Root).Count != 1)
            return "chest orphan list";
        return "ok";
    }

}
