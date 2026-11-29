using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ChunkBuilder;

public static partial class SelfTest
{
    static string CheckSign()
    {
        string roundtrip = CheckSignRoundTrip();
        if (roundtrip != "ok") return roundtrip;
        string span = CheckSignSpanAndOffset();
        if (span != "ok") return span;
        string corrupt = CheckSignCorruptGate();
        if (corrupt != "ok") return corrupt;
        string import = CheckSignBsBuildImport();
        if (import != "ok") return import;
        string cut = CheckSignCut();
        if (cut != "ok") return cut;
        return "ok";
    }

    static string CheckSignRoundTrip()
    {
        int[] counts = { 0, 1, 5, 17 };
        foreach (int n in counts)
        {
            var signs = new List<SignEntry>();
            for (int i = 0; i < n; i++)
            {
                string text = i == 0 ? "hello" : (i == 1 ? new string('Б', 80) : "t" + i + " символы");
                signs.Add(new SignEntry(i, -i * 2, 100 + i, text));
            }
            byte[] bytes = SignFile.Build(signs);
            SignReadResult read = SignFile.Verify(bytes);
            if (!read.CanRewrite || read.FirstDiff != null)
                return "sign roundtrip gate n=" + n + ": " + (read.Error ?? "diff");
            if (read.Signs.Count != n)
                return "sign roundtrip count n=" + n + " got=" + read.Signs.Count;
            for (int i = 0; i < n; i++)
            {
                if (read.Signs[i].X != signs[i].X || read.Signs[i].Y != signs[i].Y || read.Signs[i].Z != signs[i].Z
                    || !string.Equals(read.Signs[i].Text, signs[i].Text, StringComparison.Ordinal))
                    return "sign roundtrip entry n=" + n + " i=" + i;
            }
        }

        // Cyrillic text >127 bytes exercises 7-bit length.
        string big = string.Concat(Enumerable.Repeat("ПриветМир", 20)); // Cyrillic, multi-byte UTF8
        byte[] bigBytes = SignFile.Build(new[] { new SignEntry(1, 2, 3, big) });
        SignReadResult bigRead = SignFile.Verify(bigBytes);
        if (!bigRead.CanRewrite || bigRead.Signs.Count != 1 || bigRead.Signs[0].Text != big)
            return "sign cyrillic >127";
        int lenPos = FindTextLenPos(bigBytes, big);
        if (lenPos < 0) return "sign cyrillic len pos";
        // 7-bit encoded length should be >1 byte for UTF8 length of big
        int utf8Len = Encoding.UTF8.GetByteCount(big);
        if (utf8Len <= 127) return "sign cyrillic test not long enough " + utf8Len;
        if ((bigBytes[lenPos] & 0x80) == 0) return "sign 7-bit length marker missing";

        return "ok";
    }

