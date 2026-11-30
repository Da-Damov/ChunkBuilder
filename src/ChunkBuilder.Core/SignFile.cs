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
        ArgumentNullException.ThrowIfNull(signs);
        int n = signs.Count;
        int capacity = 4;
        while (capacity < n)
            capacity <<= 1;

        int rem = capacity - n;
        int estimated = 413 + 155 * n;
        if (rem > 0)
            estimated += rem <= 255 ? 2 : 5;
        for (int i = 0; i < n; i++)
        {
            string text = signs[i].Text ?? "";
            int utf8Len = Encoding.UTF8.GetByteCount(text);
            estimated += VarIntLength(utf8Len) + utf8Len;
        }

        using var ms = new MemoryStream(estimated);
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
            ms.Write(EncodeString(s.Text ?? ""));
        }
        ms.WriteByte(0x0b);
        return ms.ToArray();
    }

    static int VarIntLength(int value)
    {
        int len = 1;
        while (value >= 128)
        {
            len++;
            value >>= 7;
        }
        return len;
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
        ArgumentNullException.ThrowIfNull(data);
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

    /// <summary>
    /// Strategy A: point splice for files created by the game/builder. Replaces text payload and 7-bit length,
    /// shifts tail bytes; object IDs and list header are unchanged. Refuses if coords are missing or ambiguous.
    /// </summary>
    public static bool TryReplaceText(byte[] data, int x, int y, int z, string newText, out byte[]? result, out string? error)
    {
        ArgumentNullException.ThrowIfNull(data);
        result = null;
        error = null;
        string text = newText ?? "";
        int found = 0;
        int foundPos = -1;
        int foundTextLen = -1;
        int foundAfterLen = -1;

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
            int coordPos = pos + M2.Length;
            int ex = BitConverter.ToInt32(span.Slice(coordPos, 4));
            int ey = BitConverter.ToInt32(span.Slice(coordPos + 4, 4));
            int ez = BitConverter.ToInt32(span.Slice(coordPos + 8, 4));
            int afterCoords = coordPos + 12;
            if (ex == x && ey == y && ez == z && span[afterCoords] == 0x06)
            {
                int varintPos = afterCoords + 5;
                int afterLen = Read7BitLength(span, varintPos, out int textLen);
                if (afterLen < 0 || textLen < 0 || afterLen + textLen > span.Length)
                {
                    start = idx + 1;
                    continue;
                }
                found++;
                foundPos = varintPos;
                foundTextLen = textLen;
                foundAfterLen = afterLen;
            }
            start = idx + 1;
        }

        if (found == 0)
        {
            error = "Табличка не найдена: " + x + "," + y + "," + z + ".";
            return false;
        }
        if (found > 1)
        {
            error = "Несколько записей таблички по координатам: " + x + "," + y + "," + z + ".";
            return false;
        }

        byte[] encoded = EncodeString(text);
        byte[] output = new byte[foundPos + encoded.Length + (data.Length - (foundAfterLen + foundTextLen))];
        Buffer.BlockCopy(data, 0, output, 0, foundPos);
        Buffer.BlockCopy(encoded, 0, output, foundPos, encoded.Length);
        int tailSrc = foundAfterLen + foundTextLen;
        Buffer.BlockCopy(data, tailSrc, output, foundPos + encoded.Length, data.Length - tailSrc);
        result = output;
        return true;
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
        ReadOnlySpan<byte> src = actual.Length > 0 ? actual : expected;
        string hex = WindowHex(src, offset);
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
        ArgumentNullException.ThrowIfNull(data);

        if (!TryReadHeaderCount(data, out int headerCount, out string? headerError))
        {
            int offset = Math.Clamp(287, 0, Math.Max(0, data.Length - 1));
            SignDiff diff = new(offset, -1, -1, WindowHex(data, offset));
            return new SignReadResult(new List<SignEntry>(), false, diff, headerError ?? "Не удалось прочитать заголовок Sign.");
        }

        List<SignEntry> signs;
        try
        {
            signs = Parse(data);
        }
        catch (Exception ex)
        {
            return new SignReadResult(new List<SignEntry>(), false, null, "Ошибка разбора Sign: " + ex.Message);
        }

        if (signs.Count != headerCount)
        {
            SignDiff diff = new(287, headerCount, signs.Count, WindowHex(data, 287));
            return new SignReadResult(signs, false, diff,
                "Sign gate: parsed_count != _size (" + signs.Count + " != " + headerCount + ").");
        }

        if (HasDuplicateCoords(signs))
        {
            int offset = FindDuplicateOffset(data, signs);
            SignDiff diff = new(offset, -1, -1, WindowHex(data, offset));
            return new SignReadResult(signs, false, diff, "Sign gate: дублирующиеся координаты табличек.");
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

        SignDiff? roundTrip = FirstDiff(data, rebuilt);
        return new SignReadResult(signs, roundTrip == null, roundTrip,
            roundTrip == null ? null : "Sign round-trip не сошёлся.");
    }

    static bool TryReadHeaderCount(ReadOnlySpan<byte> data, out int count, out string? error)
    {
        count = 0;
        error = null;
        const int countOffset = 287;
        if (data.Length < countOffset + 4)
        {
            error = "Sign файл слишком короткий для _size.";
            return false;
        }
        count = BitConverter.ToInt32(data.Slice(countOffset, 4));
        if (count < 0)
        {
            error = "Sign _size отрицательный: " + count + ".";
            return false;
        }
        return true;
    }

    static bool HasDuplicateCoords(List<SignEntry> signs)
    {
        var seen = new HashSet<(int, int, int)>();
        for (int i = 0; i < signs.Count; i++)
        {
            SignEntry s = signs[i];
            if (!seen.Add((s.X, s.Y, s.Z)))
                return true;
        }
        return false;
    }

    static int FindDuplicateOffset(ReadOnlySpan<byte> data, List<SignEntry> signs)
    {
        var seen = new HashSet<(int, int, int)>();
        for (int i = 0; i < signs.Count; i++)
        {
            SignEntry s = signs[i];
            if (!seen.Add((s.X, s.Y, s.Z)))
            {
                int off = FindEntryOffset(data, s.X, s.Y, s.Z);
                return off >= 0 ? off : 0;
            }
        }
        return 0;
    }

    static int FindEntryOffset(ReadOnlySpan<byte> data, int x, int y, int z)
    {
        int start = 0;
        while (true)
        {
            int idx = IndexOf(data, V3_TYPE, start);
            if (idx < 0)
                return -1;
            int pos = idx + V3_TYPE.Length;
            if (pos + M2.Length + 12 + 1 + 4 > data.Length)
            {
                start = idx + 1;
                continue;
            }
            if (!data.Slice(pos, M2.Length).SequenceEqual(M2))
            {
                start = idx + 1;
                continue;
            }
            pos += M2.Length;
            int ex = BitConverter.ToInt32(data.Slice(pos, 4));
            int ey = BitConverter.ToInt32(data.Slice(pos + 4, 4));
            int ez = BitConverter.ToInt32(data.Slice(pos + 8, 4));
            if (ex == x && ey == y && ez == z)
                return idx;
            start = idx + 1;
        }
    }

    public static string WindowHex(ReadOnlySpan<byte> data, int offset)
    {
        if (data.Length == 0)
            return "";
        int start = Math.Clamp(offset < 0 ? 0 : offset - 16, 0, data.Length - 1);
        int length = Math.Min(64, data.Length - start);
        return Convert.ToHexString(data.Slice(start, length)).ToLowerInvariant();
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
