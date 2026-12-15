using System.Buffers.Binary;

namespace ChunkBuilder;

/// <summary>
/// Run-length codec for .chunk bodies. The frozen file layout is
/// ushort runCount; runCount × { ushort length, ushort blockId, byte data } (little endian),
/// so the file size is always 2 + 5*runCount. The 6-byte "with light" layout does not exist.
/// Only WorldGenerator and RelightOperation use the 32768-block array; every other operation
/// reads run headers or copies raw bytes.
/// </summary>
public static class ChunkRle
{
    public const int RunSize = 5;

    /// <summary>Packs a full 32768-block column into 5-byte runs (sum of lengths must be 32768).</summary>
    public static byte[] Pack(ReadOnlySpan<(ushort Id, byte Data)> blocks)
    {
        if (blocks.Length != ChunkFiles.TotalBlocks)
            throw new InvalidOperationException("Ожидается ровно " + ChunkFiles.TotalBlocks + " блоков, получено " + blocks.Length + ".");

        int runCount = 0;
        int index = 0;
        while (index < blocks.Length)
        {
            (ushort Id, byte Data) first = blocks[index];
            int next = index + 1;
            while (next < blocks.Length && blocks[next].Id == first.Id && blocks[next].Data == first.Data)
                next++;
            int length = next - index;
            if (length > ushort.MaxValue)
                throw new InvalidOperationException("Слишком длинный run: " + length + ".");
            runCount++;
            index = next;
        }

        if (runCount > ushort.MaxValue)
            throw new InvalidOperationException("Слишком много runs: " + runCount + ".");

        byte[] bytes = new byte[2 + RunSize * runCount];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)runCount);
        int offset = 2;
        index = 0;
        while (index < blocks.Length)
        {
            (ushort Id, byte Data) first = blocks[index];
            int next = index + 1;
            while (next < blocks.Length && blocks[next].Id == first.Id && blocks[next].Data == first.Data)
                next++;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), (ushort)(next - index));
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 2), first.Id);
            bytes[offset + 4] = first.Data;
            offset += RunSize;
            index = next;
        }

        return bytes;
    }

    /// <summary>
    /// Read-only format check for one chunk body. Accepts only bs-code-5 (exact size),
    /// rejects zero-length runs, a length sum other than 32768 and runs with blockId &gt; 500.
    /// </summary>
    public static bool TryValidate(ReadOnlySpan<byte> bytes, out string error)
    {
        if (bytes.Length < 2)
        {
            error = "Файл короче заголовка .chunk.";
            return false;
        }

        int runCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        if (runCount == 0)
        {
            error = "Нет ни одного run.";
            return false;
        }

        long expected = 2L + (long)RunSize * runCount;
        if (bytes.Length != expected)
        {
            error = "Размер " + bytes.Length + " байт не равен 2+5*runCount (" + expected + "): формат не bs-code-5.";
            return false;
        }

        long sum = 0;
        int offset = 2;
        for (int i = 0; i < runCount; i++)
        {
            int length = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset, 2));
            int id = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 2, 2));
            if (length == 0)
            {
                error = "Run " + i + " нулевой длины.";
                return false;
            }

            if (id > 500)
            {
                error = "Run " + i + " содержит id " + id + " (> 500): файл не перепаковывается.";
                return false;
            }

            sum += length;
            offset += RunSize;
        }

        if (sum != ChunkFiles.TotalBlocks)
        {
            error = "Сумма длин runs " + sum + " вместо " + ChunkFiles.TotalBlocks + ".";
            return false;
        }

        error = "";
        return true;
    }

    /// <summary>Validates and expands a chunk body into the 32768-block array.</summary>
    public static bool TryUnpack(ReadOnlySpan<byte> bytes, out (ushort Id, byte Data)[] blocks, out string error)
    {
        blocks = Array.Empty<(ushort, byte)>();
        if (!TryValidate(bytes, out error))
            return false;

        int runCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        var result = new (ushort Id, byte Data)[ChunkFiles.TotalBlocks];
        int offset = 2;
        int position = 0;
        for (int i = 0; i < runCount; i++)
        {
            int length = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset, 2));
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 2, 2));
            byte data = bytes[offset + 4];
            for (int j = 0; j < length; j++)
                result[position++] = (id, data);
            offset += RunSize;
        }

        if (position != ChunkFiles.TotalBlocks)
        {
            error = "Распаковано " + position + " блоков вместо " + ChunkFiles.TotalBlocks + ".";
            return false;
        }

        blocks = result;
        return true;
    }
}
