using System.Text;

namespace ChunkBuilder;

public readonly record struct SignEntry(int X, int Y, int Z, string Text);

public sealed record SignDiff(int Offset, int Expected, int Actual, string WindowHex)
{
    public bool HasDiff => Offset >= 0;
}

public sealed record SignReadResult(List<SignEntry> Signs, bool CanRewrite, SignDiff? FirstDiff, string? Error);

/// <summary>
/// Binary Sign file parser/builder. Constants and layout are frozen by .opencode/skill/sign-format/SKILL.md.
/// Coordinates are world X,Y,Z (not HUD). Gate: Build(Parse(file)) == file byte-for-byte.
/// </summary>
public static class SignFile
{
    static readonly byte[] S_HEADER = Convert.FromHexString("0001000000ffffffff0100000000000000");
    static readonly byte[] S_LIB1 = Convert.FromHexString(
        "0c0200000046417373656d626c792d4353686172702c2056657273696f6e3d" +
        "302e302e302e302c2043756c747572653d6e65757472616c2c205075626c69" +
        "634b6579546f6b656e3d6e756c6c");
    static readonly byte[] S_LIST = Convert.FromHexString(
        "0401000000" +
        "7f53797374656d2e436f6c6c656374696f6e732e47656e657269632e4c6973" +
        "7460315b5b5369676e4e616d65732b5369676e446174612c20417373656d62" +
        "6c792d4353686172702c2056657273696f6e3d302e302e302e302c2043756c" +
        "747572653d6e65757472616c2c205075626c69634b6579546f6b656e3d6e75" +
        "6c6c5d5d" +
        "03000000065f6974656d73055f73697a65085f76657273696f6e" +
        "040000145369676e4e616d65732b5369676e446174615b5d020000000808");
    static readonly byte[] S_ITEMS_REF = Convert.FromHexString("0903000000");
    static readonly byte[] S_ARR_HDR = Convert.FromHexString("07030000000001000000");
    static readonly byte[] S_ARR_TYPE = Convert.FromHexString("04125369676e4e616d65732b5369676e4461746102000000");
    static readonly byte[] S_LIB2 = Convert.FromHexString(
        "0c0500000049426c6f636b73746572732e4d6174684c69622c2056657273696f6e3d" +
        "312e302e302e302c2043756c747572653d6e65757472616c2c205075626c69" +
        "634b6579546f6b656e3d6e756c6c");
    static readonly byte[] SD_TYPE = Convert.FromHexString(
        "125369676e4e616d65732b5369676e44617461" +
        "0200000008706f736974696f6e0474657874" +
        "04011b426c6f636b73746572732e4d6174684c69622e566563746f723369" +
        "05000000");
    static readonly byte[] V3_TYPE = Convert.FromHexString(
        "1b426c6f636b73746572732e4d6174684c69622e566563746f723369" +
        "0300000001580159015a000000080808");
    static readonly byte[] M1 = Convert.FromHexString("02000000");
    static readonly byte[] M2 = Convert.FromHexString("05000000");

    public static byte[] EncodeString(string s)
    {
        byte[] b = Encoding.UTF8.GetBytes(s ?? "");
        int n = b.Length;
        using var ms = new MemoryStream(1 + b.Length);
        while (n >= 128)
        {
            ms.WriteByte((byte)((n & 127) | 128));
            n >>= 7;
        }
        ms.WriteByte((byte)n);
        ms.Write(b, 0, b.Length);
        return ms.ToArray();
    }

    public static int Read7BitLength(ReadOnlySpan<byte> data, int pos, out int length)
    {
        length = 0;
        int shift = 0;
        while (pos < data.Length)
        {
            byte b = data[pos++];
            length |= (b & 127) << shift;
            if ((b & 128) == 0)
                return pos;
            shift += 7;
            if (shift > 35)
                break;
        }
        return -1;
    }

    public static byte[] Build(IReadOnlyList<SignEntry> signs)
    {
        int n = signs.Count;
        int capacity = 4;
        while (capacity < n)
            capacity <<= 1;

        using var ms = new MemoryStream();
        ms.Write(S_HEADER);
        ms.Write(S_LIB1);
        ms.Write(S_LIST);
        ms.Write(S_ITEMS_REF);
        WriteInt32(ms, n);
        WriteInt32(ms, n + 2);
        ms.Write(S_ARR_HDR);
        WriteInt32(ms, capacity);
        ms.Write(S_ARR_TYPE);

        for (int i = 0; i < n; i++)
        {
            ms.WriteByte(0x09);
            WriteInt32(ms, 10 + i * 3);
        }

        int rem = capacity - n;
        if (rem > 0)
        {
            if (rem <= 255)
            {
                ms.WriteByte(0x0d);
                ms.WriteByte((byte)rem);
            }
            else
            {
                ms.WriteByte(0x0e);
                WriteInt32(ms, rem);
            }
        }

        ms.Write(S_LIB2);
        for (int i = 0; i < n; i++)
        {
            SignEntry s = signs[i];
            int sid = 10 + i * 3;
            ms.WriteByte(0x05);
            WriteInt32(ms, sid);
            ms.Write(SD_TYPE);
            ms.Write(M1);
            ms.WriteByte(0x05);
            WriteInt32(ms, sid + 1);
            ms.Write(V3_TYPE);
            ms.Write(M2);
            WriteInt32(ms, s.X);
            WriteInt32(ms, s.Y);
            WriteInt32(ms, s.Z);
            ms.WriteByte(0x06);
            WriteInt32(ms, sid + 2);
            ms.Write(EncodeString(s.Text));
        }
        ms.WriteByte(0x0b);
        return ms.ToArray();
    }

