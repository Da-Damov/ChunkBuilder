using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ChunkBuilder;
using Xunit;

namespace ChunkBuilder.Core.Tests;

public class WorldPathsTests
{
    [Fact]
    public void NormalizeWorld_TrimsTrailingSeparators()
    {
        Assert.True(ChunkBuilder.WorldPaths.NormalizeWorld("/tmp/opencode/SomeWorld/") == "/tmp/opencode/SomeWorld");
    }

    [Fact]
    public void NormalizeRelative_RejectsUnsafePaths()
    {
        Assert.True(ChunkBuilder.WorldPaths.NormalizeRelative("chunks/0_0_0.chunk") == "chunks/0_0_0.chunk");
        Assert.True(ChunkBuilder.WorldPaths.NormalizeRelative(null) is null);
        Assert.True(ChunkBuilder.WorldPaths.NormalizeRelative("../evil") is null);
        Assert.True(ChunkBuilder.WorldPaths.NormalizeRelative("chunks/../evil") is null);
        Assert.True(ChunkBuilder.WorldPaths.NormalizeRelative("/absolute/path") is null);
        Assert.True(ChunkBuilder.WorldPaths.NormalizeRelative("C:/windows") is null);
        Assert.True(ChunkBuilder.WorldPaths.NormalizeRelative("chunks/./0_0_0.chunk") is null);
    }

    [Fact]
    public void WorldName_TrimsTrailingSeparators()
    {
        Assert.True(ChunkBuilder.WorldPaths.WorldName("/tmp/opencode/SomeWorld/") == "SomeWorld");
        Assert.True(ChunkBuilder.WorldPaths.WorldName("") == "");
    }
}