    static int FindTextLenPos(byte[] data, string text)
    {
        byte[] needle = Encoding.UTF8.GetBytes(text);
        for (int i = 0; i <= data.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++) { if (data[i + j] != needle[j]) { match = false; break; } }
            if (match)
            {
                // walk back over 7-bit length bytes
                int p = i - 1;
                while (p > 0 && (data[p - 1] & 0x80) != 0) p--;
                return p;
            }
        }
        return -1;
    }

    static string CheckSignSpanAndOffset()
    {
        var signs = new List<SignEntry>
        {
            new SignEntry(-40, 5, -40, "inside-neg"),
            new SignEntry(-100, 5, -40, "outside-neg"),
            new SignEntry(10, 5, 20, "inside-pos"),
        };

        ChunkSpan span = new ChunkSpan(-2, 0, -2, -1, 0, -1);
        List<SignEntry> selected = signs.Where(s => SignFile.IsInsideSpan(s, span)).ToList();
        if (selected.Count != 1 || selected[0].Text != "inside-neg")
            return "sign span negative " + selected.Count;

        // Offset by 32*offset chunks: (+1,-1,+2) chunks => +32,-32,+64 blocks
        int offCx = 1, offCy = -1, offCz = 2;
        long shiftX = (long)offCx * ChunkFiles.Size;
        long shiftY = (long)offCy * ChunkFiles.Size;
        long shiftZ = (long)offCz * ChunkFiles.Size;
        SignEntry src = signs[2];
        SignEntry moved = new SignEntry((int)(src.X + shiftX), (int)(src.Y + shiftY), (int)(src.Z + shiftZ), src.Text);
        if (moved.X != 42 || moved.Y != -27 || moved.Z != 84)
            return "sign offset " + moved.X + "," + moved.Y + "," + moved.Z;

        return "ok";
    }

    static string CheckSignCorruptGate()
    {
        byte[] good = SignFile.Build(new[] { new SignEntry(1, 2, 3, "ok") });
        byte[] bad = (byte[])good.Clone();
        // Corrupt a marker byte inside V3_TYPE occurrence to break round-trip while keeping parse possible? 
        // Easier: corrupt header byte so rebuilt differs.
        bad[0] ^= 0xFF;
        SignReadResult read = SignFile.Verify(bad);
        if (read.CanRewrite)
            return "corrupt gate should fail";
        if (read.FirstDiff == null)
            return "corrupt gate missing diff";
        if (read.FirstDiff.Offset < 0)
            return "corrupt gate offset";
        if (string.IsNullOrEmpty(read.FirstDiff.WindowHex) || read.FirstDiff.WindowHex.Length > 128)
            return "corrupt gate windowHex";

        // Ensure CanRewrite=false means caller must not touch file; simulated by operation check.
        return "ok";
    }

    static string CheckSignBsBuildImport()
    {
        using TestWorld src = TestWorld.Create("signimpsrc");
        using TestWorld dst = TestWorld.Create("signimpdst");
        using TestWorld data = TestWorld.Create("signimpdata");

        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        var srcSigns = new List<SignEntry>
        {
            new SignEntry(10, 5, 20, "A"),
            new SignEntry(-40, 5, -40, "B"),
        };
        File.WriteAllBytes(SignFile.SignPath(src.Root), SignFile.Build(srcSigns));

        string made = WriteArchive(src, data, "signimp", new ChunkSpan(-2, 0, -2, 0, 0, 0), out string archive);
        if (made != "ok") return made;

        // v2 archive should contain signs.json
        Dictionary<string, byte[]> zip = ReadZip(archive);
        if (!zip.ContainsKey("signs.json"))
            return "sign import archive missing signs.json";
        if (!zip.TryGetValue("manifest.json", out byte[]? manifestBytes))
            return "sign import manifest missing";
        using (JsonDocument doc = JsonDocument.Parse(manifestBytes))
        {
            if (doc.RootElement.GetProperty("formatVersion").GetInt32() != 2)
                return "sign import manifest not v2";
            if (!doc.RootElement.GetProperty("counts").GetProperty("hasSigns").GetBoolean())
                return "sign import hasSigns false";
        }

        BsBuildReadResult read = BsBuildReader.Read(archive);
        if (!read.Ok) return "sign import read: " + string.Join("; ", read.Errors);

        // No Sign in target: import from signs.json with offset
        OperationPlan plan = BsBuildImporter.BuildPlan(dst.Root, read.Archive!, 1, 0, 0);
        if (plan.Errors.Count > 0) return "sign import plan: " + string.Join("; ", plan.Errors);
        OperationResult result = new OperationRunner(new DataPaths(data.Root)).Run(plan, new OperationOptions());
        if (result.Status != "ok") return "sign import result " + result.Status + ": " + string.Join("; ", result.Errors);

        string dstSign = SignFile.SignPath(dst.Root);
        if (!File.Exists(dstSign)) return "sign import no sign created";
        SignReadResult dstRead = SignFile.ReadFile(dstSign);
        if (!dstRead.CanRewrite) return "sign import dst gate fail";
        if (dstRead.Signs.Count != 2) return "sign import count " + dstRead.Signs.Count;
        if (!dstRead.Signs.Any(s => s.X == 42 && s.Y == 5 && s.Z == 20 && s.Text == "A"))
            return "sign import offset A";
        if (!dstRead.Signs.Any(s => s.X == -8 && s.Y == 5 && s.Z == -40 && s.Text == "B"))
            return "sign import offset B";

        // Collision: existing coord different text -> skip, no overwrite
        var src2Signs = new List<SignEntry> { new SignEntry(10, 5, 20, "CHANGED") };
        using TestWorld src2 = TestWorld.Create("signimpsrc2");
        ChunkFiles.WriteFilled(src2.Root, 0, 0, 0, 8, 3);
        File.WriteAllBytes(SignFile.SignPath(src2.Root), SignFile.Build(src2Signs));
        string made2 = WriteArchive(src2, data, "signimp2", SmallSpan(), out string archive2);
        if (made2 != "ok") return made2;
        BsBuildReadResult read2 = BsBuildReader.Read(archive2);
        OperationPlan plan2 = BsBuildImporter.BuildPlan(dst.Root, read2.Archive!, 1, 0, 0);
        OperationResult res2 = new OperationRunner(new DataPaths(data.Root)).Run(plan2, new OperationOptions());
        if (res2.Status != "ok") return "sign import collision status " + res2.Status;
        SignReadResult after = SignFile.ReadFile(dstSign);
        if (after.Signs.Any(s => s.X == 42 && s.Y == 5 && s.Z == 20 && s.Text == "CHANGED"))
            return "sign collision overwrote";

        // Target Sign gate fail => no changes
        byte[] badSign = MutateBad(SignFile.Build(after.Signs));
        File.WriteAllBytes(dstSign, badSign);
        SignReadResult badRead = SignFile.Verify(badSign);
        if (badRead.CanRewrite || badRead.FirstDiff == null || badRead.FirstDiff.Offset < 0
            || badRead.FirstDiff.WindowHex.Length == 0 || badRead.FirstDiff.WindowHex.Length > 128)
            return "sign verify gate fail report";
        OperationPlan plan3 = BsBuildImporter.BuildPlan(dst.Root, read2.Archive!, 0, 0, 0);
        bool hasSignWrite = plan3.Files.Any(f => f.RelativePath == "Sign" && f.Action != PlanAction.Skip);
        if (hasSignWrite)
            return "sign gate fail should not plan write";
        if (!plan3.Warnings.Any(w => w.Contains("gate")))
            return "sign gate fail warning missing";

        return "ok";
    }

    static byte[] MutateBad(byte[] good)
    {
        byte[] bad = (byte[])good.Clone();
        bad[0] ^= 0xFF;
        return bad;
    }

    static string CheckSignCut()
    {
        using TestWorld world = TestWorld.Create("signcut");
        using TestWorld data = TestWorld.Create("signcutdata");

        ChunkFiles.WriteFilled(world.Root, 0, 0, 0, 8, 3);
        ChunkFiles.WriteFilled(world.Root, 1, 0, 0, 8, 3);
        var signs = new List<SignEntry>
        {
            new SignEntry(10, 5, 20, "inside"),   // chunk 0,0,0
            new SignEntry(40, 5, 20, "inside2"),  // chunk 1,0,0
            new SignEntry(100, 5, 20, "outside"), // chunk 3,0,0
        };
        File.WriteAllBytes(SignFile.SignPath(world.Root), SignFile.Build(signs));

        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string err)) return err;
        if (!HudPoint.TryParse("63, 63, 31", out HudPoint to, out err)) return err;
        ChunkSpan span = ChunkSpan.Between(from, to);
        string archive = Path.Combine(data.Root, "cut.bsbuild");

        CutResult cut = CutOperation.Run(world.Root, span, archive, 1, new DataPaths(data.Root), new OperationOptions());
        if (!cut.Ok) return "sign cut failed: " + string.Join("; ", cut.Errors);

        SignReadResult after = SignFile.ReadFile(SignFile.SignPath(world.Root));
        if (!after.CanRewrite) return "sign cut gate after";
        if (after.Signs.Count != 1 || after.Signs[0].Text != "outside")
            return "sign cut kept wrong signs " + after.Signs.Count;

        // Gate fail: Sign must not be touched, file in backup.
        using TestWorld world2 = TestWorld.Create("signcutbad");
        using TestWorld data2 = TestWorld.Create("signcutbaddata");
        ChunkFiles.WriteFilled(world2.Root, 0, 0, 0, 8, 3);
        byte[] badSign = MutateBad(SignFile.Build(signs));
        File.WriteAllBytes(SignFile.SignPath(world2.Root), badSign);
        CutResult cut2 = CutOperation.Run(world2.Root, span, Path.Combine(data2.Root, "cut2.bsbuild"), 1, new DataPaths(data2.Root), new OperationOptions());
        if (!cut2.Ok) return "sign cut bad gate failed: " + string.Join("; ", cut2.Errors);
        byte[] afterBad = File.ReadAllBytes(SignFile.SignPath(world2.Root));
        if (!afterBad.AsSpan().SequenceEqual(badSign))
            return "sign cut bad gate modified sign";
        if (cut2.Plan?.Replace?.Files.Any(f => f.RelativePath == "Sign" && f.Action != PlanAction.Skip) == true)
            return "sign cut bad gate planned write";
        // backup must include Sign
        Dictionary<string, byte[]> backup = ReadZip(Path.Combine(cut2.BackupPath!, "snapshot.zip"));
        if (!backup.ContainsKey("Sign"))
            return "sign cut bad gate backup missing Sign";

        return "ok";
    }
}
