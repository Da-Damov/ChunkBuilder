using System.Globalization;

namespace ChunkBuilder.Scripting;

/// <summary>One chest carried by a .bsbuild, in build-local block coordinates.</summary>
public sealed record BuildChest(int X, int Y, int Z, IReadOnlyDictionary<string, int> Items);

/// <summary>One sign carried by a .bsbuild, in build-local block coordinates.</summary>
public sealed record BuildSign(int X, int Y, int Z, string Text);

/// <summary>
/// Read-only script view of a validated <see cref="BsBuildArchive"/>: blocks, chests and
/// signs in build-local block coordinates (origin = manifest origin chunk). Chunk bodies
/// are unpacked lazily and cached; nothing is written to the world from here.
/// </summary>
public sealed class BuildValue : ICubicObject
{
    readonly BsBuildArchive archive;
    readonly Dictionary<(int X, int Y, int Z), (ushort Id, byte Data)[]?> chunks = new();
    List<BuildChest>? chests;
    List<BuildSign>? signs;

    public BuildValue(BsBuildArchive archive)
    {
        this.archive = archive ?? throw new ArgumentNullException(nameof(archive));
        foreach (BsBuildArchiveFile file in archive.Files)
        {
            if (file.Kind == "chunk" && ChunkFiles.TryParseChunkName(file.Path, out int cx, out int cy, out int cz))
                chunks[(cx, cy, cz)] = null;
        }
    }

    public BsBuildArchive Archive => archive;

    public string TypeName => "постройка";

    public int SizeX => archive.Manifest.Size.X * ChunkFiles.Size;
    public int SizeY => archive.Manifest.Size.Y * ChunkFiles.Size;
    public int SizeZ => archive.Manifest.Size.Z * ChunkFiles.Size;

    public int OriginX => archive.Manifest.Origin.Cx * ChunkFiles.Size;
    public int OriginY => archive.Manifest.Origin.Cy * ChunkFiles.Size;
    public int OriginZ => archive.Manifest.Origin.Cz * ChunkFiles.Size;

    public static string BlockName(ushort id)
    {
        BlockEntry? entry = BlockResolver.FindId(id);
        return entry == null ? id.ToString(CultureInfo.InvariantCulture) : entry.Value.Name.ToLowerInvariant();
    }

    /// <summary>Raw block id and data (light) of a build cell; data is preserved by placement.</summary>
    public (ushort Id, byte Data) GetCell(int x, int y, int z)
    {
        if (x < 0 || y < 0 || z < 0 || x >= SizeX || y >= SizeY || z >= SizeZ)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidCoordinate, "", SourceSpan.At(1, 1),
                "Блок постройки вне размера: " + x + "," + y + "," + z + ".");

