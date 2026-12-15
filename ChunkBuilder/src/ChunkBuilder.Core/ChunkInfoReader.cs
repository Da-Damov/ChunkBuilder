namespace ChunkBuilder;

/// <summary>
/// Read-only header inspection of a single .chunk file. Only the run count and the run
/// headers are read; the 32768-block array is never materialised.
/// </summary>
public sealed class ChunkInfo
{
    public string File { get; init; } = "";
    public long Size { get; init; }
    public long RunCount { get; init; }
    public long Expected5N { get; init; }
    public long Expected4N { get; init; }
    public long SumLengths { get; init; }
    public string Format { get; init; } = "unknown";
    public string Verdict { get; init; } = "unknown";
}

public static class ChunkInfoReader
{
    public static ChunkInfo Read(string path)
    {
        long size = new FileInfo(path).Length;
        if (size < 2)
        {
            return new ChunkInfo
            {
                File = path,
                Size = size,
                RunCount = 0,
                Expected5N = 2,
                Expected4N = 2,
                SumLengths = 0,
                Format = "unknown",
                Verdict = "unknown"
            };
        }

        long runCount;
        long sum5 = 0;
        long sum4 = 0;
        using (var stream = File.OpenRead(path))
        using (var reader = new BinaryReader(stream))
        {
            runCount = reader.ReadUInt16();

            // 5-byte run layout: {ushort length, ushort blockId, byte data}
            if (runCount > 0 && runCount * 5 + 2 <= size)
            {
                stream.Position = 2;
                for (long i = 0; i < runCount; i++)
                {
                    sum5 += reader.ReadUInt16();
                    reader.ReadUInt16();
                    reader.ReadByte();
                }
            }

            // 4-byte run layout: {ushort length, ushort blockId}
            if (runCount > 0 && runCount * 4 + 2 <= size)
            {
                stream.Position = 2;
                for (long i = 0; i < runCount; i++)
                {
                    sum4 += reader.ReadUInt16();
                    reader.ReadUInt16();
                }
            }
        }

        long expected5N = 2 + runCount * 5;
        long expected4N = 2 + runCount * 4;

        string format;
        long sumLengths;
        if (size == expected5N)
        {
            format = "bs-code-5";
            sumLengths = sum5;
        }
        else if (size == expected4N)
        {
            format = "md-4";
            sumLengths = sum4;
        }
        else
        {
            format = "unknown";
            sumLengths = 0;
        }

        string verdict = format switch
        {
            "bs-code-5" => "ok",
            "md-4" => "warn",
            _ => "unknown"
        };

        return new ChunkInfo
        {
            File = path,
            Size = size,
            RunCount = runCount,
            Expected5N = expected5N,
            Expected4N = expected4N,
            SumLengths = sumLengths,
            Format = format,
            Verdict = verdict
        };
    }
}