    static void WriteInt32(Stream s, int value)
    {
        Span<byte> buf = stackalloc byte[4];
        BitConverter.TryWriteBytes(buf, value);
        s.Write(buf);
    }

    /// <summary>Parses entries by the frozen marker scan. Reliable for files built by Build.</summary>
    public static List<SignEntry> Parse(byte[] data)
    {
        var signs = new List<SignEntry>();
        ReadOnlySpan<byte> span = data;
        int start = 0;
        while (true)
        {
            int idx = IndexOf(span, V3_TYPE, start);
            if (idx < 0)
                break;
            int pos = idx + V3_TYPE.Length;
            if (pos + M2.Length + 12 + 1 + 4 > span.Length)
            {
                start = idx + 1;
                continue;
            }
            if (!span.Slice(pos, M2.Length).SequenceEqual(M2))
            {
                start = idx + 1;
                continue;
            }
            pos += M2.Length;
            int x = BitConverter.ToInt32(span.Slice(pos, 4));
            int y = BitConverter.ToInt32(span.Slice(pos + 4, 4));
            int z = BitConverter.ToInt32(span.Slice(pos + 8, 4));
            pos += 12;
            if (span[pos] != 0x06)
            {
                start = pos;
                continue;
            }
            pos += 5; // 0x06 + int32 text_obj_id
            int afterLen = Read7BitLength(span, pos, out int textLen);
            if (afterLen < 0 || textLen < 0 || afterLen + textLen > span.Length)
            {
                start = idx + 1;
                continue;
            }
            string text = Encoding.UTF8.GetString(span.Slice(afterLen, textLen));
            signs.Add(new SignEntry(x, y, z, text));
            start = afterLen + textLen;
        }
        return signs;
    }

    static int IndexOf(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle, int start)
    {
        if (needle.Length == 0 || start < 0)
            return -1;
        for (int i = start; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack.Slice(i, needle.Length).SequenceEqual(needle))
                return i;
        }
        return -1;
    }

    public static SignDiff? FirstDiff(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        int min = Math.Min(expected.Length, actual.Length);
        for (int i = 0; i < min; i++)
        {
            if (expected[i] != actual[i])
                return MakeDiff(i, expected, actual);
        }
        if (expected.Length != actual.Length)
            return MakeDiff(min, expected, actual);
        return null;
    }

    static SignDiff MakeDiff(int offset, ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        int e = offset < expected.Length ? expected[offset] : -1;
        int a = offset < actual.Length ? actual[offset] : -1;
        int start = Math.Max(0, offset - 16);
        int end = Math.Min(Math.Max(expected.Length, actual.Length), offset + 48);
        int len = Math.Min(64, end - start);
        // Build window around offset, max 64 bytes, showing expected side context with marker? 
        // Skill says windowHex <=64 bytes. Use expected if available else actual.
        ReadOnlySpan<byte> src = expected.Length > 0 ? expected : actual;
        int wStart = Math.Max(0, offset - 16);
        int wLen = Math.Min(64, src.Length - wStart);
        if (wLen < 0) wLen = 0;
        string hex = Convert.ToHexString(src.Slice(wStart, wLen)).ToLowerInvariant();
        return new SignDiff(offset, e, a, hex);
    }

    public static SignReadResult ReadFile(string path)
    {
        if (!File.Exists(path))
            return new SignReadResult(new List<SignEntry>(), false, null, "Файл не найден: " + path);
        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SignReadResult(new List<SignEntry>(), false, null, ex.Message);
        }

        return Verify(data);
    }

    public static SignReadResult Verify(byte[] data)
    {
        List<SignEntry> signs;
        try
        {
            signs = Parse(data);
        }
        catch (Exception ex)
        {
            return new SignReadResult(new List<SignEntry>(), false, null, "Ошибка разбора Sign: " + ex.Message);
        }

        byte[] rebuilt;
        try
        {
            rebuilt = Build(signs);
        }
        catch (Exception ex)
        {
            return new SignReadResult(signs, false, null, "Ошибка сборки Sign: " + ex.Message);
        }

        SignDiff? diff = FirstDiff(data, rebuilt);
        return new SignReadResult(signs, diff == null, diff, diff == null ? null : "Sign round-trip не сошёлся.");
    }

    public static bool IsInsideSpan(SignEntry e, ChunkSpan span)
    {
        int cx = ChunkFiles.ChunkIndex(e.X);
        int cy = ChunkFiles.ChunkIndex(e.Y);
        int cz = ChunkFiles.ChunkIndex(e.Z);
        return cx >= span.Cx0 && cx <= span.Cx1
            && cy >= span.Cy0 && cy <= span.Cy1
            && cz >= span.Cz0 && cz <= span.Cz1;
    }

    public static string SignPath(string worldRoot) => Path.Combine(worldRoot, "Sign");
}
