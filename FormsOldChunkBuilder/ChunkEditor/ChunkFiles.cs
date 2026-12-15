using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ChunkEditor
{
    public struct BlockLight
    {
        public byte R, G, B, S;

        public BlockLight(byte r, byte g, byte b, byte s)
        {
            R = r; G = g; B = b; S = s;
        }

        public static BlockLight SUN => new BlockLight(0, 0, 0, 15);
        public static BlockLight DARK => new BlockLight(0, 0, 0, 0);
    }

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
        {
            return Path.Combine(worldRoot, RegionName(cx, cy, cz), ChunkName(cx, cy, cz));
        }

        public static byte[] CreatePayload(ushort id, byte data)
        {
            using var stream = new MemoryStream(7);
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write((ushort)1);
            writer.Write((ushort)TotalBlocks);
            writer.Write(id);
            writer.Write(data);
            writer.Flush();
            return stream.ToArray();
        }

        public static byte[] PackRLEWithLight((ushort id, byte data)[] blocks, BlockLight[] lights)
        {
            if (blocks == null || blocks.Length == 0)
                return new byte[] { 0, 0 };

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            int runs = 0;
            ushort curId = blocks[0].id;
            byte curData = blocks[0].data;
            byte curLight = lights[0].S;
            int curLen = 1;

            for (int i = 1; i < blocks.Length; i++)
            {
                if (blocks[i].id == curId && blocks[i].data == curData &&
                    lights[i].S == curLight && curLen < ushort.MaxValue)
                {
                    curLen++;
                }
                else
                {
                    runs++;
                    bw.Write((ushort)curLen);
                    bw.Write(curId);
                    bw.Write(curData);
                    bw.Write(curLight);
                    curId = blocks[i].id;
                    curData = blocks[i].data;
                    curLight = lights[i].S;
                    curLen = 1;
                }
            }

            runs++;
            bw.Write((ushort)curLen);
            bw.Write(curId);
            bw.Write(curData);
            bw.Write(curLight);

            using var outMs = new MemoryStream();
            using var outBw = new BinaryWriter(outMs);
            outBw.Write((ushort)runs);
            outBw.Write(ms.ToArray());
            return outMs.ToArray();
        }

        public static byte[] CreatePayloadWithLight(
            (ushort id, byte data)[] blocks,
            BlockLight[] lights)
        {
            return PackRLEWithLight(blocks, lights);
        }

        public static string WriteFilled(string worldRoot, int cx, int cy, int cz, ushort id, byte data)
        {
            string path = Path.Combine(worldRoot, RegionName(cx, cy, cz));
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
            string full = Path.Combine(path, ChunkName(cx, cy, cz));

            var blocks = new (ushort id, byte data)[TotalBlocks];
            for (int i = 0; i < TotalBlocks; i++)
                blocks[i] = (id, data);

            var lights = new BlockLight[TotalBlocks];
            for (int i = 0; i < TotalBlocks; i++)
                lights[i] = BlockLight.SUN;

            byte[] payload = PackRLEWithLight(blocks, lights);
            File.WriteAllBytes(full, payload);
            return full;
        }

        public static bool TryReadChunk(string worldRoot, int cx, int cy, int cz, out byte[] payload, out string error)
        {
            payload = Array.Empty<byte>();
            error = "";
            string path = Path.Combine(worldRoot, RegionName(cx, cy, cz), ChunkName(cx, cy, cz));
            if (!File.Exists(path))
            {
                error = "Файл не найден: " + path;
                return false;
            }
            try
            {
                long size = new FileInfo(path).Length;
                if (size < 4)
                {
                    error = "Файл слишком маленький: " + size + " байт";
                    return false;
                }
                payload = File.ReadAllBytes(path);
                return true;
            }
            catch (Exception ex)
            {
                error = "Ошибка чтения: " + ex.Message;
                return false;
            }
        }

        public static void WriteChunk(string worldRoot, int cx, int cy, int cz, byte[] payload)
        {
            string path = Path.Combine(worldRoot, RegionName(cx, cy, cz));
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
            File.WriteAllBytes(Path.Combine(path, ChunkName(cx, cy, cz)), payload);
        }

        public static (ushort id, byte data)[] UnpackRLE(byte[] payload)
        {
            var blocks = new (ushort id, byte data)[TotalBlocks];
            if (payload == null || payload.Length < 4)
                return blocks;

            using var br = new BinaryReader(new MemoryStream(payload));
            int runCount = br.ReadUInt16();
            int idx = 0;

            for (int r = 0; r < runCount && idx < TotalBlocks; r++)
            {
                if (br.BaseStream.Position + 5 > br.BaseStream.Length)
                    break;
                int length = br.ReadUInt16();
                ushort id = br.ReadUInt16();
                byte data = br.ReadByte();

                if (id > 500)
                    continue;

                for (int i = 0; i < length && idx < TotalBlocks; i++)
                    blocks[idx++] = (id, data);
            }
            return blocks;
        }

        public static ((ushort id, byte data)[] blocks, BlockLight[] lights) UnpackRLEWithLight(byte[] payload)
        {
            var blocks = new (ushort id, byte data)[TotalBlocks];
            var lights = new BlockLight[TotalBlocks];

            if (payload == null || payload.Length < 4)
                return (blocks, lights);

            using var br = new BinaryReader(new MemoryStream(payload));

            int runCount = br.ReadUInt16();
            int idx = 0;

            for (int r = 0; r < runCount && idx < TotalBlocks; r++)
            {
                if (br.BaseStream.Position + 5 > br.BaseStream.Length)
                    break;

                int length = br.ReadUInt16();
                ushort id = br.ReadUInt16();
                byte data = br.ReadByte();

                byte lightValue = 0;
                if (br.BaseStream.Position < br.BaseStream.Length)
                    lightValue = br.ReadByte();

                BlockLight light = new BlockLight(0, 0, 0, lightValue);

                for (int i = 0; i < length && idx < TotalBlocks; i++)
                {
                    blocks[idx] = (id, data);
                    lights[idx] = light;
                    idx++;
                }
            }

            return (blocks, lights);
        }

        public static byte[] PackRLE((ushort id, byte data)[] blocks)
        {
            if (blocks == null || blocks.Length == 0)
                return new byte[] { 0, 0 };

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            int runs = 0;
            ushort curId = blocks[0].id;
            byte curData = blocks[0].data;
            int curLen = 1;

            for (int i = 1; i < blocks.Length; i++)
            {
                if (blocks[i].id == curId && blocks[i].data == curData && curLen < ushort.MaxValue)
                    curLen++;
                else
                {
                    runs++;
                    bw.Write((ushort)curLen);
                    bw.Write(curId);
                    bw.Write(curData);
                    curId = blocks[i].id;
                    curData = blocks[i].data;
                    curLen = 1;
                }
            }

            runs++;
            bw.Write((ushort)curLen);
            bw.Write(curId);
            bw.Write(curData);

            using var outMs = new MemoryStream();
            using var outBw = new BinaryWriter(outMs);
            outBw.Write((ushort)runs);
            outBw.Write(ms.ToArray());
            return outMs.ToArray();
        }

        public static byte[] PackLightRLE(BlockLight[] lights)
        {
            if (lights == null || lights.Length == 0)
                return new byte[] { 0, 0 };

            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);

            int runs = 0;
            byte curSky = lights[0].S;
            int curLen = 1;

            for (int i = 1; i < lights.Length; i++)
            {
                if (lights[i].S == curSky && curLen < ushort.MaxValue)
                    curLen++;
                else
                {
                    runs++;
                    bw.Write((ushort)curLen);
                    bw.Write(curSky);
                    curSky = lights[i].S;
                    curLen = 1;
                }
            }

            runs++;
            bw.Write((ushort)curLen);
            bw.Write(curSky);

            using var outMs = new MemoryStream();
            using var outBw = new BinaryWriter(outMs);
            outBw.Write((ushort)runs);
            outBw.Write(ms.ToArray());
            return outMs.ToArray();
        }

        public static void SetBlocksBatch(string worldRoot, List<(int x, int y, int z, ushort id, byte data)> batch)
        {
            var byChunk = new Dictionary<(int cx, int cy, int cz), List<(int lx, int ly, int lz, ushort id, byte data)>>();
            foreach (var (x, y, z, id, data) in batch)
            {
                var key = (ChunkIndex(x), ChunkIndex(y), ChunkIndex(z));
                if (!byChunk.TryGetValue(key, out var list))
                {
                    list = new List<(int, int, int, ushort, byte)>();
                    byChunk[key] = list;
                }
                list.Add((x & 31, y & 31, z & 31, id, data));
            }

            foreach (var kv in byChunk)
            {
                var (cx, cy, cz) = kv.Key;
                string path = Path.Combine(worldRoot, RegionName(cx, cy, cz));
                if (!Directory.Exists(path))
                    Directory.CreateDirectory(path);
                string full = Path.Combine(path, ChunkName(cx, cy, cz));
                byte[] payload = File.Exists(full) ? File.ReadAllBytes(full) : CreatePayload(0, 0);
                var blocks = UnpackRLE(payload);

                foreach (var (lx, ly, lz, id, data) in kv.Value)
                {
                    int idx = lx + ly * Size + lz * Size * Size;
                    if (idx >= 0 && idx < TotalBlocks)
                        blocks[idx] = (id, data);
                }
                File.WriteAllBytes(full, PackRLE(blocks));
            }
        }

        public static List<(int cx, int cy, int cz, string sourcePath, string destPath)> PlanCopy(
            string sourceWorld, string destWorld,
            int cx0, int cy0, int cz0, int cx1, int cy1, int cz1)
        {
            var plan = new List<(int, int, int, string, string)>();
            for (int cx = cx0; cx <= cx1; cx++)
                for (int cy = cy0; cy <= cy1; cy++)
                    for (int cz = cz0; cz <= cz1; cz++)
                    {
                        string sourcePath = ChunkPath(sourceWorld, cx, cy, cz);
                        if (File.Exists(sourcePath))
                        {
                            string destPath = ChunkPath(destWorld, cx, cy, cz);
                            plan.Add((cx, cy, cz, sourcePath, destPath));
                        }
                    }
            return plan;
        }

        public static int CopyAll(List<(int cx, int cy, int cz, string sourcePath, string destPath)> plan)
        {
            int copied = 0;
            foreach (var (cx, cy, cz, sourcePath, destPath) in plan)
            {
                string destDir = Path.GetDirectoryName(destPath);
                if (!Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                File.Copy(sourcePath, destPath, true);
                copied++;
            }
            return copied;
        }

        public static int MoveAll(List<(int cx, int cy, int cz, string sourcePath, string destPath)> plan)
        {
            int moved = 0;
            foreach (var (cx, cy, cz, sourcePath, destPath) in plan)
            {
                string destDir = Path.GetDirectoryName(destPath);
                if (!Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                File.Move(sourcePath, destPath);
                moved++;
            }
            return moved;
        }
    }

    public struct HudPoint
    {
        public int ScreenX;
        public int ScreenY;
        public int ScreenZ;

        public HudPoint(int sx, int sy, int sz)
        {
            ScreenX = sx;
            ScreenY = sy;
            ScreenZ = sz;
        }

        public int WorldX => ScreenX;
        public int WorldY => ScreenZ;
        public int WorldZ => ScreenY;

        public int ChunkX => ChunkFiles.ChunkIndex(WorldX);
        public int ChunkY => ChunkFiles.ChunkIndex(WorldY);
        public int ChunkZ => ChunkFiles.ChunkIndex(WorldZ);

        public static bool TryParse(string text, out HudPoint point, out string error)
        {
            point = default;
            if (string.IsNullOrWhiteSpace(text))
            {
                error = "Введите координаты как на счетчике FPS: (X, Y, Z).";
                return false;
            }
            string cleaned = text.Trim();
            if (cleaned.StartsWith("(") && cleaned.EndsWith(")"))
                cleaned = cleaned.Substring(1, cleaned.Length - 2);

            string[] parts = cleaned.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
                parts = cleaned.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3)
            {
                error = "Нужны три числа, как на счетчике FPS: (X, Y, Z).";
                return false;
            }
            var values = new int[3];
            for (int i = 0; i < 3; i++)
            {
                if (!TryParseComponent(parts[i].Trim(), out values[i]))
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
                && !double.IsNaN(number) && !double.IsInfinity(number))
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

    public struct ChunkSpan
    {
        public int Cx0, Cy0, Cz0;
        public int Cx1, Cy1, Cz1;

        // Ограничение снято: 1 миллиард чанков
        public const long MaxChunks = 1000000000;

        // Порог предупреждения: больше 10 000 чанков — предупреждаем
        public const long WarnChunks = 10000;

        public ChunkSpan(int cx0, int cy0, int cz0, int cx1, int cy1, int cz1)
        {
            Cx0 = cx0; Cy0 = cy0; Cz0 = cz0;
            Cx1 = cx1; Cy1 = cy1; Cz1 = cz1;
        }

        public static ChunkSpan Between(HudPoint a, HudPoint b)
        {
            return new ChunkSpan(
                ChunkFiles.ChunkIndex(Math.Min(a.WorldX, b.WorldX)),
                ChunkFiles.ChunkIndex(Math.Min(a.WorldY, b.WorldY)),
                ChunkFiles.ChunkIndex(Math.Min(a.WorldZ, b.WorldZ)),
                ChunkFiles.ChunkIndex(Math.Max(a.WorldX, b.WorldX)),
                ChunkFiles.ChunkIndex(Math.Max(a.WorldY, b.WorldY)),
                ChunkFiles.ChunkIndex(Math.Max(a.WorldZ, b.WorldZ)));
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
                for (int cy = Cy0; cy <= Cy1; cy++)
                    for (int cz = Cz0; cz <= Cz1; cz++)
                        yield return (cx, cy, cz);
        }
    }
}