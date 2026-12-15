namespace ChunkBuilder;

/// <summary>Terrain generation modes of the "Генерация" section (separate from "Миры").</summary>
public enum GenerationMode
{
    /// <summary>Рельеф (горы), no extra lighting: sun defaults to 0 in the CLI.</summary>
    Terrain,

    /// <summary>Поля (плоские с рудами): amplitude is forced to 0.</summary>
    Fields,

    /// <summary>Красивый мир: mountains, rivers, lakes, waterfalls, snow, ores and light.</summary>
    Beautiful
}

/// <summary>
/// One generation request. Values mirror the old MainForm numeric inputs; the mode only changes
/// the Beautiful flag and the forced zero amplitude of Fields. Data classes (presets) live in
/// Core so the UI never hardcodes them.
/// </summary>
public sealed class GenerationRequest
{
    public ChunkSpan Span { get; init; }
    public GenerationMode Mode { get; init; }
    public int Seed { get; init; } = 12345;
    public int BaseHeight { get; init; } = 20;
    public int Amplitude { get; init; } = 15;
    public double Frequency { get; init; } = 0.05;
    public int FadeWidth { get; init; } = 8;
    public int FlatHeight { get; init; }
    public int WaterLevel { get; init; }
    public int RiverDepth { get; init; } = 5;
    public int CoalPercent { get; init; } = 30;
    public int IronPercent { get; init; } = 20;
    public int GoldPercent { get; init; } = 10;
    public bool Waterfalls { get; init; } = true;

    /// <summary>Light stored in the data byte of air and solid blocks; water always gets 0.</summary>
    public int SunLevel { get; init; } = 1;

    /// <summary>Keep existing chunks (default).</summary>
    public bool OverwriteExisting { get; init; }

    /// <summary>Delete existing chunks and create all again; wins over OverwriteExisting.</summary>
    public bool DeleteExisting { get; init; }

    public bool Beautiful => Mode == GenerationMode.Beautiful;

    /// <summary>Fields always generate flat terrain (Amp=0); other modes use the input.</summary>
    public int EffectiveAmplitude => Mode == GenerationMode.Fields ? 0 : Amplitude;

    public void Validate(List<string> errors, List<string> warnings)
    {
        if (SunLevel < 0 || SunLevel > 15)
            errors.Add("--sun должно быть 0..15.");
        if (BaseHeight < -100 || BaseHeight > 200)
            errors.Add("--base-height должно быть -100..200.");
        if (Amplitude < 0 || Amplitude > 100)
            errors.Add("--amplitude должно быть 0..100.");
        if (double.IsNaN(Frequency) || double.IsInfinity(Frequency) || Frequency < 0.001 || Frequency > 1)
            errors.Add("--frequency должно быть 0.001..1.");
        if (FadeWidth < 0 || FadeWidth > 32)
            errors.Add("--fade должно быть 0..32.");
        if (FlatHeight < -100 || FlatHeight > 200)
            errors.Add("--flat-height должно быть -100..200.");
        if (WaterLevel < -100 || WaterLevel > 200)
            errors.Add("--water-level должно быть -100..200.");
        if (RiverDepth < 1 || RiverDepth > 20)
            errors.Add("--river-depth должно быть 1..20.");
        if (Seed < 0 || Seed > 999999)
            errors.Add("--seed должно быть 0..999999.");
        if (CoalPercent < 0 || CoalPercent > 100)
            errors.Add("--coal должно быть 0..100.");
        if (IronPercent < 0 || IronPercent > 100)
            errors.Add("--iron должно быть 0..100.");
        if (GoldPercent < 0 || GoldPercent > 100)
            errors.Add("--gold должно быть 0..100.");
        if (Span.Count <= 0)
            errors.Add("Пустой диапазон чанков.");

        if (BaseHeight <= WaterLevel && EffectiveAmplitude > 0)
            warnings.Add("Базовая высота (" + BaseHeight + ") не выше уровня воды (" + WaterLevel
                         + "): рельеф окажется под водой.");
    }
}

