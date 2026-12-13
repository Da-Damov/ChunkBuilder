using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

/// <summary>Synthetic preset folder for tests: script, manifest and layer assets (v2).</summary>
public sealed class PresetFixture : IDisposable
{
    public PresetFixture(string label = "preset")
    {
        Root = TestWorld.Create(label, seed: null);
        DataRoot = Path.Combine(Root.Root, "data");
        PresetsRoot = Path.Combine(DataRoot, "Presets");
        BuiltInRoot = Path.Combine(Root.Root, "builtin");
        Directory.CreateDirectory(PresetsRoot);
        Directory.CreateDirectory(BuiltInRoot);
        Directory.CreateDirectory(DataRoot);
        Paths = new PresetPaths(DataRoot, BuiltInRoot);
        Service = new PresetService(Paths);
    }

    public TestWorld Root { get; }
    public string PresetsRoot { get; }
    public string BuiltInRoot { get; }
    public string DataRoot { get; }
    public PresetPaths Paths { get; }
    public PresetService Service { get; }

    /// <summary>Writes a preset folder with a default v2 layer folder <c>layers/01-слой</c>.</summary>
    public string WritePreset(string folder, string? manifest = null, bool withScript = true,
        string? layerJson = null)
    {
        string dir = Path.Combine(PresetsRoot, folder);
        Directory.CreateDirectory(dir);
        string layerFolder = "layers/01-слой";
        if (withScript)
        {
            Directory.CreateDirectory(Path.Combine(dir, layerFolder));
            File.WriteAllText(Path.Combine(dir, layerFolder, "layer.json"),
                layerJson ?? PresetTestData.LayerJson("layer", "Слой"));
            Directory.CreateDirectory(Path.Combine(dir, layerFolder, "scripts"));
            File.WriteAllText(Path.Combine(dir, layerFolder, "scripts", "генераторы.cubic"),
                PresetTestData.GeneratorScript);
        }
        File.WriteAllText(Path.Combine(dir, PresetJson.FileName), manifest ?? PresetTestData.Manifest(folder));
        return dir;
    }

    public void Dispose() => Root.Dispose();
}

public static class PresetTestData
{
    public const string GeneratorScript =
        "@генератор(\"г\")\n" +
        "функция г(чанк):\n" +
        "    параметр высота = 10\n" +
        "    параметр блок = \"stone\"\n" +
        "    чанк.заполнить(блок, 0, высота)\n";

    public static string LayerJson(string id, string name,
        string stepJson = null)
    {
        string step = stepJson ?? "{ \"id\": \"surface\", \"script\": \"scripts/генераторы.cubic\", "
            + "\"generator\": \"г\", \"parameters\": { \"высота\": 5 } }";
        return "{ \"schemaVersion\": 1, \"id\": \"" + id + "\", \"name\": \"" + name
            + "\", \"steps\": [" + step + "] }";
    }

    public static string Manifest(string id, string name = "Пресет", string layers = null)
    {
        if (layers == null)
            layers = "\"layers/01-слой\"";
        return "{ \"schemaVersion\": 2, \"id\": \"" + id + "\", \"name\": \"" + name + "\", "
           + "\"layers\": [" + layers + "] }";
    }

    /// <summary>
    /// Writes a v2 .bsbuild with one chunk, one chest and one sign. The build chunk has stone at
    /// (0,0,0) and gold at (20,0,20); the chest is at global (17,0,16) and the sign at (1,0,0).
    /// </summary>
    public static string WriteBuild(string path)
    {
        var plan = new BsBuildPlan
        {
            WorldPath = "synthetic",
            Span = new ChunkSpan(0, 0, 0, 0, 0, 0)
        };

        var blocks = new (ushort Id, byte Data)[ChunkFiles.TotalBlocks];
        for (int i = 0; i < blocks.Length; i++)
            blocks[i] = (1, 0);
        blocks[ChunkBuffer.Index(0, 0, 0)] = (8, 1);
        blocks[ChunkBuffer.Index(20, 0, 20)] = (12, 1);
        plan.Entries.Add(new BsBuildEntry
        {
            ArchivePath = "chunks/0_0_0/0_0_0.chunk",
            Kind = "chunk",
            Bytes = ChunkRle.Pack(blocks)
        });
        plan.Entries.Add(new BsBuildEntry
        {
            ArchivePath = "chests/0_0_0/17_0_16.chest",
            Kind = "chest",
            Bytes = ChestFile.Build(new[] { new ChestItem("Apple", 0, 3) })
        });
        plan.Entries.Add(new BsBuildEntry
        {
            ArchivePath = "Sign",
            Kind = "sign",
            Bytes = SignFile.Build(new[] { new SignEntry(1, 0, 0, "т") })
        });

        using var stream = new MemoryStream();
        BsBuildResult result = BsBuildWriter.WriteToStream(plan, stream);
        Assert.Equal("ok", result.Status);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, stream.ToArray());
        return path;
    }

    public static (ushort Id, byte Data)[] Unpack(string chunkPath)
    {
        byte[] bytes = File.ReadAllBytes(chunkPath);
        Assert.True(ChunkRle.TryValidate(bytes, out string error), error);
        Assert.True(ChunkRle.TryUnpack(bytes, out (ushort Id, byte Data)[] blocks, out error), error);
        return blocks;
    }
}
