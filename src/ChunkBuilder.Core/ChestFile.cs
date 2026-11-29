using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ChunkBuilder;

/// <summary>
/// One chest slot. The id is part of the system name; data and count are stored as-is.
/// </summary>
public sealed record ChestItem(string Name, byte Data, uint Count)
{
    public int NameBytes => Encoding.UTF8.GetByteCount(Name ?? "");
}

/// <summary>Round-trip mismatch or format violation, with a short hex window for reports.</summary>
public sealed record ChestDiff(int Offset, int Expected, int Actual, string WindowHex)
{
    public bool HasDiff => Offset >= 0;
}

public sealed record ChestReadResult(List<ChestItem> Items, bool CanRewrite, ChestDiff? FirstDiff, string? Error);

/// <summary>
/// Binary .chest format frozen by the world-files skill:
/// uint32 numItems, then N x {uint8 nameLen, UTF8 name, uint8 data, uint32 count}, LE.
/// </summary>
public sealed class ChestFormatException : Exception
{
    public ChestFormatException(string message, int offset = -1) : base(message)
    {
        Offset = offset;
    }

    public int Offset { get; }
}

public static class ChestFile
{
    public const int MaxNameBytes = 255;
    public const int HeaderSize = 4;
    public const int MinItemSize = 6; // nameLen + data + count, with an empty name

    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static string ChestName(int gx, int gy, int gz)
        => gx.ToString(CultureInfo.InvariantCulture) + "_" + gy.ToString(CultureInfo.InvariantCulture)
           + "_" + gz.ToString(CultureInfo.InvariantCulture) + ".chest";

    /// <summary>Global block coordinates; region is the region of the chunk holding them.</summary>
    public static string ChestPath(string worldRoot, int gx, int gy, int gz)
        => Path.Combine(worldRoot, ChunkFiles.RegionName(ChunkFiles.ChunkIndex(gx), ChunkFiles.ChunkIndex(gy), ChunkFiles.ChunkIndex(gz)), ChestName(gx, gy, gz));

    public static string ChestRelativePath(int gx, int gy, int gz)
        => ChunkFiles.RegionName(ChunkFiles.ChunkIndex(gx), ChunkFiles.ChunkIndex(gy), ChunkFiles.ChunkIndex(gz)) + "/" + ChestName(gx, gy, gz);

