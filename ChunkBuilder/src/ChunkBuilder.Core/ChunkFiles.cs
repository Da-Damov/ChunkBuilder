using System.Globalization;
using System.Text;

namespace ChunkBuilder;

/// <summary>
/// Same chunk layout as the game.
/// Chunk is 32x32x32. File name is cx_cy_cz.chunk inside region dx_dy_dz, where d = c &gt;&gt; 4.
/// Body is the run-length encoding from ChunkPersistence.Serialize: ushort run count, then
/// ushort length, ushort block id, byte data for each run. A solid chunk is one run of 32768.
/// </summary>
public static class ChunkFiles
{
    public const int LogSize = 5;
    public const int Size = 1 << LogSize;
    public const int TotalBlocks = Size * Size * Size;

    public static int ChunkIndex(int world) => world >> LogSize;

    public static string RegionName(int cx, int cy, int cz)
    {
        int dx = cx >> 4;
        int dy = cy >> 4;
        int dz = cz >> 4;
        return dx + "_" + dy + "_" + dz;
    }

    public static string ChunkName(int cx, int cy, int cz)
        => cx + "_" + cy + "_" + cz + ".chunk";

    public static string ChunkPath(string worldRoot, int cx, int cy, int cz)
        => Path.Combine(worldRoot, RegionName(cx, cy, cz), ChunkName(cx, cy, cz));

    public static bool TryParseChunkName(string fileName, out int cx, out int cy, out int cz)
    {
        cx = 0;
        cy = 0;
        cz = 0;
        fileName = Path.GetFileName(fileName);
        if (!fileName.EndsWith(".chunk", StringComparison.OrdinalIgnoreCase))
            return false;
        string stem = fileName[..^".chunk".Length];
        string[] parts = stem.Split('_');
        if (parts.Length != 3)
            return false;
        return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out cx)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out cy)
               && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out cz);
    }

    /// <summary>dummy-touch before writing into an existing region, exactly like WriteFilled.</summary>
    public static void PrepareWrite(string worldRoot, string relativePath)
    {
        string name = Path.GetFileName(relativePath);
        if (TryParseChunkName(name, out int cx, out int cy, out int cz))
        {
            EnsureRegion(worldRoot, cx, cy, cz);
            return;
        }

        if (name.EndsWith(".chest", StringComparison.OrdinalIgnoreCase)
            && ChestFile.TryParseChestName(name, out int gx, out int gy, out int gz))
            EnsureRegion(worldRoot, ChunkIndex(gx), ChunkIndex(gy), ChunkIndex(gz));
    }

    public static List<ChunkMove> PlanCopy(HudPoint sourceFrom, HudPoint sourceTo, HudPoint destination)
    {
        long shiftX = (long)destination.ChunkX - sourceFrom.ChunkX;
        long shiftY = (long)destination.ChunkY - sourceFrom.ChunkY;
        long shiftZ = (long)destination.ChunkZ - sourceFrom.ChunkZ;
        var plan = new List<ChunkMove>();
        foreach ((int cx, int cy, int cz) in ChunkSpan.Between(sourceFrom, sourceTo).Enumerate())
        {
            long dx = cx + shiftX;
            long dy = cy + shiftY;
            long dz = cz + shiftZ;
            if (dx < int.MinValue || dx > int.MaxValue || dy < int.MinValue || dy > int.MaxValue || dz < int.MinValue || dz > int.MaxValue)
                throw new InvalidOperationException("Координаты копии выходят за пределы чанка.");
            plan.Add(new ChunkMove(cx, cy, cz, (int)dx, (int)dy, (int)dz));
        }

        return plan;
    }

    public static ChunkCopyResult Copy(string sourceRoot, string destinationRoot, ChunkMove move, out string destinationFile)
    {
        string source = ChunkPath(sourceRoot, move.SourceX, move.SourceY, move.SourceZ);
        destinationFile = ChunkPath(destinationRoot, move.DestX, move.DestY, move.DestZ);
        if (!File.Exists(source))
            return ChunkCopyResult.Missing;

        string sourceFull = Path.GetFullPath(source);
        string destinationFull = Path.GetFullPath(destinationFile);
        if (string.Equals(sourceFull, destinationFull, StringComparison.OrdinalIgnoreCase))
            return ChunkCopyResult.SameFile;

        byte[] bytes = File.ReadAllBytes(source);
        EnsureRegion(destinationRoot, move.DestX, move.DestY, move.DestZ);
        File.WriteAllBytes(destinationFull, bytes);
        return ChunkCopyResult.Copied;
    }

    public static void CopyAll(string sourceRoot, string destinationRoot, IReadOnlyList<ChunkMove> plan, out int copied, out int missing, out int same, List<string> written)
    {
        copied = 0;
        missing = 0;
        same = 0;
        var pending = new List<(ChunkMove move, byte[] bytes, string destination)>();
        foreach (ChunkMove move in plan)
        {
            string source = ChunkPath(sourceRoot, move.SourceX, move.SourceY, move.SourceZ);
            string destination = ChunkPath(destinationRoot, move.DestX, move.DestY, move.DestZ);
            if (!File.Exists(source))
            {
                missing++;
                continue;
            }

            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            {
                same++;
                continue;
            }

            pending.Add((move, File.ReadAllBytes(source), destination));
        }

        foreach ((ChunkMove move, byte[] bytes, string destination) in pending)
        {
            EnsureRegion(destinationRoot, move.DestX, move.DestY, move.DestZ);
            File.WriteAllBytes(destination, bytes);
            copied++;
            written.Add(destination);
        }
    }

    public static void EnsureRegion(string worldRoot, int cx, int cy, int cz)
    {
        string path = Path.Combine(worldRoot, RegionName(cx, cy, cz));
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
            return;
        }

        string dummy = Path.Combine(path, "dummy");
        Directory.CreateDirectory(dummy);
        Directory.Delete(dummy);
    }

    public static byte[] CreatePayload(ushort id, byte data)
    {
        using var stream = new MemoryStream(7);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)1);
        writer.Write((ushort)TotalBlocks);
        writer.Write(id);
        writer.Write(data);
        writer.Flush();
        return stream.ToArray();
    }

    public static string WriteFilled(string worldRoot, int cx, int cy, int cz, ushort id, byte data)
    {
        EnsureRegion(worldRoot, cx, cy, cz);
        string full = ChunkPath(worldRoot, cx, cy, cz);
        using var binWriter = new BinaryWriter(File.Open(full, FileMode.Create));
        binWriter.Write((ushort)1);
        binWriter.Write((ushort)TotalBlocks);
        binWriter.Write(id);
        binWriter.Write(data);
        return full;
    }
}

