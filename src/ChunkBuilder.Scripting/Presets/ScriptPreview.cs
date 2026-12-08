using ChunkBuilder;

namespace ChunkBuilder.Scripting;

/// <summary>Inputs of an in-memory preview of a compiled preset program.</summary>
public sealed class ScriptPreviewOptions
{
    public required ScriptProgram Program { get; init; }

    /// <summary>Sandbox root for <c>постройка(...)</c>; usually the preset folder.</summary>
    public string ScriptRoot { get; init; } = "";

    public ChunkSpan Span { get; init; }
    public int Seed { get; init; }
    public int DefaultLight { get; init; }

    /// <summary>Sample step in blocks. Raised automatically so a map side never exceeds 256.</summary>
    public int Step { get; init; } = 1;

    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
}

/// <summary>
/// Trial run of a script program in memory: no world, no writes. Chunk buffers are executed in
/// the spec order X→Z→Y, sampled into the final heightmap and freed as soon as no future
/// radius window can need them (preset-format.md §10).
/// </summary>
public static class ScriptPreview
{
    /// <summary>Maximum width/depth of the produced map in samples.</summary>
    public const int MaxMapSide = 256;

    public static Heightmap Run(ScriptPreviewOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ScriptUnit? unit = options.Program?.Unit;
        if (unit == null)
            throw new ArgumentException("Program должен быть результатом компиляции.", nameof(options));

        ChunkSpan span = options.Span;
        int step = EffectiveStep(span, options.Step);
        int width = (span.LastX - span.OriginX) / step + 1;
        int depth = (span.LastZ - span.OriginZ) / step + 1;
        var bestY = new int[width * depth];
        Array.Fill(bestY, int.MinValue);
        var top = new ushort[width * depth];
        int waterLevel = int.MinValue;

        var engine = new ScriptEngine(new ScriptEngineOptions
        {
            Unit = unit,
            Seed = options.Seed,
            TotalChunks = (int)Math.Min(int.MaxValue, span.Count),
            DefaultLight = options.DefaultLight,
            CreateBuild = path => BuildFiles.Load(options.ScriptRoot, path),
            CancellationToken = options.CancellationToken,
            Progress = options.Progress
        });

        var store = new ChunkStore();
        int radius = engine.MaxRadius;

        void Sample(ChunkBuffer buffer)
        {
            bool inSpan = buffer.Cx >= span.Cx0 && buffer.Cx <= span.Cx1
                          && buffer.Cy >= span.Cy0 && buffer.Cy <= span.Cy1
                          && buffer.Cz >= span.Cz0 && buffer.Cz <= span.Cz1;
            for (int x = 0; x < ChunkFiles.Size; x++)
            {
                int gx = buffer.Cx * ChunkFiles.Size + x;
                int dx = gx - span.OriginX;
                bool xSampled = dx >= 0 && dx % step == 0 && dx / step < width;
                for (int z = 0; z < ChunkFiles.Size; z++)
                {
                    int gz = buffer.Cz * ChunkFiles.Size + z;
                    int dz = gz - span.OriginZ;
                    // Writes to neighbour chunks outside the run span are not saved by the runner,
                    // so they must not appear in the preview map either.
                    bool sampled = inSpan && xSampled && dz >= 0 && dz % step == 0 && dz / step < depth;
                    int column = sampled ? (dx / step) * depth + dz / step : -1;
                    for (int y = 0; y < ChunkFiles.Size; y++)
                    {
                        (ushort id, byte _) = buffer.Blocks[ChunkBuffer.Index(x, y, z)];
                        int worldY = buffer.Cy * ChunkFiles.Size + y;
                        if (inSpan && id == WorldGenerator.Water && worldY > waterLevel)
                            waterLevel = worldY;
                        if (sampled && id != ChunkBuffer.AirId && worldY > bestY[column])
                        {
                            bestY[column] = worldY;
                            top[column] = id;
                        }
                    }
                }
            }
        }

        try
        {
            foreach ((int cx, int cy, int cz) in EnumerateSpan(span))
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                engine.ExecuteChunk(cx, cy, cz, store);
                Evict(store, cx - radius, cy - radius, cz - radius, Sample);
            }

            foreach ((int X, int Y, int Z) key in store.Keys.ToList())
            {
                ChunkBuffer? buffer = store.Remove(key.X, key.Y, key.Z);
                if (buffer != null)
                    Sample(buffer);
            }
        }
        finally
        {
            store.Clear();
        }

        var surface = new int[width * depth];
        int minY = int.MaxValue;
        int maxY = int.MinValue;
        for (int i = 0; i < bestY.Length; i++)
        {
            if (bestY[i] == int.MinValue)
            {
                surface[i] = span.OriginY;
                top[i] = ChunkBuffer.AirId;
            }
            else
            {
                surface[i] = bestY[i] + 1;
            }

            minY = Math.Min(minY, surface[i]);
            maxY = Math.Max(maxY, surface[i]);
        }

        if (width == 0 || depth == 0)
        {
            minY = 0;
            maxY = 0;
        }

        return new Heightmap
        {
            OriginX = span.OriginX,
            OriginY = span.OriginY,
            OriginZ = span.OriginZ,
            LastX = span.LastX,
            LastY = span.LastY,
            LastZ = span.LastZ,
            Width = width,
            Depth = depth,
            Step = step,
            MinY = minY,
            MaxY = maxY,
            WaterLevel = waterLevel,
            // Script presets have no global sea level: underground water must not tint dry columns.
            WaterLevelTint = false,
            SurfaceY = surface,
            TopBlockId = top
        };
    }

    /// <summary>Terrain runtime preview: the same height formula as the built-in generator.</summary>
    public static Heightmap RunTerrain(GenerationRequest request, int step = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return WorldGenerator.SampleHeightmap(request, EffectiveStep(request.Span, step), cancellationToken);
    }

    /// <summary>Sample step that keeps both map sides at most <see cref="MaxMapSide"/> points.</summary>
    public static int EffectiveStep(ChunkSpan span, int step)
    {
        if (step < 1)
            step = 1;
        int side = Math.Max(span.LastX - span.OriginX, span.LastZ - span.OriginZ) + 1;
        int needed = (side + MaxMapSide - 1) / MaxMapSide;
        return Math.Max(step, needed);
    }

    /// <summary>Chunk order of the spec: X → Z → Y.</summary>
    static IEnumerable<(int X, int Y, int Z)> EnumerateSpan(ChunkSpan span)
    {
        for (int cx = span.Cx0; cx <= span.Cx1; cx++)
        {
            for (int cz = span.Cz0; cz <= span.Cz1; cz++)
            {
                for (int cy = span.Cy0; cy <= span.Cy1; cy++)
                    yield return (cx, cy, cz);
            }
        }
    }

    static void Evict(ChunkStore store, int fx, int fy, int fz, Action<ChunkBuffer> onEvicted)
    {
        foreach ((int X, int Y, int Z) key in store.Keys.ToList())
        {
            if (Compare(key.X, key.Z, key.Y, fx, fz, fy) >= 0)
                continue;
            ChunkBuffer? buffer = store.Remove(key.X, key.Y, key.Z);
            if (buffer != null)
                onEvicted(buffer);
        }
    }

    static int Compare(int x, int z, int y, int fx, int fz, int fy)
    {
        int result = x.CompareTo(fx);
        if (result != 0)
            return result;
        result = z.CompareTo(fz);
        return result != 0 ? result : y.CompareTo(fy);
    }
}
