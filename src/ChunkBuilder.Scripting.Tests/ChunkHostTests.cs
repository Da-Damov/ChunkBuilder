using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class ChunkHostTests
{
    // ------------------------------------------------------------ helpers

    static ChunkHost Host(ChunkStore store, int radius, int centerX = 0, int centerY = 0, int centerZ = 0,
        int defaultLight = 1)
        => new(store, new ChunkWindow(centerX, centerY, centerZ, radius), defaultLight);

    static (ushort Id, byte Data)[] Unpack(ChunkBuffer buffer)
    {
        byte[] bytes = buffer.Pack();
        Assert.True(ChunkRle.TryValidate(bytes, out string error), error);
        Assert.Equal(2 + 5 * BitConverter.ToUInt16(bytes), bytes.Length);
        Assert.True(ChunkRle.TryUnpack(bytes, out (ushort Id, byte Data)[] blocks, out error), error);
        return blocks;
    }

    static (ushort, byte)[] AirBlocks()
    {
        var blocks = new (ushort, byte)[ChunkFiles.TotalBlocks];
        Array.Fill(blocks, ((ushort)1, (byte)0));
        return blocks;
    }

    static BsBuildArchive Archive()
    {
        (ushort, byte)[] blocks = AirBlocks();
        blocks[ChunkBuffer.Index(31, 0, 0)] = (8, 1); // Stone at the far X edge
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
            Bytes = ChunkRle.Pack(blocks)
        });
        archive.Files.Add(new BsBuildArchiveFile
        {
            Path = "0_0_0/5_6_7.chest",
            Kind = "chest",
            Bytes = ChestFile.Build(new[] { new ChestItem("Apple", 0, 2) })
        });
        archive.Files.Add(new BsBuildArchiveFile
        {
            Path = "Sign",
            Kind = "sign",
            Bytes = SignFile.Build(new[] { new SignEntry(9, 8, 7, "т") })
        });
        return archive;
    }

    // ------------------------------------------------------------ packing and light

    [Fact]
    public void SetBlock_PacksBsCode5_WithFullLengthSum()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 0);
        host.SetBlock(0, 0, 0, "stone");
        host.SetBlock(1, 0, 0, "water");
        host.SetBlock(2, 0, 0, "stone", 9);

        (ushort Id, byte Data)[] blocks = Unpack(store.Get(0, 0, 0)!);

        Assert.Equal(8, blocks[ChunkBuffer.Index(0, 0, 0)].Id);
        Assert.Equal(1, blocks[ChunkBuffer.Index(0, 0, 0)].Data); // default light
        Assert.Equal(10, blocks[ChunkBuffer.Index(1, 0, 0)].Id);
        Assert.Equal(0, blocks[ChunkBuffer.Index(1, 0, 0)].Data); // water is always 0
        Assert.Equal(8, blocks[ChunkBuffer.Index(2, 0, 0)].Id);
        Assert.Equal(9, blocks[ChunkBuffer.Index(2, 0, 0)].Data);
    }

    [Fact]
    public void SetLight_ChangesOnlyData_AndDefaultLightIsConfigurable()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 0, defaultLight: 4);
        host.SetBlock(0, 0, 0, "stone");
        host.SetLight(0, 0, 0, 3);

        (ushort Id, byte Data)[] blocks = Unpack(store.Get(0, 0, 0)!);
        Assert.Equal(8, blocks[ChunkBuffer.Index(0, 0, 0)].Id);
        Assert.Equal(3, blocks[ChunkBuffer.Index(0, 0, 0)].Data);
        Assert.Equal(3, host.GetLight(0, 0, 0));
    }

    [Fact]
    public void ExplicitLightOutsideRange_IsAnError()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 0);
        Assert.Equal(ScriptDiagnosticCodes.InvalidLight,
            Assert.Throws<ScriptRuntimeException>(() => host.SetBlock(0, 0, 0, "stone", 16)).Code);
        Assert.Equal(ScriptDiagnosticCodes.InvalidLight,
            Assert.Throws<ScriptRuntimeException>(() => host.SetLight(0, 0, 0, -1)).Code);
    }

    // ------------------------------------------------------------ window

    [Fact]
    public void ReadOutsideWindow_IsNull_WriteOutsideWindow_Throws()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 0);

        Assert.Null(host.GetBlock(32, 0, 0));
        Assert.Null(host.GetBlock(-1, 0, 0));
        Assert.Equal(0, host.GetLight(32, 0, 0));
        Assert.Equal(0, host.GetHeight(32, 0));

        ScriptRuntimeException error = Assert.Throws<ScriptRuntimeException>(
            () => host.SetBlock(32, 0, 0, "stone"));
        Assert.Equal(ScriptDiagnosticCodes.OutsideWindow, error.Code);
        Assert.Contains("радиус", error.Message);
    }

    [Fact]
    public void WindowOfRadiusOne_ReadsAndWritesNeighbourChunks()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 1);
        host.SetBlock(32, 0, 0, "stone");

        Assert.Equal(8, store.Get(1, 0, 0)!.Get(0, 0, 0).Id);
        Assert.Equal("stone", host.GetBlock(32, 0, 0));
        Assert.Equal("air", host.GetBlock(33, 0, 0));
        Assert.Null(host.GetBlock(64, 0, 0));
    }

    // ------------------------------------------------------------ height and fill

    [Fact]
    public void Height_IsFirstFreeY_AndFillCoversLayer()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 0);

        host.Fill("stone", 0, 4);
        Assert.Equal(5, host.GetHeight(0, 0));
        Assert.Equal(5, host.GetHeight(31, 31));

        host.SetBlock(0, 10, 0, "stone");
        Assert.Equal(11, host.GetHeight(0, 0));
        Assert.Equal(5, host.GetHeight(1, 0));
    }

    [Fact]
    public void Fill_RejectsInvalidY()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 0);
        Assert.Equal(ScriptDiagnosticCodes.InvalidCoordinate,
            Assert.Throws<ScriptRuntimeException>(() => host.Fill("stone", 5, 4)).Code);
        Assert.Equal(ScriptDiagnosticCodes.InvalidCoordinate,
            Assert.Throws<ScriptRuntimeException>(() => host.Fill("stone", 0, 32)).Code);
    }

    // ------------------------------------------------------------ builds

    [Fact]
    public void Build_ExposesSizeBlocksChestsAndSigns()
    {
        var build = new BuildValue(Archive());

        Assert.Equal(new List<object?> { 32L, 32L, 32L }, GetMember<List<object?>>(build, "размер"));
        Assert.Equal("stone", build.GetBlock(31, 0, 0));
        Assert.Equal("air", build.GetBlock(0, 0, 0));
        BuildChest chest = Assert.Single(build.Chests);
        Assert.Equal((5, 6, 7), (chest.X, chest.Y, chest.Z));
        Assert.Equal(2, chest.Items["Apple"]);
        BuildSign sign = Assert.Single(build.Signs);
        Assert.Equal((9, 8, 7, "т"), (sign.X, sign.Y, sign.Z, sign.Text));
    }

    [Fact]
    public void PlaceBuild_CrossesChunkBoundary_WithRadius()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 1);
        host.PlaceBuild(new BuildValue(Archive()), 31, 0, 0);

        Assert.Equal(8, store.Get(1, 0, 0)!.Get(30, 0, 0).Id);

        var narrow = new ChunkStore();
        ScriptRuntimeException error = Assert.Throws<ScriptRuntimeException>(
            () => Host(narrow, 0).PlaceBuild(new BuildValue(Archive()), 31, 0, 0));
        Assert.Equal(ScriptDiagnosticCodes.OutsideWindow, error.Code);
    }

    // ------------------------------------------------------------ chests and signs

    [Fact]
    public void ChestsAndSigns_AreBufferedAtGlobalCoordinates_AndRoundTrip()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 1);
        host.SetChest(-1, 0, 0, new Dictionary<string, int> { ["Apple"] = 3 });
        host.SetSign(0, 2, 3, "привет");

        ChunkBuffer chestBuffer = store.Get(-1, 0, 0)!;
        KeyValuePair<(int X, int Y, int Z), CubicDict> chest = Assert.Single(chestBuffer.Chests);
        Assert.Equal((-1, 0, 0), chest.Key);

        var items = chest.Value.Select(p => new ChestItem(p.Key, 0, (uint)(long)p.Value!)).ToList();
        byte[] chestBytes = ChestFile.Build(items);
        Assert.True(ChestFile.Verify(chestBytes).CanRewrite);

        ChunkBuffer signBuffer = store.Get(0, 0, 0)!;
        KeyValuePair<(int X, int Y, int Z), string> sign = Assert.Single(signBuffer.Signs);
        Assert.Equal((0, 2, 3), sign.Key);
        byte[] signBytes = SignFile.Build(new[] { new SignEntry(sign.Key.X, sign.Key.Y, sign.Key.Z, sign.Value) });
        SignEntry parsed = Assert.Single(SignFile.Parse(signBytes));
        Assert.Equal((0, 2, 3, "привет"), (parsed.X, parsed.Y, parsed.Z, parsed.Text));
    }

    [Fact]
    public void UnknownBlock_IsAnErrorWithSuggestion()
    {
        var store = new ChunkStore();
        ChunkHost host = Host(store, 0);
        ScriptRuntimeException error = Assert.Throws<ScriptRuntimeException>(
            () => host.SetBlock(0, 0, 0, "stnoe"));
        Assert.Equal(ScriptDiagnosticCodes.UnknownName, error.Code);
        Assert.Contains("stone", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------ script level

    [Fact]
    public void GeneratorScript_UsesChunkMethodsThroughTheInterpreter()
    {
        const string source =
            "@генератор(\"дом\")\n" +
            "функция дом(чанк):\n" +
            "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
            "    чанк.поставить(\"water\", 1, 0, 0)\n" +
            "    чанк.осветить(0, 0, 0, 5)\n" +
            "    чанк.табличка(2, 0, 0, \"привет\")\n" +
            "    чанк.сундук(3, 0, 0, { Apple: 2 })\n";
        ParseResult parsed = ScriptParser.ParseScript("м.cubic", source);
        Assert.True(parsed.Ok, string.Join("\n", parsed.Diagnostics));
        var unit = new ScriptUnit
        {
            Modules = new Dictionary<string, Module>(StringComparer.Ordinal) { ["м"] = parsed.Module! }
        };
        var interpreter = new Interpreter(unit, new PlainContext());
        var store = new ChunkStore();
        var host = new ChunkHost(store, new ChunkWindow(0, 0, 0, 0));

        FunctionValue function = interpreter.FindFunction("м", "дом")!;
        interpreter.CallFunction(function, new object?[] { host });

        ChunkBuffer buffer = store.Get(0, 0, 0)!;
        (ushort Id, byte Data)[] blocks = Unpack(buffer);
        Assert.Equal(8, blocks[ChunkBuffer.Index(0, 0, 0)].Id);
        Assert.Equal(5, blocks[ChunkBuffer.Index(0, 0, 0)].Data);
        Assert.Equal(10, blocks[ChunkBuffer.Index(1, 0, 0)].Id);
        Assert.Equal(0, blocks[ChunkBuffer.Index(1, 0, 0)].Data);
        Assert.Single(buffer.Signs);
        Assert.Single(buffer.Chests);
    }

    static T GetMember<T>(ICubicObject value, string name)
    {
        Assert.True(value.TryGetMember(name, out object? member));
        return Assert.IsType<T>(member);
    }

    sealed class PlainContext : InterpreterContext
    {
    }
}
