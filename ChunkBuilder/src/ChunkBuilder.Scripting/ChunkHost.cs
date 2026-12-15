namespace ChunkBuilder.Scripting;

/// <summary>
/// Language-level host contract (host-api.md §5). Coordinates are local to the current
/// chunk (0..31); values outside that range address neighbour chunks and are served only
/// inside the instance radius window.
/// </summary>
public interface ICubicHost
{
    int ChunkX { get; }
    int ChunkY { get; }
    int ChunkZ { get; }
    int Size { get; }

    /// <summary>Block name at the cell, or null when the cell is outside the radius window.</summary>
    string? GetBlock(int x, int y, int z);

    void SetBlock(int x, int y, int z, string block, int? light = null);
    int GetLight(int x, int y, int z);
    void SetLight(int x, int y, int z, int level);
    int GetHeight(int x, int z);
    void Fill(string block, int y0, int y1);

    // Bulk-примитивы (свет по умолчанию как у SetBlock; вода = 0)
    void FillColumn(int x, int z, int y0, int y1, string block, int? light = null);
    void FillBox(int x0, int y0, int z0, int x1, int y1, int z1, string block, int? light = null);
    void Replace(string oldBlock, string newBlock,
        int x0 = 0, int y0 = 0, int z0 = 0,
        int x1 = 31, int y1 = 31, int z1 = 31);
    void PlaceBuild(BuildValue build, int x, int y, int z);
    void SetChest(int x, int y, int z, IReadOnlyDictionary<string, int> items);
    void SetSign(int x, int y, int z, string text);
    int Random(int from, int to);
}

/// <summary>
/// Chunk access object of one instance at one chunk: maps local block coordinates to
/// (chunk, local) cells, enforces the radius window (read outside = null, write outside =
/// error), applies default light and water light 0, and merges isolated writes into the
/// shared buffer. Exposed to scripts as the <c>чанк</c> value.
/// </summary>
public sealed class ChunkHost : ICubicHost, ICubicObject
{
    readonly ChunkStore store;
    readonly ChunkWindow window;
    readonly Func<long, long, long>? random;
    readonly Dictionary<(int Cx, int Cy, int Cz, int Index), (ushort Id, byte Data)>? isolatedWrites;