/// <summary>Data of one "Красивый мир" preset, copied verbatim from the old MainForm buttons.</summary>
public sealed record TerrainPreset(
    string Name,
    int BaseHeight,
    int Amplitude,
    double Frequency,
    int FadeWidth,
    int WaterLevel,
    int CoalPercent,
    int IronPercent,
    int GoldPercent,
    int RiverDepth);

public static class TerrainPresets
{
    public static readonly TerrainPreset SnowyMountains = new("Снежные горы", 30, 55, 0.04, 10, 0, 1, 1, 1, 5);
    public static readonly TerrainPreset Standard = new("Стандарт", 20, 15, 0.05, 8, 0, 30, 20, 10, 5);
    public static readonly TerrainPreset Islands = new("Острова", 5, 20, 0.04, 8, 15, 5, 5, 3, 4);
    public static readonly TerrainPreset Fields = new("Поля", 10, 2, 0.1, 4, 0, 30, 20, 10, 3);

    public static readonly TerrainPreset[] All = { SnowyMountains, Standard, Islands, Fields };

    /// <summary>Defaults of the old tabs: terrain/fields = "Стандарт", beautiful = "Снежные горы".</summary>
    public static TerrainPreset DefaultFor(GenerationMode mode)
        => mode == GenerationMode.Beautiful ? SnowyMountains : Standard;

    /// <summary>Exact name first, then a case-insensitive match; null when unknown.</summary>
    public static TerrainPreset? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        string trimmed = name.Trim();
        foreach (TerrainPreset preset in All)
        {
            if (string.Equals(preset.Name, trimmed, StringComparison.Ordinal))
                return preset;
        }

        foreach (TerrainPreset preset in All)
        {
            if (string.Equals(preset.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                return preset;
        }

        return null;
    }

    public static string Names => string.Join(", ", All.Select(p => "\"" + p.Name + "\""));
}

/// <summary>
/// Short alias of <see cref="TerrainPresets"/> for the UI service contract
/// (ui-contracts: IReadOnlyList&lt;TerrainPreset&gt; Presets). UI must not hardcode values.
/// </summary>
public static class Presets
{
    public static IReadOnlyList<TerrainPreset> All => TerrainPresets.All;
    public static TerrainPreset DefaultFor(GenerationMode mode) => TerrainPresets.DefaultFor(mode);
    public static TerrainPreset? Find(string? name) => TerrainPresets.Find(name);
    public static string Names => TerrainPresets.Names;
}

/// <summary>
/// Port of MainForm.GenerateChunk. This is one of the only two places allowed to build a local
/// 32768-block array (the other is relight) and to pack 5-byte runs.
/// </summary>
public static class WorldGenerator
{
    // Block ids come from BlockCatalog only (FormsOldChunkBuilder is the source of truth).
    public const ushort Air = 1;
    public const ushort Grass = 3;
    public const ushort Dirt = 7;
    public const ushort Stone = 8;
    public const ushort Sand = 9;
    public const ushort Water = 10;
    public const ushort Snow = 11;
    public const ushort Gold = 12;
    public const ushort Coal = 21;
    public const ushort Iron = 57;

    internal sealed class GenParams
    {
        public int BaseH;
        public int Amp;
        public int Water;
        public int Fade;
        public int Flat;
        public int Seed;
        public int RiverDepth;
        public int Coal;
        public int Iron;
        public int Gold;
        public double Freq;
        public bool Waterfall;
        public bool Beautiful;
        public byte Sun;
        public SimpleNoise Noise = null!;
        public SimpleNoise Ore = null!;
        public SimpleNoise River = null!;

        public static GenParams From(GenerationRequest request)
        {
            var p = new GenParams
            {
                BaseH = request.BaseHeight,
                Amp = request.EffectiveAmplitude,
                Water = request.WaterLevel,
                Fade = request.FadeWidth,
                Flat = request.FlatHeight,
                Seed = request.Seed,
                RiverDepth = request.RiverDepth,
                Coal = request.CoalPercent,
                Iron = request.IronPercent,
                Gold = request.GoldPercent,
                Freq = request.Frequency,
                Waterfall = request.Waterfalls,
                Beautiful = request.Beautiful,
                Sun = (byte)Math.Clamp(request.SunLevel, 0, 15)
            };
            p.Noise = new SimpleNoise(p.Seed);
            p.Ore = new SimpleNoise(p.Seed + 3000);
            p.River = new SimpleNoise(p.Seed + 1000);
            return p;
        }
    }