/// <summary>
/// Coordinates in the same order HUDFPS prints them.
/// The counter swaps Unity Y and Z, so the screen shows (world X, world Z, world Y).
/// </summary>
public readonly record struct HudPoint(int ScreenX, int ScreenY, int ScreenZ)
{
    public int WorldX => ScreenX;
    public int WorldY => ScreenZ;
    public int WorldZ => ScreenY;

    /// <summary>World XYZ (for example last.pos) → HUD screen (X, Z, Y).</summary>
    public static HudPoint FromWorld(int worldX, int worldY, int worldZ)
        => new(worldX, worldZ, worldY);

    public int ChunkX => ChunkFiles.ChunkIndex(WorldX);
    public int ChunkY => ChunkFiles.ChunkIndex(WorldY);
    public int ChunkZ => ChunkFiles.ChunkIndex(WorldZ);

    public static bool TryParse(string? text, out HudPoint point, out string error)
    {
        point = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Введите координаты как на счетчике FPS: (X, Z, Y), второе — глубина Z, третье — высота Y.";
            return false;
        }

        string cleaned = text.Trim();
        if (cleaned.StartsWith('(') && cleaned.EndsWith(')'))
            cleaned = cleaned.Substring(1, cleaned.Length - 2);

        string[] parts = cleaned.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            parts = cleaned.Split(new[] { ' ', '\t' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        if (parts.Length != 3)
        {
            error = "Нужны три числа, как на счетчике FPS: (X, Z, Y), второе — глубина Z, третье — высота Y.";
            return false;
        }

        var values = new int[3];
        for (int i = 0; i < 3; i++)
        {
            if (!TryParseComponent(parts[i], out values[i]))
            {
                error = "Не получилось прочитать число \"" + parts[i] + "\".";
                return false;
            }
        }

        point = new HudPoint(values[0], values[1], values[2]);
        error = "";
        return true;
    }

    static bool TryParseComponent(string text, out int value)
    {
        text = text.Trim();
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            && !double.IsNaN(number)
            && !double.IsInfinity(number))
        {
            double rounded = Math.Round(number, MidpointRounding.AwayFromZero);
            if (rounded < int.MinValue || rounded > int.MaxValue)
            {
                value = 0;
                return false;
            }

            value = (int)rounded;
            return true;
        }

        value = 0;
        return false;
    }
}

public readonly record struct ChunkMove(int SourceX, int SourceY, int SourceZ, int DestX, int DestY, int DestZ);

public enum ChunkCopyResult
{
    Copied,
    Missing,
    SameFile
}

public readonly record struct ChunkSpan(int Cx0, int Cy0, int Cz0, int Cx1, int Cy1, int Cz1)
{
    public const long MaxChunks = 8192;

    public static ChunkSpan Between(HudPoint a, HudPoint b)
    {
        int worldX0 = Math.Min(a.WorldX, b.WorldX);
        int worldY0 = Math.Min(a.WorldY, b.WorldY);
        int worldZ0 = Math.Min(a.WorldZ, b.WorldZ);
        int worldX1 = Math.Max(a.WorldX, b.WorldX);
        int worldY1 = Math.Max(a.WorldY, b.WorldY);
        int worldZ1 = Math.Max(a.WorldZ, b.WorldZ);

        return new ChunkSpan(
            ChunkFiles.ChunkIndex(worldX0),
            ChunkFiles.ChunkIndex(worldY0),
            ChunkFiles.ChunkIndex(worldZ0),
            ChunkFiles.ChunkIndex(worldX1),
            ChunkFiles.ChunkIndex(worldY1),
            ChunkFiles.ChunkIndex(worldZ1));
    }

    public long Count => (long)(Cx1 - Cx0 + 1) * (Cy1 - Cy0 + 1) * (Cz1 - Cz0 + 1);

    public int OriginX => Cx0 * ChunkFiles.Size;
    public int OriginY => Cy0 * ChunkFiles.Size;
    public int OriginZ => Cz0 * ChunkFiles.Size;
    public int LastX => Cx1 * ChunkFiles.Size + ChunkFiles.Size - 1;
    public int LastY => Cy1 * ChunkFiles.Size + ChunkFiles.Size - 1;
    public int LastZ => Cz1 * ChunkFiles.Size + ChunkFiles.Size - 1;

    public IEnumerable<(int cx, int cy, int cz)> Enumerate()
    {
        for (int cx = Cx0; cx <= Cx1; cx++)
        {
            for (int cy = Cy0; cy <= Cy1; cy++)
            {
                for (int cz = Cz0; cz <= Cz1; cz++)
                    yield return (cx, cy, cz);
            }
        }
    }
}
