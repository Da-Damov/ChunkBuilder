namespace ChunkBuilder.Scripting;

public static partial class ScriptSelfTest
{
    static string CheckChunkHost()
    {
        var store = new ChunkStore();
        var host = new ChunkHost(store, new ChunkWindow(0, 0, 0, 0));
        host.Fill("dirt", 0, 2);
        host.SetBlock(0, 0, 0, "stone");
        host.SetBlock(1, 0, 0, "water", 9);

        ChunkBuffer buffer = store.Get(0, 0, 0)!;
        byte[] packed = buffer.Pack();
        if (!ChunkRle.TryValidate(packed, out string packError))
            return "cubic host: упаковка чанка: " + packError;
        if (packed.Length != 2 + 5 * BitConverter.ToUInt16(packed))
            return "cubic host: размер файла не 2+5N";
        if (!ChunkRle.TryUnpack(packed, out (ushort Id, byte Data)[] blocks, out packError))
            return "cubic host: распаковка: " + packError;
        // TryValidate already checked that the sum of run lengths is 32768.
        if (blocks.Length != ChunkFiles.TotalBlocks)
            return "cubic host: сумма длин runs не 32768";
        if (blocks[ChunkBuffer.Index(0, 0, 0)].Data != 1)
            return "cubic host: свет по умолчанию не 1";
        if (blocks[ChunkBuffer.Index(1, 0, 0)].Data != 0)
            return "cubic host: вода должна иметь свет 0";

        if (host.GetBlock(32, 0, 0) != null)
            return "cubic host: чтение вне окна не ничто";
        try
        {
            host.SetBlock(32, 0, 0, "stone");
            return "cubic host: запись вне окна не ошибка";
        }
        catch (ScriptRuntimeException exception) when (exception.Code == ScriptDiagnosticCodes.OutsideWindow)
        {
        }

        // A build crossing the chunk border needs radius 1.
        var buildBlocks = new (ushort Id, byte Data)[ChunkFiles.TotalBlocks];
        Array.Fill(buildBlocks, ((ushort)1, (byte)0));
        buildBlocks[ChunkBuffer.Index(31, 0, 0)] = (8, 1);
        var archive = new BsBuildArchive
        {
            Manifest = new BsBuildManifest
            {
                Origin = new BsBuildOrigin { Cx = 0, Cy = 0, Cz = 0 },
                Size = new BsBuildSize { X = 1, Y = 1, Z = 1 },
                SourceWorldName = "selftest"
            }
        };
        archive.Files.Add(new BsBuildArchiveFile
        {
            Path = "0_0_0/0_0_0.chunk",
            Kind = "chunk",
            Bytes = ChunkRle.Pack(buildBlocks)
        });
        var build = new BuildValue(archive);
        if (build.GetBlock(31, 0, 0) != "stone" || build.GetBlock(0, 0, 0) != "air")
            return "cubic host: чтение блока постройки";

        var wide = new ChunkStore();
        new ChunkHost(wide, new ChunkWindow(0, 0, 0, 1)).PlaceBuild(build, 31, 0, 0);
        if (wide.Get(1, 0, 0)?.Get(30, 0, 0).Id != 8)
            return "cubic host: постройка не прошла через границу чанка";
        try
        {
            new ChunkHost(new ChunkStore(), new ChunkWindow(0, 0, 0, 0)).PlaceBuild(build, 31, 0, 0);
            return "cubic host: постройка без радиуса не ошибка";
        }
        catch (ScriptRuntimeException exception) when (exception.Code == ScriptDiagnosticCodes.OutsideWindow)
        {
        }

        host.SetChest(0, 0, 0, new Dictionary<string, int> { ["Apple"] = 2 });
        host.SetSign(0, 1, 0, "текст");
        if (buffer.Chests.Count != 1 || buffer.Signs.Count != 1)
            return "cubic host: сундук/табличка не буферизованы";

        return "ok";
    }
}
