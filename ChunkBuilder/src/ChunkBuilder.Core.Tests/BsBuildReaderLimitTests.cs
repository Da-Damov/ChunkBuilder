using System.IO;
using System.IO.Compression;
using ChunkBuilder;
using Xunit;

namespace ChunkBuilder.Core.Tests;

public class BsBuildReaderLimitTests
{
    const long MaxUnpackedBytes = 512L * 1024 * 1024;

    static MemoryStream WriteTinyArchive()
    {
        var plan = new BsBuildPlan { WorldPath = "/tmp/SomeWorld", Span = new ChunkSpan(0, 0, 0, 0, 0, 0) };
        plan.Entries.Add(new BsBuildEntry
        {
            ArchivePath = "chunks/0_0_0/0_0_0.chunk",
            SourcePath = "",
            Kind = "chunk",
            Bytes = ChunkFiles.CreatePayload((ushort)8, 3)
        });

        var stream = new MemoryStream();
        BsBuildResult write = BsBuildWriter.WriteToStream(plan, stream);
        Assert.True(write.Ok);
        return stream;
    }

    static long ActualUnpackedBytes(MemoryStream stream)
    {
        stream.Position = 0;
        long total = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            using Stream source = entry.Open();
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            total += buffer.Length;
        }

        return total;
    }

    [Fact]
    public void UnpackedLimit_MatchesActualBytes_ArchiveIsAccepted()
    {
        using var stream = WriteTinyArchive();
        long actual = ActualUnpackedBytes(stream);

        stream.Position = 0;
        BsBuildReadResult read = BsBuildReader.Read(stream, "", actual);

        Assert.True(read.Ok, "errors=" + string.Join("; ", read.Errors) + " archive=" + (read.Archive != null));
        Assert.NotNull(read.Archive);
        Assert.Equal(1, read.Archive!.ChunkCount);
        Assert.False(read.Archive.HasSign);
    }

    [Fact]
    public void UnpackedLimit_BelowActualBytes_RejectsWithLimitError()
    {
        using var stream = WriteTinyArchive();
        long actual = ActualUnpackedBytes(stream);

        stream.Position = 0;
        BsBuildReadResult read = BsBuildReader.Read(stream, "", actual - 1);

        Assert.True(!read.Ok);
        Assert.True(read.Errors.Count > 0);
        Assert.True(read.Errors[0].Contains("Архив больше лимита", StringComparison.Ordinal));
    }

    [Fact]
    public void PublicOverload_UsesProductionLimit_AndAcceptsTinyArchive()
    {
        using var stream = WriteTinyArchive();
        stream.Position = 0;
        BsBuildReadResult read = BsBuildReader.Read(stream, "tiny.bsbuild");

        Assert.True(read.Ok);
        Assert.NotNull(read.Archive);
        Assert.Equal(1, read.Archive!.ChunkCount);
        Assert.Equal("tiny.bsbuild", read.SourcePath);
    }

    [Fact]
    public void UnpackedLimit_ExposesProductionConstant()
    {
        using var stream = WriteTinyArchive();
        stream.Position = 0;
        Assert.Equal(512L * 1024 * 1024, BsBuildReader.MaxUnpackedBytes);
        _ = BsBuildReader.Read(stream, "", BsBuildReader.MaxUnpackedBytes);
    }
}
