namespace ChunkBuilder.Scripting;

/// <summary>
/// One chunk being written by a script run: the 32768 block/light cells in file order
/// (x*1024 + z*32 + y, same as .chunk), plus pending chests and signs keyed by global
/// block coordinates. Packing uses the frozen 5-byte run format through ChunkRle.
/// </summary>
public sealed class ChunkBuffer
{
    public ChunkBuffer(int cx, int cy, int cz)
    {
        Cx = cx;
        Cy = cy;
        Cz = cz;
        Blocks = new (ushort Id, byte Data)[ChunkFiles.TotalBlocks];
        for (int i = 0; i < Blocks.Length; i++)
            Blocks[i] = (AirId, 0);
    }

    public const ushort AirId = 1;

    public int Cx { get; }
    public int Cy { get; }
    public int Cz { get; }

    public (ushort Id, byte Data)[] Blocks { get; }

    public Dictionary<(int X, int Y, int Z), CubicDict> Chests { get; } = new();

    public Dictionary<(int X, int Y, int Z), string> Signs { get; } = new();

    /// <summary>True when at least one block, chest or sign was written.</summary>
    public bool Touched { get; set; }

    /// <summary>Cache of <see cref="GetHeight"/>-style surface heights keyed by (x, z).</summary>
    public readonly Dictionary<(int X, int Z), int> HeightCache = new();

    public static int Index(int x, int y, int z) => x * 1024 + z * 32 + y;

    public (ushort Id, byte Data) Get(int x, int y, int z) => Blocks[Index(x, y, z)];

    public void Set(int x, int y, int z, ushort id, byte data)
    {
        Blocks[Index(x, y, z)] = (id, data);
        Touched = true;
    }

    /// <summary>Packs the buffer into bs-code-5 bytes (sum of run lengths = 32768).</summary>
    public byte[] Pack() => ChunkRle.Pack(Blocks);

    public string RelativePath => ChunkFiles.RegionName(Cx, Cy, Cz) + "/" + ChunkFiles.ChunkName(Cx, Cy, Cz);
}

/// <summary>Chunk buffers of one script run, keyed by chunk coordinates.</summary>
public sealed class ChunkStore
{
    readonly Dictionary<(int X, int Y, int Z), ChunkBuffer> buffers = new();

    public int Count => buffers.Count;

    public IEnumerable<(int X, int Y, int Z)> Keys => buffers.Keys;

    public ChunkBuffer GetOrCreate(int cx, int cy, int cz)
    {
        var key = (cx, cy, cz);
        if (!buffers.TryGetValue(key, out ChunkBuffer? buffer))
        {
            buffer = new ChunkBuffer(cx, cy, cz);
            buffers[key] = buffer;
        }

        return buffer;
    }

    public ChunkBuffer? Get(int cx, int cy, int cz) =>
        buffers.TryGetValue((cx, cy, cz), out ChunkBuffer? buffer) ? buffer : null;

    public bool Contains(int cx, int cy, int cz) => buffers.ContainsKey((cx, cy, cz));

    public ChunkBuffer? Remove(int cx, int cy, int cz)
    {
        var key = (cx, cy, cz);
        if (!buffers.TryGetValue(key, out ChunkBuffer? buffer))
            return null;
        buffers.Remove(key);
        return buffer;
    }

    public void Clear() => buffers.Clear();
}

/// <summary>Neighbourhood of the current chunk available to one instance: (2R+1)³ chunks.</summary>
public readonly record struct ChunkWindow(int CenterX, int CenterY, int CenterZ, int Radius)
{
    public bool Contains(long cx, long cy, long cz) =>
        Math.Abs(cx - CenterX) <= Radius
        && Math.Abs(cy - CenterY) <= Radius
        && Math.Abs(cz - CenterZ) <= Radius;
}
