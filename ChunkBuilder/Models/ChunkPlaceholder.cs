using System.Globalization;

namespace ChunkBuilder.Models;

// ВРЕМЕННАЯ ЗАГЛУШКА. После появления ChunkBuilder.Core (этап 1 бэкенда)
// добавить ProjectReference и удалить этот файл целиком.
public static class ChunkFiles
{
    public const int Size = 32;
    public const int TotalBlocks = Size * Size * Size;
    public static int ChunkIndex(int world) => world >> 5;
    public static string RegionName(int cx, int cy, int cz) => (cx >> 4) + "_" + (cy >> 4) + "_" + (cz >> 4);
    public static string ChunkName(int cx, int cy, int cz) => cx + "_" + cy + "_" + cz + ".chunk";

    public static string WriteFilled(string worldRoot, int cx, int cy, int cz, ushort id, byte data)
    {
        string dir = Path.Combine(worldRoot, RegionName(cx, cy, cz));
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        else
        {
            string dummy = Path.Combine(dir, "dummy");
            Directory.CreateDirectory(dummy);
            Directory.Delete(dummy);
        }
        string full = Path.Combine(dir, ChunkName(cx, cy, cz));
        using var w = new BinaryWriter(File.Open(full, FileMode.Create));
        w.Write((ushort)1);
        w.Write((ushort)TotalBlocks);
        w.Write(id);
        w.Write(data);
        return full;
    }
}

public readonly record struct HudPoint(int ScreenX, int ScreenY, int ScreenZ)
{
    public int WorldX => ScreenX;
    public int WorldY => ScreenZ;
    public int WorldZ => ScreenY;
    public int ChunkX => ChunkFiles.ChunkIndex(WorldX);
    public int ChunkY => ChunkFiles.ChunkIndex(WorldY);
    public int ChunkZ => ChunkFiles.ChunkIndex(WorldZ);

    public static bool TryParse(string? text, out HudPoint point, out string error)
    {
        point = default;
        if (string.IsNullOrWhiteSpace(text))
        { error = "Введите координаты как на счетчике FPS: (X, Y, Z)."; return false; }
        string cleaned = text.Trim();
        if (cleaned.StartsWith('(') && cleaned.EndsWith(')'))
            cleaned = cleaned.Substring(1, cleaned.Length - 2);
        string[] parts = cleaned.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
            parts = cleaned.Split(new[] { ' ', '\t' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
        { error = "Нужны три числа, как на счетчике FPS: (X, Y, Z)."; return false; }
        int[] v = new int[3];
        for (int i = 0; i < 3; i++)
        {
            string t = parts[i].Trim();
            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i]))
                continue;
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
                && !double.IsNaN(d) && !double.IsInfinity(d))
            {
                double r = Math.Round(d, MidpointRounding.AwayFromZero);
                if (r < int.MinValue || r > int.MaxValue) { error = "Не получилось прочитать число \"" + parts[i] + "\"."; return false; }
                v[i] = (int)r;
                continue;
            }
            error = "Не получилось прочитать число \"" + parts[i] + "\".";
            return false;
        }
        point = new HudPoint(v[0], v[1], v[2]);
        error = "";
        return true;
    }
}

public readonly record struct ChunkSpan(int Cx0, int Cy0, int Cz0, int Cx1, int Cy1, int Cz1)
{
    public const long MaxChunks = 8192;
    public static ChunkSpan Between(HudPoint a, HudPoint b) => new(
        ChunkFiles.ChunkIndex(Math.Min(a.WorldX, b.WorldX)),
        ChunkFiles.ChunkIndex(Math.Min(a.WorldY, b.WorldY)),
        ChunkFiles.ChunkIndex(Math.Min(a.WorldZ, b.WorldZ)),
        ChunkFiles.ChunkIndex(Math.Max(a.WorldX, b.WorldX)),
        ChunkFiles.ChunkIndex(Math.Max(a.WorldY, b.WorldY)),
        ChunkFiles.ChunkIndex(Math.Max(a.WorldZ, b.WorldZ)));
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
            for (int cy = Cy0; cy <= Cy1; cy++)
                for (int cz = Cz0; cz <= Cz1; cz++)
                    yield return (cx, cy, cz);
    }
}

public readonly record struct BlockEntry(ushort Id, string Name, string Field, string Label)
{
    public override string ToString() => Label + " (Name: " + Name + ") (Type: " + Field + ") (ID: " + Id + ")";
}

public static class BlockCatalog
{
    // ЗАГЛУШКА: на этапе 1 заменить полным BlockCatalog.cs (559 записей, 0..558) из FormsOldChunkBuilder.
    public static readonly BlockEntry[] All =
    {
        new(0, "Unknown", "None", "Неизвестно"),
        new(1, "Air", "None", "Воздух"),
        new(3, "Sod", "Grass", "Трава"),
        new(7, "Dirt", "Dirt", "Земля"),
        new(8, "Rock", "Rock", "Камень"),
        new(9, "Sand", "Sand", "Песок"),
        new(10, "Water", "Water", "Вода"),
        new(11, "Snow", "Snow", "Снег"),
        new(22, "Lava", "Lava", "Лава"),
        new(29, "Torch", "Torch", "Факел"),
        new(72, "Safebox", "Container", "Сундук"),
        new(79, "AntiqueSpawner", "Spawner", "Спавнер"),
        new(150, "Sign", "Sign", "Табличка"),
    };
}

public readonly record struct AirLight(int Data, string Name)
{
    public override string ToString() => Name;
}

public static class AirLights
{
    // ЗАГЛУШКА: имена 6..11 временные. На этапе 1 заменить полным AirLights.cs из FormsOldChunkBuilder.
    public static readonly AirLight[] All =
    {
        new(0, "CAVE"), new(1, "SUN"), new(2, "HELL"), new(3, "UNDER"), new(4, "MOON"), new(5, "SPACE"),
        new(6, "LIGHT_6"), new(7, "LIGHT_7"), new(8, "LIGHT_8"), new(9, "LIGHT_9"), new(10, "LIGHT_10"),
        new(11, "LIGHT_11"), new(12, "SPACE_AMBER"),
    };
}