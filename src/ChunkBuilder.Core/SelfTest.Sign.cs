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
        string invariants = CheckSignInvariants();
        if (invariants != "ok") return invariants;
        string span = CheckSignSpanAndOffset();
        if (span != "ok") return span;
        string corrupt = CheckSignCorruptGate();
        if (corrupt != "ok") return corrupt;
        string strategyA = CheckSignStrategyA();
        if (strategyA != "ok") return strategyA;
        string service = CheckSignServiceContracts();
        if (service != "ok") return service;
        string import = CheckSignBsBuildImport();
        if (import != "ok") return import;
        string cut = CheckSignCut();
        if (cut != "ok") return cut;
        return "ok";
    }

    static string CheckSignRoundTrip()
    {
        int[] counts = { 0, 1, 4, 5, 17, 256 };
        foreach (int n in counts)
        {
            var signs = new List<SignEntry>();
            for (int i = 0; i < n; i++)
            {
                string text = i == 0 ? "hello" : (i == 1 ? new string('Б', 80) : "t" + i + " символы");
                signs.Add(new SignEntry(i, -i * 2, 100 + i, text));
            }
            byte[] bytes = SignFile.Build(signs);
            string inv = AssertSignInvariants(bytes, signs, "rt n=" + n);
            if (inv != "ok") return inv;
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
        var bigList = new List<SignEntry> { new SignEntry(1, 2, 3, big) };
        byte[] bigBytes = SignFile.Build(bigList);
        string bigInv = AssertSignInvariants(bigBytes, bigList, "cyrillic");
        if (bigInv != "ok") return bigInv;
        SignReadResult bigRead = SignFile.Verify(bigBytes);
        if (!bigRead.CanRewrite || bigRead.Signs.Count != 1 || bigRead.Signs[0].Text != big)
            return "sign cyrillic >127";
        int lenPos = FindTextLenPos(bigBytes, big);
        if (lenPos < 0) return "sign cyrillic len pos";
        int utf8Len = Encoding.UTF8.GetByteCount(big);
        if (utf8Len <= 127) return "sign cyrillic test not long enough " + utf8Len;
        if ((bigBytes[lenPos] & 0x80) == 0) return "sign 7-bit length marker missing";

        // Empty text and negative coordinates.
        var edge = new List<SignEntry> { new SignEntry(-40, -5, -64, "") };
        byte[] edgeBytes = SignFile.Build(edge);
        string edgeInv = AssertSignInvariants(edgeBytes, edge, "edge");
        if (edgeInv != "ok") return edgeInv;
        SignReadResult edgeRead = SignFile.Verify(edgeBytes);
        if (!edgeRead.CanRewrite || edgeRead.Signs[0].Text != "" || edgeRead.Signs[0].X != -40)
            return "sign edge";

        return "ok";
    }

    static string CheckSignInvariants()
    {
        // Exact empty-world shape from spec: n=0, capacity=4, rem=4 -> 0D 04, ends with 0B.
        byte[] empty = SignFile.Build(Array.Empty<SignEntry>());
        if (empty.Length != 415) return "sign empty size " + empty.Length;
        if (empty[^1] != 0x0B) return "sign empty end";
        if (BitConverter.ToInt32(empty, 287) != 0) return "sign empty _size";
        if (BitConverter.ToInt32(empty, 291) != 2) return "sign empty _version";
        if (BitConverter.ToInt32(empty, 305) != 4) return "sign empty capacity";
        if (empty[333] != 0x0D || empty[334] != 0x04) return "sign empty null padding";
        SignReadResult emptyRead = SignFile.Verify(empty);
        if (!emptyRead.CanRewrite || emptyRead.Signs.Count != 0) return "sign empty gate";

        // Capacity transitions and null-fill branches.
        foreach (int n in new[] { 0, 1, 4, 5, 255, 256 })
        {
            var signs = new List<SignEntry>();
            for (int i = 0; i < n; i++) signs.Add(new SignEntry(i, 0, 0, "s" + i));
            byte[] bytes = SignFile.Build(signs);
            string inv = AssertSignInvariants(bytes, signs, "inv n=" + n);
            if (inv != "ok") return inv;
        }
        return "ok";
    }

    static string AssertSignInvariants(byte[] bytes, List<SignEntry> signs, string ctx)
    {
        int n = signs.Count;
        int capacity = 4;
        while (capacity < n) capacity <<= 1;
        int rem = capacity - n;
        int expectedSize = 413 + 155 * n;
        if (rem > 0) expectedSize += rem <= 255 ? 2 : 5;
        foreach (SignEntry s in signs)
        {
            int utf8Len = Encoding.UTF8.GetByteCount(s.Text ?? "");
            expectedSize += VarIntLen(utf8Len) + utf8Len;
        }
        if (bytes.Length != expectedSize) return "sign size " + ctx + " got=" + bytes.Length + " expected=" + expectedSize;
        if (bytes[^1] != 0x0B) return "sign end " + ctx;
        if (BitConverter.ToInt32(bytes, 287) != n) return "sign _size " + ctx;
        if (BitConverter.ToInt32(bytes, 291) != n + 2) return "sign _version " + ctx;
        if (BitConverter.ToInt32(bytes, 305) != capacity) return "sign capacity " + ctx;

        // References: n * (0x09 + int32 id), ids 10 + i*3.
        int pos = 333;
        for (int i = 0; i < n; i++)
        {
            if (bytes[pos] != 0x09) return "sign ref tag " + ctx;
            int id = BitConverter.ToInt32(bytes, pos + 1);
            if (id != 10 + i * 3) return "sign ref id " + ctx + " i=" + i;
            pos += 5;
        }
        if (rem > 0)
        {
            if (rem <= 255)
            {
                if (bytes[pos] != 0x0D || bytes[pos + 1] != (byte)rem) return "sign null 0D " + ctx;
                pos += 2;
            }
            else
            {
                if (bytes[pos] != 0x0E || BitConverter.ToInt32(bytes, pos + 1) != rem) return "sign null 0E " + ctx;
                pos += 5;
            }
        }
        // pos should point at LIB2
        byte[] lib2 = Convert.FromHexString(
            "0c0500000049426c6f636b73746572732e4d6174684c69622c2056657273696f6e3d" +
            "312e302e302e302c2043756c747572653d6e65757472616c2c205075626c69" +
            "634b6579546f6b656e3d6e756c6c");
        if (pos + lib2.Length > bytes.Length) return "sign lib2 bounds " + ctx;
        for (int i = 0; i < lib2.Length; i++) if (bytes[pos + i] != lib2[i]) return "sign lib2 " + ctx;

        SignReadResult read = SignFile.Verify(bytes);
        if (!read.CanRewrite) return "sign gate " + ctx + ": " + (read.Error ?? "diff");
        return "ok";
    }

    static int VarIntLen(int value)
    {
        int len = 1;
        while (value >= 128) { len++; value >>= 7; }
        return len;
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

        // _size mismatch must fail gate.
        byte[] sizeBad = (byte[])good.Clone();
        int size = BitConverter.ToInt32(sizeBad, 287);
        byte[] sizeBytes = BitConverter.GetBytes(size + 1);
        Buffer.BlockCopy(sizeBytes, 0, sizeBad, 287, 4);
        SignReadResult sizeRead = SignFile.Verify(sizeBad);
        if (sizeRead.CanRewrite) return "sign size mismatch should fail";
        if (sizeRead.FirstDiff == null || sizeRead.FirstDiff.Offset != 287) return "sign size mismatch diff";

        // Duplicate coords must fail gate.
        byte[] dup = SignFile.Build(new[] { new SignEntry(1, 2, 3, "a"), new SignEntry(1, 2, 3, "b") });
        SignReadResult dupRead = SignFile.Verify(dup);
        // Builder allows this bytes shape; Verify must reject it as unsafe.
        if (dupRead.CanRewrite) return "sign duplicate coords should fail gate";
        if (dupRead.FirstDiff == null || string.IsNullOrEmpty(dupRead.FirstDiff.WindowHex) || dupRead.FirstDiff.WindowHex.Length > 128)
            return "sign duplicate coords diff";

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

    static string CheckSignStrategyA()
    {
        var signs = new List<SignEntry>
        {
            new SignEntry(10, 20, 30, "hello"),
            new SignEntry(-1, -2, -3, "Привет"),
        };
        byte[] data = SignFile.Build(signs);
        if (!SignFile.TryReplaceText(data, 10, 20, 30, "world", out byte[]? replaced, out string? err) || replaced == null)
            return "sign A replace: " + (err ?? "null");
        SignReadResult read = SignFile.Verify(replaced);
        if (!read.CanRewrite) return "sign A gate: " + (read.Error ?? "diff");
        SignEntry? e = read.Signs.FirstOrDefault(s => s.X == 10 && s.Y == 20 && s.Z == 30);
        if (e == null || e.Value.Text != "world") return "sign A text";
        // Other entry untouched
        SignEntry? other = read.Signs.FirstOrDefault(s => s.X == -1 && s.Y == -2 && s.Z == -3);
        if (other == null || other.Value.Text != "Привет") return "sign A other";

        // Same-length UTF-8 replacement should be minimal diff (strategy C shape) - at least gate pass.
        byte[] sameLenSrc = SignFile.Build(new[] { new SignEntry(1, 2, 3, "abcd") });
        if (!SignFile.TryReplaceText(sameLenSrc, 1, 2, 3, "wxyz", out byte[]? sameLen, out _) || sameLen == null)
            return "sign C replace";
        if (!SignFile.Verify(sameLen).CanRewrite) return "sign C gate";
        if (sameLen.Length != sameLenSrc.Length) return "sign C length changed";

        if (SignFile.TryReplaceText(data, 9, 9, 9, "x", out _, out string? missingErr) || missingErr == null)
            return "sign A missing should fail";

        // Ambiguous coords should be refused.
        byte[] dup = SignFile.Build(new[] { new SignEntry(5, 5, 5, "a"), new SignEntry(5, 5, 5, "b") });
        if (SignFile.TryReplaceText(dup, 5, 5, 5, "x", out _, out string? dupErr) || dupErr == null)
            return "sign A ambiguous should fail";
        return "ok";
    }

    static string CheckSignServiceContracts()
    {
        using TestWorld world = TestWorld.Create("signsvc");
        using TestWorld data = TestWorld.Create("signsvcdata");
        var paths = new DataPaths(data.Root);

        // Add creates file when absent
        SignEditPlan add = SignService.BuildAdd(world.Root, 10, 20, 30, "hello");
        if (!add.Ok || add.Operation == null) return "sign svc add plan: " + add.Error;
        SignEditResult addRes = SignService.RunEdit(add, paths, new OperationOptions());
        if (!addRes.Ok) return "sign svc add run: " + addRes.Error;
        SignReadResult afterAdd = SignFile.ReadFile(SignFile.SignPath(world.Root));
        if (!afterAdd.CanRewrite || afterAdd.Signs.Count != 1) return "sign svc add gate";

        // SetText uses splice/rebuild but only touches Sign
        SignEditPlan set = SignService.BuildSetText(world.Root, 10, 20, 30, "world");
        if (!set.Ok) return "sign svc set plan: " + set.Error;
        SignEditResult setRes = SignService.RunEdit(set, paths, new OperationOptions());
        if (!setRes.Ok) return "sign svc set run: " + setRes.Error;
        SignReadResult afterSet = SignFile.ReadFile(SignFile.SignPath(world.Root));
        if (afterSet.Signs.Single().Text != "world") return "sign svc set text";

        // Duplicate add refused
        SignEditPlan dup = SignService.BuildAdd(world.Root, 10, 20, 30, "dup");
        if (dup.Ok) return "sign svc dup should fail";

        // Move
        SignEditPlan move = SignService.BuildMove(world.Root, 10, 20, 30, 11, 21, 31);
        if (!move.Ok || !SignService.RunEdit(move, paths, new OperationOptions()).Ok) return "sign svc move";
        SignReadResult afterMove = SignFile.ReadFile(SignFile.SignPath(world.Root));
        if (!afterMove.Signs.Any(s => s.X == 11 && s.Y == 21 && s.Z == 31 && s.Text == "world")) return "sign svc move missing";

        // Remove
        SignEditPlan rem = SignService.BuildRemove(world.Root, 11, 21, 31);
        if (!rem.Ok || !SignService.RunEdit(rem, paths, new OperationOptions()).Ok) return "sign svc remove";
        SignReadResult afterRem = SignFile.ReadFile(SignFile.SignPath(world.Root));
        if (afterRem.Signs.Count != 0) return "sign svc remove count";

        // Gate fail => no write/raw-copy
        File.WriteAllBytes(SignFile.SignPath(world.Root), SignFile.Build(new[] { new SignEntry(1, 2, 3, "ok") }));
        byte[] bad = MutateBad(File.ReadAllBytes(SignFile.SignPath(world.Root)));
        File.WriteAllBytes(SignFile.SignPath(world.Root), bad);
        SignEditPlan badPlan = SignService.BuildSetText(world.Root, 1, 2, 3, "new");
        if (!badPlan.Ok || !badPlan.RawCopy) return "sign svc bad gate should rawcopy";
        if (badPlan.FirstDiff == null || badPlan.FirstDiff.WindowHex.Length > 128) return "sign svc bad gate diff";
        SignEditResult badRun = SignService.RunEdit(badPlan, paths, new OperationOptions());
        if (!badRun.Ok) return "sign svc bad gate run";
        if (!File.ReadAllBytes(SignFile.SignPath(world.Root)).AsSpan().SequenceEqual(bad)) return "sign svc bad gate modified";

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
        byte[] goodSign = SignFile.Build(signs);
        File.WriteAllBytes(SignFile.SignPath(world.Root), goodSign);

        if (!HudPoint.TryParse("0, 0, 0", out HudPoint from, out string err)) return err;
        if (!HudPoint.TryParse("63, 63, 31", out HudPoint to, out err)) return err;
        ChunkSpan span = ChunkSpan.Between(from, to);
        string archive = Path.Combine(data.Root, "cut.bsbuild");

        CutResult cut = CutOperation.Run(world.Root, span, archive, 1, new DataPaths(data.Root), new OperationOptions());
        if (!cut.Ok) return "sign cut failed: " + string.Join("; ", cut.Errors);
        string signCutFile = Path.Combine(archive, WorldPaths.WorldName(world.Root), "Sign");
        if (!File.Exists(signCutFile) || !File.ReadAllBytes(signCutFile).AsSpan().SequenceEqual(goodSign))
            return "sign cut folder lost original Sign";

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
        string archive2 = Path.Combine(data2.Root, "cut2.bsbuild");
        CutResult cut2 = CutOperation.Run(world2.Root, span, archive2, 1, new DataPaths(data2.Root), new OperationOptions());
        if (!cut2.Ok) return "sign cut bad gate failed: " + string.Join("; ", cut2.Errors);
        string badSignCutFile = Path.Combine(archive2, WorldPaths.WorldName(world2.Root), "Sign");
        if (!File.Exists(badSignCutFile) || !File.ReadAllBytes(badSignCutFile).AsSpan().SequenceEqual(badSign))
            return "sign cut bad gate rewritten Sign in Cut";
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