        int cx = archive.Manifest.Origin.Cx + x / ChunkFiles.Size;
        int cy = archive.Manifest.Origin.Cy + y / ChunkFiles.Size;
        int cz = archive.Manifest.Origin.Cz + z / ChunkFiles.Size;
        (ushort Id, byte Data)[]? blocks = chunks.ContainsKey((cx, cy, cz)) ? Unpack(cx, cy, cz) : null;
        return blocks == null
            ? (ChunkBuffer.AirId, (byte)0)
            : blocks[ChunkBuffer.Index(x % ChunkFiles.Size, y % ChunkFiles.Size, z % ChunkFiles.Size)];
    }

    public string GetBlock(int x, int y, int z) => BlockName(GetCell(x, y, z).Id);

    (ushort Id, byte Data)[]? Unpack(int cx, int cy, int cz)
    {
        var key = (cx, cy, cz);
        if (!chunks.TryGetValue(key, out (ushort Id, byte Data)[]? cached))
            return null;
        if (cached != null)
            return cached;

        BsBuildArchiveFile? file = archive.Files.FirstOrDefault(f =>
            f.Kind == "chunk"
            && ChunkFiles.TryParseChunkName(f.Path, out int fx, out int fy, out int fz)
            && fx == cx && fy == cy && fz == cz);
        if (file == null)
            return null;

        if (!ChunkRle.TryUnpack(file.Bytes, out (ushort Id, byte Data)[] blocks, out string error))
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidBuild, "", SourceSpan.At(1, 1),
                "Чанк постройки повреждён: " + error);
        chunks[key] = blocks;
        return blocks;
    }

    public IReadOnlyList<BuildChest> Chests => chests ??= ReadChests();

    public IReadOnlyList<BuildSign> Signs => signs ??= ReadSigns();

    List<BuildChest> ReadChests()
    {
        var result = new List<BuildChest>();
        foreach (BsBuildArchiveFile file in archive.Files)
        {
            if (file.Kind != "chest" || !BsBuildWriter.TryParseChestName(file.Path, out int gx, out int gy, out int gz))
                continue;

            List<ChestItem> items;
            try
            {
                items = ChestFile.Parse(file.Bytes);
            }
            catch (ChestFormatException exception)
            {
                throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidChest, "", SourceSpan.At(1, 1),
                    "Сундук постройки повреждён: " + exception.Message);
            }

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (ChestItem item in items)
            {
                counts.TryGetValue(item.Name, out int count);
                long total = count + (long)item.Count;
                counts[item.Name] = total > int.MaxValue ? int.MaxValue : (int)total;
            }

            result.Add(new BuildChest(gx - OriginX, gy - OriginY, gz - OriginZ, counts));
        }

        return result;
    }

    List<BuildSign> ReadSigns()
    {
        var result = new List<BuildSign>();
        foreach (BsBuildArchiveFile file in archive.Files)
        {
            if (file.Kind == "sign")
            {
                foreach (SignEntry entry in SignFile.Parse(file.Bytes))
                    result.Add(new BuildSign(entry.X - OriginX, entry.Y - OriginY, entry.Z - OriginZ, entry.Text));
            }
            else if (file.Kind == "signs")
            {
                List<SignEntry>? entries = SignJson.TryDeserialize(file.Bytes, out string? error);
                if (entries == null)
                    throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidBuild, "", SourceSpan.At(1, 1),
                        error ?? "signs.json постройки повреждён.");
                foreach (SignEntry entry in entries)
                    result.Add(new BuildSign(entry.X - OriginX, entry.Y - OriginY, entry.Z - OriginZ, entry.Text));
            }
        }

        return result;
    }

    public bool TryGetMember(string name, out object? value)
    {
        switch (name)
        {
            case "размер":
            case "size":
                value = new List<object?> { (long)SizeX, (long)SizeY, (long)SizeZ };
                return true;
            case "блок":
            case "block":
                value = new BuiltinFunctionValue(name, (_, args, named) =>
                {
                    RejectNamed(named, name);
                    CubicArgs.Count(args, 3, name);
                    return GetBlock(
                        CubicArgs.Coordinate(args[0], "x"),
                        CubicArgs.Coordinate(args[1], "y"),
                        CubicArgs.Coordinate(args[2], "z"));
                });
                return true;
            case "сундуки":
            case "chests":
                value = Chests.Select(chest => (object?)ToValue(chest)).ToList();
                return true;
            case "таблички":
            case "signs":
                value = Signs.Select(sign => (object?)ToValue(sign)).ToList();
                return true;
            default:
                value = null;
                return false;
        }
    }

    static CubicDict ToValue(BuildChest chest)
    {
        var items = new CubicDict();
        foreach (KeyValuePair<string, int> item in chest.Items)
            items.Set(item.Key, (long)item.Value);
        var entry = new CubicDict();
        entry.Set("позиция", new List<object?> { (long)chest.X, (long)chest.Y, (long)chest.Z });
        entry.Set("содержимое", items);
        return entry;
    }

    static CubicDict ToValue(BuildSign sign)
    {
        var entry = new CubicDict();
        entry.Set("позиция", new List<object?> { (long)sign.X, (long)sign.Y, (long)sign.Z });
        entry.Set("текст", sign.Text);
        return entry;
    }

    public bool TrySetMember(string name, object? value, out string? error)
    {
        error = "Постройка доступна только для чтения: " + name + ".";
        return false;
    }

    internal static void RejectNamed(IReadOnlyDictionary<string, object?>? named, string name)
    {
        if (named is { Count: > 0 })
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.ArgumentError, "", SourceSpan.At(1, 1),
                name + ": именованные аргументы не поддерживаются.");
    }
}

/// <summary>Loads a .bsbuild for scripts, keeping every path inside the scripts root.</summary>
internal static class BuildFiles
{
    public static BuildValue Load(string scriptRoot, string path)
    {
        string root = Path.GetFullPath(scriptRoot);
        string full = Path.GetFullPath(Path.Combine(root, (path ?? "").Replace('\\', '/')));
        if (!PresetPaths.IsInside(root, full))
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidBuild, "", SourceSpan.At(1, 1),
                "Постройка вне корня скриптов: " + path + ".");

        if (!File.Exists(full))
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidBuild, "", SourceSpan.At(1, 1),
                "Файл постройки не найден: " + path + ".");

        BsBuildReadResult read = BsBuildReader.Read(full);
        if (!read.Ok || read.Archive == null)
            throw new ScriptRuntimeException(ScriptDiagnosticCodes.InvalidBuild, "", SourceSpan.At(1, 1),
                "Постройка не прошла валидацию: " + string.Join("; ", read.Errors));
        return new BuildValue(read.Archive);
    }
}