    public ChunkHost(ChunkStore store, ChunkWindow window, int defaultLight = 1,
        Func<long, long, long>? random = null,
        Dictionary<(int Cx, int Cy, int Cz, int Index), (ushort Id, byte Data)>? isolatedWrites = null)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.window = window;
        this.random = random;
        this.isolatedWrites = isolatedWrites;
        DefaultLight = defaultLight;
        Buffer = store.GetOrCreate(window.CenterX, window.CenterY, window.CenterZ);
    }

    public static readonly Dictionary<string, BlockEntry> ResolvedBlocks = new(StringComparer.OrdinalIgnoreCase);
    static readonly object ResolvedGate = new();

    public int DefaultLight { get; }

    public ChunkBuffer Buffer { get; }

    public int ChunkX => window.CenterX;
    public int ChunkY => window.CenterY;
    public int ChunkZ => window.CenterZ;
    public int Size => ChunkFiles.Size;

    public string TypeName => "чанк";

    // ---------------------------------------------------------------- mapping

    readonly record struct Cell(int Cx, int Cy, int Cz, int X, int Y, int Z)
    {
        public int Index => ChunkBuffer.Index(X, Y, Z);
    }

    Cell Map(int x, int y, int z)
    {
        long gx = (long)ChunkX * ChunkFiles.Size + x;
        long gy = (long)ChunkY * ChunkFiles.Size + y;
        long gz = (long)ChunkZ * ChunkFiles.Size + z;
        long cx = FloorDiv(gx, ChunkFiles.Size);
        long cy = FloorDiv(gy, ChunkFiles.Size);
        long cz = FloorDiv(gz, ChunkFiles.Size);
        return new Cell((int)cx, (int)cy, (int)cz,
            (int)(gx - cx * ChunkFiles.Size),
            (int)(gy - cy * ChunkFiles.Size),
            (int)(gz - cz * ChunkFiles.Size));
    }

    static long FloorDiv(long value, long divisor)
    {
        long quotient = value / divisor;
        if ((value % divisor != 0) && ((value < 0) != (divisor < 0)))
            quotient--;
        return quotient;
    }

    bool InWindow(Cell cell) => window.Contains(cell.Cx, cell.Cy, cell.Cz);

    Cell WritableCell(int x, int y, int z)
    {
        Cell cell = Map(x, y, z);
        if (!InWindow(cell))
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.OutsideWindow, "", SourceSpan.At(1, 1),
                "Запись вне окна чанка " + cell.Cx + "," + cell.Cy + "," + cell.Cz
                + ": увеличьте радиус (radius/радиус) экземпляра.");
        return cell;
    }

    // ---------------------------------------------------------------- reads

    (ushort Id, byte Data) ReadCell(Cell cell)
    {
        if (isolatedWrites != null)
        {
            if (isolatedWrites.TryGetValue((cell.Cx, cell.Cy, cell.Cz, cell.Index), out (ushort Id, byte Data) own))
                return own;
            return (ChunkBuffer.AirId, (byte)0);
        }

        ChunkBuffer? buffer = store.Get(cell.Cx, cell.Cy, cell.Cz);
        return buffer == null ? (ChunkBuffer.AirId, (byte)0) : buffer.Blocks[cell.Index];
    }

    public string? GetBlock(int x, int y, int z)
    {
        Cell cell = Map(x, y, z);
        if (!InWindow(cell))
            return null;
        return BuildValue.BlockName(ReadCell(cell).Id);
    }

    public int GetLight(int x, int y, int z)
    {
        Cell cell = Map(x, y, z);
        if (!InWindow(cell))
            return 0;
        return ReadCell(cell).Data;
    }

    public int GetHeight(int x, int z)
    {
        ChunkBuffer buffer = store.GetOrCreate(ChunkX, ChunkY, ChunkZ);
        if (buffer.HeightCache.TryGetValue((x, z), out int cached))
            return cached;

        Cell column = Map(x, 0, z);
        if (!InWindow(column))
            return 0;
        int result = 0;
        for (int y = ChunkFiles.Size - 1; y >= 0; y--)
        {
            Cell probe = Map(x, y, z);
            if (ReadCell(probe).Id != ChunkBuffer.AirId)
            {
                result = y + 1;
                break;
            }
        }

        buffer.HeightCache[(x, z)] = result;
        return result;
    }

    // ---------------------------------------------------------------- writes

    public void SetBlock(int x, int y, int z, string block, int? light = null)
    {
        BlockEntry entry = ResolveBlock(block);
        Cell cell = WritableCell(x, y, z);
        int data = light ?? DefaultLight;
        if (data is < 0 or > 15)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidLight, "", SourceSpan.At(1, 1),
                "Свет должен быть 0..15, получено " + data + ".");
        if (string.Equals(entry.Field, "Water", StringComparison.OrdinalIgnoreCase))
            data = 0;
        Write(cell, entry.Id, (byte)data);
    }

    public void SetLight(int x, int y, int z, int level)
    {
        if (level is < 0 or > 15)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidLight, "", SourceSpan.At(1, 1),
                "Свет должен быть 0..15, получено " + level + ".");
        Cell cell = WritableCell(x, y, z);
        (ushort id, _) = ReadCell(cell);
        Write(cell, id, (byte)level);
    }

    void Write(Cell cell, ushort id, byte data)
    {
        ChunkBuffer buffer = store.GetOrCreate(cell.Cx, cell.Cy, cell.Cz);
        buffer.Set(cell.X, cell.Y, cell.Z, id, data);
        if (isolatedWrites != null)
            isolatedWrites[(cell.Cx, cell.Cy, cell.Cz, cell.Index)] = (id, data);
    }

    public void Fill(string block, int y0, int y1)
    {
        BlockEntry entry = ResolveBlock(block);
        if (y0 < 0 || y1 >= ChunkFiles.Size || y0 > y1)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidCoordinate, "", SourceSpan.At(1, 1),
                "Заполнение: Y должны быть 0..31 и y0 <= y1, получено " + y0 + ".." + y1 + ".");
        int data = string.Equals(entry.Field, "Water", StringComparison.OrdinalIgnoreCase) ? 0 : DefaultLight;
        for (int y = y0; y <= y1; y++)
        {
            for (int x = 0; x < ChunkFiles.Size; x++)
            {
                for (int z = 0; z < ChunkFiles.Size; z++)
                    Write(new Cell(ChunkX, ChunkY, ChunkZ, x, y, z), entry.Id, (byte)data);
            }
        }
    }

    public void FillColumn(int x, int z, int y0, int y1, string block, int? light = null)
    {
        int size = ChunkFiles.Size;
        if (x < 0 || x >= size || z < 0 || z >= size)
            throw InvalidBulkRange("x/z должны быть 0.." + (size - 1));
        if (y0 < 0 || y1 >= size || y0 > y1)
            throw InvalidBulkRange("y0/y1 должны быть 0.." + (size - 1) + " и y0 <= y1");

        BlockEntry entry = ResolveBlock(block);
        int data = light ?? DefaultLight;
        if (string.Equals(entry.Field, "Water", StringComparison.OrdinalIgnoreCase))
            data = 0;
        for (int y = y0; y <= y1; y++)
        {
            Cell cell = new Cell(ChunkX, ChunkY, ChunkZ, x, y, z);
            Write(cell, entry.Id, (byte)data);
        }
    }

    public void FillBox(int x0, int y0, int z0, int x1, int y1, int z1, string block, int? light = null)
    {
        int size = ChunkFiles.Size;
        if (x0 < 0 || x0 > x1 || x1 >= size || y0 < 0 || y0 > y1 || y1 >= size
            || z0 < 0 || z0 > z1 || z1 >= size)
            throw InvalidBulkRange("границы x0<=x1<=31, y0<=y1<=31, z0<=z1<=31");

        BlockEntry entry = ResolveBlock(block);
        int data = light ?? DefaultLight;
        if (string.Equals(entry.Field, "Water", StringComparison.OrdinalIgnoreCase))
            data = 0;
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    Cell cell = new Cell(ChunkX, ChunkY, ChunkZ, x, y, z);
                    Write(cell, entry.Id, (byte)data);
                }
            }
        }
    }

    public void Replace(string oldBlock, string newBlock,
        int x0 = 0, int y0 = 0, int z0 = 0,
        int x1 = 31, int y1 = 31, int z1 = 31)
    {
        int size = ChunkFiles.Size;
        if (x0 < 0 || x0 > x1 || x1 >= size || y0 < 0 || y0 > y1 || y1 >= size
            || z0 < 0 || z0 > z1 || z1 >= size)
            throw InvalidBulkRange("границы x0<=x1<=31, y0<=y1<=31, z0<=z1<=31");

        BlockEntry oldEntry = ResolveBlock(oldBlock);
        BlockEntry newEntry = ResolveBlock(newBlock);
        int data = string.Equals(newEntry.Field, "Water", StringComparison.OrdinalIgnoreCase)
            ? 0
            : DefaultLight;
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    Cell cell = new Cell(ChunkX, ChunkY, ChunkZ, x, y, z);
                    if (ReadCell(cell).Id == oldEntry.Id)
                        Write(cell, newEntry.Id, (byte)data);
                }
            }
        }
    }

    static ScriptRuntimeException InvalidBulkRange(string message) =>
        new(ScriptDiagnosticCodes.InvalidCoordinate, "", SourceSpan.At(1, 1), "Поблочная операция: " + message + ".");

    public void PlaceBuild(BuildValue build, int x, int y, int z)
    {
        ArgumentNullException.ThrowIfNull(build);
        for (int by = 0; by < build.SizeY; by++)
        {
            for (int bz = 0; bz < build.SizeZ; bz++)
            {
                for (int bx = 0; bx < build.SizeX; bx++)
                {
                    (ushort id, byte data) = build.GetCell(bx, by, bz);
                    Cell cell = WritableCell(x + bx, y + by, z + bz);
                    Write(cell, id, data);
                }
            }
        }
    }

    public void SetChest(int x, int y, int z, IReadOnlyDictionary<string, int> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        Cell cell = WritableCell(x, y, z);
        ChunkBuffer buffer = store.GetOrCreate(cell.Cx, cell.Cy, cell.Cz);
        var contents = new CubicDict();
        foreach (KeyValuePair<string, int> item in items)
        {
            if (item.Value < 0)
                throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidChest, "", SourceSpan.At(1, 1),
                    "Количество предмета «" + item.Key + "» не может быть отрицательным.");
            contents.Set(item.Key, (long)item.Value);
        }

        buffer.Chests[(cell.Cx * ChunkFiles.Size + cell.X, cell.Cy * ChunkFiles.Size + cell.Y,
            cell.Cz * ChunkFiles.Size + cell.Z)] = contents;
        buffer.Touched = true;
    }

    public void SetSign(int x, int y, int z, string text)
    {
        Cell cell = WritableCell(x, y, z);
        ChunkBuffer buffer = store.GetOrCreate(cell.Cx, cell.Cy, cell.Cz);
        buffer.Signs[(cell.Cx * ChunkFiles.Size + cell.X, cell.Cy * ChunkFiles.Size + cell.Y,
            cell.Cz * ChunkFiles.Size + cell.Z)] = text ?? "";
        buffer.Touched = true;
    }

    public int Random(int from, int to)
    {
        if (random == null)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "", SourceSpan.At(1, 1),
                "Случайность недоступна в этом контексте.");
        long value = random(from, to);
        if (value < int.MinValue || value > int.MaxValue)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.RuntimeError, "", SourceSpan.At(1, 1),
                "Случайное число вне диапазона int: " + value + ".");
        return (int)value;
    }

    public static BlockEntry ResolveBlock(string name)
    {
        if (name != null)
        {
            lock (ResolvedGate)
            {
                if (ResolvedBlocks.TryGetValue(name, out BlockEntry cached))
                    return cached;
            }
        }

        BlockEntry? resolved = BlockResolver.ResolveBlock(name ?? "");
        if (resolved == null)
        {
            IEnumerable<string> candidates = BlockCatalog.All
                .Select(e => e.Name)
                .Concat(BlockCatalog.All.Select(e => e.Field))
                .Concat(BlockCatalog.All.Where(e => e.Russian.Length > 0).Select(e => e.Russian));
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.UnknownName, "", SourceSpan.At(1, 1),
                "Блок не найден: " + name + Resolver.Suggest(name ?? "", candidates) + ".");
        }

        if (name != null)
        {
            lock (ResolvedGate)
                ResolvedBlocks[name] = resolved.Value;
        }

        return resolved.Value;
    }

    // ---------------------------------------------------------------- language members

    public bool TryGetMember(string name, out object? value)
    {
        switch (name)
        {
            case "x":
                value = (long)ChunkX;
                return true;
            case "y":
                value = (long)ChunkY;
                return true;
            case "z":
                value = (long)ChunkZ;
                return true;
            case "размер":
            case "size":
                value = (long)Size;
                return true;
            case "блок":
            case "block":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 3, name);
                    return GetBlock(CubicArgs.Coordinate(args[0], "x"),
                        CubicArgs.Coordinate(args[1], "y"),
                        CubicArgs.Coordinate(args[2], "z"));
                });
                return true;
            case "поставить":
            case "set":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 4, 5, name);
                    int? light = args.Count == 5 ? CubicArgs.Coordinate(args[4], "свет") : null;
                    SetBlock(CubicArgs.Coordinate(args[1], "x"),
                        CubicArgs.Coordinate(args[2], "y"),
                        CubicArgs.Coordinate(args[3], "z"),
                        CubicArgs.Text(args[0], "блок"), light);
                    return null;
                });
                return true;
            case "свет":
            case "light":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 3, name);
                    return (long)GetLight(CubicArgs.Coordinate(args[0], "x"),
                        CubicArgs.Coordinate(args[1], "y"),
                        CubicArgs.Coordinate(args[2], "z"));
                });
                return true;
            case "осветить":
            case "set_light":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 4, name);
                    SetLight(CubicArgs.Coordinate(args[0], "x"),
                        CubicArgs.Coordinate(args[1], "y"),
                        CubicArgs.Coordinate(args[2], "z"),
                        CubicArgs.Coordinate(args[3], "уровень"));
                    return null;
                });
                return true;
            case "высота":
            case "height":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 2, name);
                    return (long)GetHeight(CubicArgs.Coordinate(args[0], "x"),
                        CubicArgs.Coordinate(args[1], "z"));
                });
                return true;
            case "заполнить":
            case "fill":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 3, name);
                    Fill(CubicArgs.Text(args[0], "блок"),
                        CubicArgs.Coordinate(args[1], "y0"),
                        CubicArgs.Coordinate(args[2], "y1"));
                    return null;
                });
                return true;
            case "вставить":
            case "place":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 4, name);
                    if (args[0] is not BuildValue build)
                        throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
                            name + ": ожидалась постройка, получено " + CubicValue.TypeName(args[0]) + ".");
                    PlaceBuild(build, CubicArgs.Coordinate(args[1], "x"),
                        CubicArgs.Coordinate(args[2], "y"),
                        CubicArgs.Coordinate(args[3], "z"));
                    return null;
                });
                return true;
            case "сундук":
            case "chest":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 4, name);
                    if (args[3] is not CubicDict contents)
                        throw new ScriptRuntimeException(ScriptDiagnosticCodes.TypeError, "", SourceSpan.At(1, 1),
                            name + ": содержимое должно быть словарём { предмет: количество }.");
                    var items = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (KeyValuePair<string, object?> pair in contents)
                    {
                        long count = CubicArgs.Integer(pair.Value, "количество предмета");
                        if (count < 0 || count > int.MaxValue)
                            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidChest, "",
                                SourceSpan.At(1, 1), "Количество предмета «" + pair.Key + "» вне диапазона: " + count + ".");
                        items[pair.Key] = (int)count;
                    }

                    SetChest(CubicArgs.Coordinate(args[0], "x"),
                        CubicArgs.Coordinate(args[1], "y"),
                        CubicArgs.Coordinate(args[2], "z"), items);
                    return null;
                });
                return true;
            case "табличка":
            case "sign":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 4, name);
                    SetSign(CubicArgs.Coordinate(args[0], "x"),
                        CubicArgs.Coordinate(args[1], "y"),
                        CubicArgs.Coordinate(args[2], "z"),
                        CubicArgs.Text(args[3], "текст"));
                    return null;
                });
                return true;
            case "случайно":
            case "random":
                value = Method(name, args =>
                {
                    CubicArgs.Count(args, 2, name);
                    return (long)Random(CubicArgs.Coordinate(args[0], "от"),
                        CubicArgs.Coordinate(args[1], "до"));
                });
                return true;
            default:
                value = null;
                return false;
        }
    }

    static BuiltinFunctionValue Method(string name, Func<IReadOnlyList<object?>, object?> invoke) =>
        new(name, (_, args, named) =>
        {
            BuildValue.RejectNamed(named, name);
            return invoke(args);
        });

    public bool TrySetMember(string name, object? value, out string? error)
    {
        error = "Поля чанка доступны только для чтения: " + name + ". Используйте чанк.поставить/осветить.";
        return false;
    }
}
