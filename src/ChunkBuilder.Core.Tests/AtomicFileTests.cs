using System;
using System.IO;
using ChunkBuilder;
using Xunit;

namespace ChunkBuilder.Core.Tests;

public class AtomicFileTests
{
    [Fact]
    public void WriteFrom_WithinLimit_WritesBytesAndReturnsCount()
    {
        using var world = TestWorld.Create("CoreTests-Atomic-Limit");
        string path = Path.Combine(world.Root, "file.bin");
        using var source = new MemoryStream(new byte[] { 1, 2, 3 });

        long written = AtomicFile.WriteFrom(path, source, 3);

        Assert.Equal(3, written);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
    }

    [Fact]
    public void WriteFrom_OverLimit_LeavesNoTargetAndNoTemp()
    {
        using var world = TestWorld.Create("CoreTests-Atomic-OverLimit");
        string path = Path.Combine(world.Root, "file.bin");
        using var source = new MemoryStream(new byte[] { 1, 2, 3, 4 });

        Assert.Throws<InvalidDataException>(() => AtomicFile.WriteFrom(path, source, 3));

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + AtomicFile.TempSuffix));
    }
}
