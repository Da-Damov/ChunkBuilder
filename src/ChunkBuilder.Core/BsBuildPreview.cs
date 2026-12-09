namespace ChunkBuilder;

/// <summary>Inputs of the read-only .bsbuild preview (preset-format.md §10).</summary>
public sealed class BsBuildPreviewOptions
{
    /// <summary>Path to the .bsbuild archive.</summary>
    public string BuildPath { get; init; } = "";

    /// <summary>Protection against giant archives: more chunks than this is an error.</summary>
    public int MaxChunks { get; init; } = 4096;

    /// <summary>Sample step in blocks. 0 = «Авто»: the map side never exceeds 256 points.</summary>
    public int Step { get; init; }

    public CancellationToken CancellationToken { get; init; }
}

/// <summary>
/// Preview of a .bsbuild archive: reads the archive through <see cref="BsBuildReader"/> (no
/// unpacking to disk), walks its chunks and builds a <see cref="Heightmap"/> from the top
/// non-air block of every sampled column. Nothing is written anywhere; cancellation is checked
/// between chunks (preset-format.md §10).
/// </summary>
public static class BsBuildPreview
{
    /// <summary>Maximum width/depth of the produced map in samples.</summary>
    public const int MaxMapSide = 256;

    public static Heightmap Run(BsBuildPreviewOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.BuildPath))
            throw new ArgumentException("Не задан путь к .bsbuild.", nameof(options));

        BsBuildReadResult read = BsBuildReader.Read(options.BuildPath);
        if (!read.Ok || read.Archive == null)
        {
            throw new InvalidOperationException("Архив .bsbuild не читается: "
                + string.Join("; ", read.Errors.DefaultIfEmpty("неизвестная ошибка")));
        }

        var chunks = new List<(int Cx, int Cy, int Cz, byte[] Bytes)>();
        foreach (BsBuildArchiveFile file in read.Archive.Files)
        {
            if (file.Kind != "chunk")
                continue;
            if (!ChunkFiles.TryParseChunkName(file.Path, out int cx, out int cy, out int cz))
                throw new InvalidOperationException("Некорректное имя чанка в архиве: " + file.Path);
            chunks.Add((cx, cy, cz, file.Bytes));
        }

        int maxChunks = options.MaxChunks > 0 ? options.MaxChunks : 4096;
        if (chunks.Count > maxChunks)
            throw new InvalidOperationException("В архиве " + chunks.Count + " чанков: больше предела "
                + maxChunks + " для предпросмотра.");
        if (chunks.Count == 0)
            throw new InvalidOperationException("В архиве нет чанков.");

        // Deterministic order so the same archive always gives the same map.
        chunks.Sort((a, b) =>
        {
            int result = a.Cx.CompareTo(b.Cx);
            if (result != 0)
                return result;
            result = a.Cz.CompareTo(b.Cz);
            return result != 0 ? result : a.Cy.CompareTo(b.Cy);
        });

        int minCx = chunks.Min(chunk => chunk.Cx);
        int maxCx = chunks.Max(chunk => chunk.Cx);
        int minCy = chunks.Min(chunk => chunk.Cy);
        int maxCy = chunks.Max(chunk => chunk.Cy);
        int minCz = chunks.Min(chunk => chunk.Cz);
        int maxCz = chunks.Max(chunk => chunk.Cz);

        int originX = minCx * ChunkFiles.Size;
        int originY = minCy * ChunkFiles.Size;
        int originZ = minCz * ChunkFiles.Size;
        int lastX = (maxCx + 1) * ChunkFiles.Size - 1;
        int lastY = (maxCy + 1) * ChunkFiles.Size - 1;
        int lastZ = (maxCz + 1) * ChunkFiles.Size - 1;

        int step = EffectiveStep(Math.Max(lastX - originX, lastZ - originZ) + 1, options.Step);
        int width = (lastX - originX) / step + 1;
        int depth = (lastZ - originZ) / step + 1;

        var bestY = new int[width * depth];
        Array.Fill(bestY, int.MinValue);
        var top = new ushort[width * depth];

        foreach ((int cx, int cy, int cz, byte[] bytes) in chunks)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            if (!ChunkRle.TryUnpack(bytes, out (ushort Id, byte Data)[] blocks, out string error))
                throw new InvalidOperationException("Чанк архива не разбирается: " + error);

            for (int lx = 0; lx < ChunkFiles.Size; lx++)
            {
                int gx = cx * ChunkFiles.Size + lx;
                int dx = gx - originX;
                if (dx % step != 0)
                    continue;
                int column = dx / step * depth;
                for (int lz = 0; lz < ChunkFiles.Size; lz++)
                {
                    int gz = cz * ChunkFiles.Size + lz;
                    int dz = gz - originZ;
                    if (dz % step != 0)
                        continue;
                    int index = column + dz / step;
                    for (int ly = 0; ly < ChunkFiles.Size; ly++)
                    {
                        (ushort id, byte _) = blocks[ly + lz * ChunkFiles.Size + lx * ChunkFiles.Size * ChunkFiles.Size];
                        if (id == WorldGenerator.Air)
                            continue;
                        int worldY = cy * ChunkFiles.Size + ly;
                        if (worldY > bestY[index])
                        {
                            bestY[index] = worldY;
                            top[index] = id;
                        }
                    }
                }
            }
        }

        var surface = new int[width * depth];
        int minY = int.MaxValue;
        int maxY = int.MinValue;
        for (int i = 0; i < bestY.Length; i++)
        {
            if (bestY[i] == int.MinValue)
            {
                surface[i] = originY;
                top[i] = WorldGenerator.Air;
            }
            else
            {
                surface[i] = bestY[i] + 1;
            }

            minY = Math.Min(minY, surface[i]);
            maxY = Math.Max(maxY, surface[i]);
        }

        return new Heightmap
        {
            OriginX = originX,
            OriginY = originY,
            OriginZ = originZ,
            LastX = lastX,
            LastY = lastY,
            LastZ = lastZ,
            Width = width,
            Depth = depth,
            Step = step,
            MinY = minY,
            MaxY = maxY,
            // A build has no global sea level: water in the archive must not tint dry columns.
            WaterLevelTint = false,
            SurfaceY = surface,
            TopBlockId = top
        };
    }

    /// <summary>Sample step that keeps both map sides at most <see cref="MaxMapSide"/> points.</summary>
    public static int EffectiveStep(int side, int step)
    {
        if (step < 1)
            step = 1;
        int needed = (Math.Max(0, side) + MaxMapSide - 1) / MaxMapSide;
        return Math.Max(step, Math.Max(1, needed));
    }
}