    /// <summary>Builds the .chunk payload (5-byte runs) of one chunk from a local 32768 array.</summary>
    public static byte[] BuildChunk(GenerationRequest request, int cx, int cy, int cz)
    {
        GenParams p = GenParams.From(request);
        ChunkSpan span = request.Span;
        var blocks = new (ushort Id, byte Data)[ChunkFiles.TotalBlocks];

        int wx = cx * 32, wy = cy * 32, wz = cz * 32;
        var heights = new int[32, 32];
        var isRiver = new bool[32, 32];
        var isFall = new bool[32, 32];
        var rnd = new Random(p.Seed + cx * 1000 + cz);

        for (int lx = 0; lx < 32; lx++)
        {
            for (int lz = 0; lz < 32; lz++)
            {
                int gx = wx + lx, gz = wz + lz;
                ComputeSurface(p, span, gx, gz, out int surf, out bool river);
                heights[lx, lz] = surf;
                isRiver[lx, lz] = river;
            }
        }

        if (p.Waterfall)
        {
            for (int lx = 1; lx < 31; lx++)
            {
                for (int lz = 1; lz < 31; lz++)
                {
                    int d = Math.Max(Math.Abs(heights[lx - 1, lz] - heights[lx + 1, lz]),
                        Math.Abs(heights[lx, lz - 1] - heights[lx, lz + 1]));
                    if (d > 6 && heights[lx, lz] > p.Water + 5)
                        isFall[lx, lz] = true;
                }
            }
        }

        for (int lx = 0; lx < 32; lx++)
        {
            for (int lz = 0; lz < 32; lz++)
            {
                int gx = wx + lx, gz = wz + lz;
                int surf = heights[lx, lz];
                for (int ly = 0; ly < 32; ly++)
                {
                    int gy = wy + ly;
                    int idx = ly + lz * 32 + lx * 1024;
                    if (gy >= surf)
                    {
                        if (gy < p.Water)
                            blocks[idx] = (Water, 0);
                        else if (isRiver[lx, lz] && gy < surf + p.RiverDepth)
                            blocks[idx] = (Water, 0);
                        else
                            blocks[idx] = (Air, p.Sun);
                    }
                    else if (gy == surf - 1)
                    {
                        blocks[idx] = (TopBlock(p, surf, isRiver[lx, lz]), p.Sun);
                    }
                    else if (gy >= surf - 4)
                    {
                        blocks[idx] = (Dirt, p.Sun);
                    }
                    else
                    {
                        blocks[idx] = (Stone, p.Sun);
                        double ov = p.Ore.Noise2D(gx * 0.1 + ly * 0.05, gz * 0.1);
                        int ch = rnd.Next(100);
                        if (ch < p.Gold && ov > 0.3)
                            blocks[idx] = (Gold, p.Sun);
                        else if (ch < p.Gold + p.Iron && ov > 0.1)
                            blocks[idx] = (Iron, p.Sun);
                        else if (ch < p.Gold + p.Iron + p.Coal)
                            blocks[idx] = (Coal, p.Sun);
                    }

                    if (isFall[lx, lz] && gy < surf && gy >= surf - 15 && gy >= p.Water && blocks[idx].Id == Air)
                        blocks[idx] = (Water, 0);
                }
            }
        }

        return ChunkRle.Pack(blocks);
    }

    /// <summary>Top solid block of a column (the block at gy == surf - 1 in GenerateChunk).</summary>
    internal static ushort TopBlock(GenParams p, int surf, bool river)
    {
        bool snow = p.Amp >= 50 && surf - 1 > p.BaseH + p.Amp * 0.7;
        if (snow)
            return Snow;
        return river || surf <= p.Water + 2 ? Sand : Grass;
    }

