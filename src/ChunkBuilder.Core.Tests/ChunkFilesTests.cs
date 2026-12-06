using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ChunkBuilder;
using Xunit;

namespace ChunkBuilder.Core.Tests;

public class ChunkFilesTests
{
    [Fact]
    public void CreatePayload_IsSingleSolidRunOfTotalBlocks()
    {
        byte[] payload = ChunkFiles.CreatePayload((ushort)8, 3);

        Assert.Equal(7, payload.Length);
        Assert.Equal(1, payload[0] | (payload[1] << 8));
        Assert.Equal(32768, payload[2] | (payload[3] << 8));
        Assert.Equal(8, payload[4]);
        Assert.Equal(0, payload[5]);
        Assert.Equal(3, payload[6]);
    }

    [Fact]
    public void WriteFilled_WritesExpectedFileAndNoDummyFolder()
    {
        using var world = TestWorld.Create("CoreTests-ChunkFiles");
        string first = ChunkFiles.WriteFilled(world.Root, 3, 2, -2, 1, 0);

        string expected = Path.Combine(world.Root, "0_0_-1", "3_2_-2.chunk");
        Assert.Equal(expected, first);
        Assert.True(File.Exists(expected));
        Assert.True(!Directory.Exists(Path.Combine(world.Root, "0_0_-1", "dummy")));
        byte[] written = File.ReadAllBytes(expected);
        Assert.True(written.AsSpan().SequenceEqual(ChunkFiles.CreatePayload((ushort)1, 0)));
    }

    [Fact]
    public void RegionName_AndChunkName_FollowFrozenConventions()
    {
        Assert.Equal("0_0_-1", ChunkFiles.RegionName(1, 2, -3));
        Assert.Equal("1_2_-3.chunk", ChunkFiles.ChunkName(1, 2, -3));
    }

    [Fact]
    public void WorldPaths_NormalizeRelative_RejectsUnsafePaths()
    {
        Assert.Equal("chunks/0_0_0.chunk", ChunkBuilder.WorldPaths.NormalizeRelative("chunks/0_0_0.chunk"));
        Assert.Null(ChunkBuilder.WorldPaths.NormalizeRelative(null));
        Assert.Null(ChunkBuilder.WorldPaths.NormalizeRelative("../evil"));
        Assert.Null(ChunkBuilder.WorldPaths.NormalizeRelative("chunks/../evil"));
        Assert.Null(ChunkBuilder.WorldPaths.NormalizeRelative("/absolute/path"));
        Assert.Null(ChunkBuilder.WorldPaths.NormalizeRelative("C:/windows"));
        Assert.Null(ChunkBuilder.WorldPaths.NormalizeRelative("chunks/./0_0_0.chunk"));
    }

    [Fact]
    public void WorldPaths_WorldName_TrimsTrailingSeparators()
    {
        Assert.Equal("SomeWorld", ChunkBuilder.WorldPaths.WorldName("/tmp/opencode/SomeWorld/"));
        Assert.Equal("", ChunkBuilder.WorldPaths.WorldName(""));
    }
}