    public static bool TryParseChestName(string fileName, out int gx, out int gy, out int gz)
    {
        gx = gy = gz = 0;
        string name = Path.GetFileName(fileName);
        if (!name.EndsWith(".chest", StringComparison.OrdinalIgnoreCase))
            return false;
        string stem = name[..^".chest".Length];
        string[] parts = stem.Split('_');
        return parts.Length == 3
               && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out gx)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out gy)
               && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out gz);
    }

    public static bool IsInsideSpan(int gx, int gy, int gz, ChunkSpan span)
    {
        int cx = ChunkFiles.ChunkIndex(gx);
        int cy = ChunkFiles.ChunkIndex(gy);
        int cz = ChunkFiles.ChunkIndex(gz);
        return cx >= span.Cx0 && cx <= span.Cx1
               && cy >= span.Cy0 && cy <= span.Cy1
               && cz >= span.Cz0 && cz <= span.Cz1;
    }

    public static byte[] Build(IReadOnlyList<ChestItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        using var stream = new MemoryStream(HeaderSize + items.Count * MinItemSize);
        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)items.Count);
        stream.Write(header);

        Span<byte> countBytes = stackalloc byte[4];
        foreach (ChestItem item in items)
        {
            string name = item.Name ?? "";
            byte[] nameBytes;
            try
            {
                nameBytes = StrictUtf8.GetBytes(name);
            }
            catch (EncoderFallbackException)
            {
                throw new ChestFormatException("Имя предмета нельзя закодировать в UTF-8.");
            }

            if (nameBytes.Length > MaxNameBytes)
                throw new ChestFormatException("Имя предмета длиннее " + MaxNameBytes + " байт UTF-8: " + nameBytes.Length + ".");

            stream.WriteByte((byte)nameBytes.Length);
            stream.Write(nameBytes);
            stream.WriteByte(item.Data);
            BinaryPrimitives.WriteUInt32LittleEndian(countBytes, item.Count);
            stream.Write(countBytes);
        }

        return stream.ToArray();
    }

    public static List<ChestItem> Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < HeaderSize)
            throw new ChestFormatException("Файл .chest короче заголовка.", 0);

        uint itemCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, HeaderSize));
        if (itemCount > (uint)((data.Length - HeaderSize) / MinItemSize))
            throw new ChestFormatException("Число предметов " + itemCount.ToString(CultureInfo.InvariantCulture) + " не помещается в файл.", 0);

        var items = new List<ChestItem>((int)itemCount);
        int pos = HeaderSize;
        for (uint i = 0; i < itemCount; i++)
        {
            int nameLen = data[pos++];
            if (pos + nameLen + 5 > data.Length)
                throw new ChestFormatException("Обрезанная запись предмета №" + ((i + 1).ToString(CultureInfo.InvariantCulture)) + ".", pos - 1);

            string name;
            try
            {
                name = StrictUtf8.GetString(data, pos, nameLen);
            }
            catch (DecoderFallbackException)
            {
                throw new ChestFormatException("Имя предмета №" + ((i + 1).ToString(CultureInfo.InvariantCulture)) + " не является UTF-8.", pos);
            }

            pos += nameLen;
            byte value = data[pos++];
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4));
            pos += 4;
            items.Add(new ChestItem(name, value, count));
        }

        if (pos != data.Length)
            throw new ChestFormatException("Лишние байты в конце .chest.", pos);

        return items;
    }

    public static ChestDiff? FirstDiff(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        int min = Math.Min(expected.Length, actual.Length);
        for (int i = 0; i < min; i++)
        {
            if (expected[i] != actual[i])
                return MakeDiff(i, expected, actual);
        }
        return expected.Length == actual.Length ? null : MakeDiff(min, expected, actual);
    }

    public static string WindowHex(byte[] data, int offset)
    {
        if (data.Length == 0)
            return "";
        int start = Math.Clamp(offset < 0 ? 0 : offset - 16, 0, data.Length - 1);
        int length = Math.Min(64, data.Length - start);
        return Convert.ToHexString(data, start, length).ToLowerInvariant();
    }

    static ChestDiff MakeDiff(int offset, ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        int e = offset < expected.Length ? expected[offset] : -1;
        int a = offset < actual.Length ? actual[offset] : -1;
        int start = Math.Clamp(offset - 16, 0, Math.Max(0, actual.Length - 1));
        int length = Math.Min(64, actual.Length - start);
        string hex = length > 0 ? Convert.ToHexString(actual.Slice(start, length)).ToLowerInvariant() : "";
        return new ChestDiff(offset, e, a, hex);
    }

    public static ChestReadResult ReadFile(string path)
    {
        if (!File.Exists(path))
            return new ChestReadResult(new List<ChestItem>(), false, null, "Файл не найден: " + path);

        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ChestReadResult(new List<ChestItem>(), false, null, ex.Message);
        }

        return Verify(data);
    }

    /// <summary>Gate: Build(Parse(data)) must be byte-for-byte equal to data.</summary>
    public static ChestReadResult Verify(byte[] data)
    {
        List<ChestItem> items;
        try
        {
            items = Parse(data);
        }
        catch (ChestFormatException ex)
        {
            int offset = Math.Clamp(ex.Offset, 0, Math.Max(0, data.Length - 1));
            var diff = new ChestDiff(ex.Offset, -1, -1, WindowHex(data, offset));
            return new ChestReadResult(new List<ChestItem>(), false, diff, ex.Message);
        }

        byte[] rebuilt;
        try
        {
            rebuilt = Build(items);
        }
        catch (ChestFormatException ex)
        {
            return new ChestReadResult(items, false, null, ex.Message);
        }

        ChestDiff? mismatch = FirstDiff(data, rebuilt);
        return new ChestReadResult(items, mismatch == null, mismatch, mismatch == null ? null : "Сундук round-trip не сошёлся.");
    }
}