    /// <summary>
    /// Same surface formula as BuildChunk (fade, beautiful smoothing, rivers). Used by the
    /// read-only heightmap/2D-3D previews and by the generator itself.
    /// </summary>
    internal static void ComputeSurface(GenParams p, ChunkSpan span, int gx, int gz, out int surf, out bool river)
    {
        int dist = Math.Min(Math.Min(gx - span.OriginX, span.LastX - gx), Math.Min(gz - span.OriginZ, span.LastZ - gz));
        double blend = p.Fade > 0 && dist < p.Fade ? (double)dist / p.Fade : 1.0;
        double h = p.Noise.FractalNoise(gx, gz, 4, p.Freq, p.Amp);
        if (p.Beautiful)
        {
            double h2 = p.Noise.FractalNoise(gx * 0.5, gz * 0.5, 2, p.Freq * 0.5, p.Amp * 0.5);
            h = (h + h2) * 0.5;
        }

        surf = (int)((p.BaseH + (int)h) * blend + p.Flat * (1.0 - blend));
        river = false;
        if (p.Beautiful)
        {
            double rv = p.River.FractalNoise(gx * 0.3, gz * 0.3, 3, 0.08, 1.0);
            if (rv < -0.3 && surf > p.Water + 2)
            {
                river = true;
                surf -= p.RiverDepth;
            }
        }
    }

    /// <summary>
    /// Read-only heightmap: no file writes and no 32768 array. The sample step keeps the
    /// background preview light; cancellation is checked once per row.
    /// </summary>
    public static Heightmap SampleHeightmap(GenerationRequest request, int step = 1, CancellationToken cancellationToken = default)
    {
        if (step < 1)
            step = 1;

        GenParams p = GenParams.From(request);
        ChunkSpan span = request.Span;
        int width = (span.LastX - span.OriginX) / step + 1;
        int depth = (span.LastZ - span.OriginZ) / step + 1;
        var surface = new int[width * depth];
        var top = new ushort[width * depth];
        int minY = int.MaxValue;
        int maxY = int.MinValue;

        for (int xi = 0; xi < width; xi++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int gx = span.OriginX + xi * step;
            for (int zi = 0; zi < depth; zi++)
            {
                int gz = span.OriginZ + zi * step;
                ComputeSurface(p, span, gx, gz, out int surf, out bool river);
                int index = xi * depth + zi;
                surface[index] = surf;
                top[index] = TopBlock(p, surf, river);
                if (surf < minY)
                    minY = surf;
                if (surf > maxY)
                    maxY = surf;
            }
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
            WaterLevel = request.WaterLevel,
            SurfaceY = surface,
            TopBlockId = top
        };
    }
}

/// <summary>Result of WorldGenerator.SampleHeightmap. Purely data, safe to hand to the UI thread.</summary>
public sealed class Heightmap
{
    public int OriginX { get; init; }
    public int OriginY { get; init; }
    public int OriginZ { get; init; }
    public int LastX { get; init; }
    public int LastY { get; init; }
    public int LastZ { get; init; }
    public int Width { get; init; }
    public int Depth { get; init; }
    public int Step { get; init; } = 1;

    /// <summary>Lowest sampled surface Y (not the chunk span bottom).</summary>
    public int MinY { get; init; }

    /// <summary>Highest sampled surface Y (not the chunk span top).</summary>
    public int MaxY { get; init; }
    public int WaterLevel { get; init; }

    /// <summary>
    /// True when the UI should tint columns below <see cref="WaterLevel"/> (a global sea level).
    /// Script previews have no sea level and set this to false.
    /// </summary>
    public bool WaterLevelTint { get; init; } = true;

    /// <summary>Surface height (the first air Y) per sample; index = x * Depth + z.</summary>
    public int[] SurfaceY { get; init; } = Array.Empty<int>();

    /// <summary>Id of the block at SurfaceY - 1 (Grass/Sand/Snow) per sample, same indexing.</summary>
    public ushort[] TopBlockId { get; init; } = Array.Empty<ushort>();

    public int Index(int x, int z) => x * Depth + z;
}
