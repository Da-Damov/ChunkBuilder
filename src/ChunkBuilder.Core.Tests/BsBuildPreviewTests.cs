using System;
using System.IO;
using System.Linq;
using System.Threading;
using ChunkBuilder;
using Xunit;

namespace ChunkBuilder.Core.Tests;

public class BsBuildPreviewTests
{
    static string WriteArchive(TestWorld world, TestWorld data, ChunkSpan span)
    {
        BsBuildPlan plan = BsBuildWriter.BuildPlan(world.Root, span);
        Assert.True(plan.Ok, string.Join("; ", plan.Errors));
        string path = Path.Combine(data.Root, "preview.bsbuild");
        BsBuildResult result = BsBuildWriter.Write(plan, path, new DataPaths(data.Root), new OperationOptions());
        Assert.Equal("ok", result.Status);
        return path;
    }

    [Fact]
    public void Preview_BuildsHeightmapFromTopBlocksWithoutWriting()
    {
        using var src = TestWorld.Create("preview-src");
        using var data = TestWorld.Create("preview-data");
        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 3);
        ChunkFiles.WriteFilled(src.Root, 1, 0, 0, 9, 4);
        string archive = WriteArchive(src, data, new ChunkSpan(0, 0, 0, 1, 0, 0));

        string[] before = Directory.GetFiles(data.Root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Heightmap map = BsBuildPreview.Run(new BsBuildPreviewOptions { BuildPath = archive });
        string[] after = Directory.GetFiles(data.Root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();

        Assert.Equal(before, after);
        Assert.Equal(64, map.Width);
        Assert.Equal(32, map.Depth);
        Assert.Equal(1, map.Step);
        Assert.Equal(32, map.SurfaceY[map.Index(0, 0)]);
        Assert.Equal(WorldGenerator.Stone, map.TopBlockId[map.Index(0, 0)]);
        Assert.Equal(WorldGenerator.Sand, map.TopBlockId[map.Index(32, 0)]);
        Assert.False(map.WaterLevelTint);
    }

    [Fact]
    public void Preview_StepRaisesToKeepTheMapSmall()
    {
        Assert.Equal(1, BsBuildPreview.EffectiveStep(64, 1));
        Assert.Equal(2, BsBuildPreview.EffectiveStep(512, 1));
        Assert.Equal(8, BsBuildPreview.EffectiveStep(64, 8));

        using var src = TestWorld.Create("preview-step-src");
        using var data = TestWorld.Create("preview-step-data");
        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 0);
        ChunkFiles.WriteFilled(src.Root, 1, 0, 0, 9, 0);
        string archive = WriteArchive(src, data, new ChunkSpan(0, 0, 0, 1, 0, 0));

        Heightmap map = BsBuildPreview.Run(new BsBuildPreviewOptions { BuildPath = archive, Step = 8 });

        Assert.Equal(8, map.Step);
        Assert.Equal(63 / 8 + 1, map.Width);
        Assert.Equal(31 / 8 + 1, map.Depth);
    }

    [Fact]
    public void Preview_CancellationIsHonoured()
    {
        using var src = TestWorld.Create("preview-cancel-src");
        using var data = TestWorld.Create("preview-cancel-data");
        ChunkFiles.WriteFilled(src.Root, 0, 0, 0, 8, 0);
        string archive = WriteArchive(src, data, new ChunkSpan(0, 0, 0, 0, 0, 0));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => BsBuildPreview.Run(
            new BsBuildPreviewOptions { BuildPath = archive, CancellationToken = cancellation.Token }));
    }
}
