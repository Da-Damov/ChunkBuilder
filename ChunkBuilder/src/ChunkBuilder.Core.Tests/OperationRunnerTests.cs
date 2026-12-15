using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ChunkBuilder;
using Xunit;

namespace ChunkBuilder.Core.Tests;

/// <summary>
/// Headless behavioural tests for OperationRunner outcomes. The cancelled-flag contract is
/// part of the public OperationResult surface, so every non-cancel path must report 0.
/// </summary>
public class OperationRunnerTests : IDisposable
{
    readonly string root;
    readonly DataPaths paths;
    readonly string world;
    readonly OperationRunner runner;

    public OperationRunnerTests()
    {
        this.root = Path.Combine(Path.GetTempPath(), "ChunkBuilder.Core.Tests-" + Guid.NewGuid().ToString("N"));
        this.paths = new DataPaths(Path.Combine(this.root, "data"));
        this.paths.EnsureCreated();
        this.world = Path.Combine(this.root, "World");
        Directory.CreateDirectory(this.world);
        this.runner = new OperationRunner(this.paths);
    }

    public void Dispose()
    {
        if (Directory.Exists(this.root))
            Directory.Delete(this.root, true);
    }

    static ChunkSpan OneChunk() => new(0, 0, 0, 0, 0, 0);

    OperationPlan FillPlan(string worldPath) =>
        FillOperation.BuildOperation(worldPath, OneChunk(), new BlockEntry(8, "Stone", "Stone", "Камень"), 3);

    [Fact]
    public void DryRun_DoesNotWriteAndReportsDryRun()
    {
        OperationResult result = this.runner.Run(this.FillPlan(this.world), new OperationOptions { DryRun = true });

        Assert.Equal("dry-run", result.Status);
        Assert.True(result.Ok);
        Assert.Equal(0, result.Written);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Deleted);
        Assert.Equal(0, result.Cancelled);
        Assert.True(result.NotWritten.Count == 0);
        Assert.True(!File.Exists(Path.Combine(this.world, "0_0_0", "0_0_0.chunk")));
    }

    [Fact]
    public void Fill_CreatesSolidChunkAndReportsOk()
    {
        OperationResult result = this.runner.Run(this.FillPlan(this.world));

        Assert.Equal("ok", result.Status);
        Assert.True(result.Ok);
        Assert.Equal(1, result.Written);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Deleted);
        Assert.Equal(0, result.Cancelled);
        Assert.Empty(result.Errors);
        Assert.True(result.NotWritten.Count == 0);

        string chunkFile = Path.Combine(this.world, "0_0_0", "0_0_0.chunk");
        Assert.True(File.Exists(chunkFile));
        byte[] written = File.ReadAllBytes(chunkFile);
        byte[] expected = ChunkFiles.CreatePayload((ushort)8, 3);
        Assert.True(written.Length == 7);
        Assert.True(written.AsSpan().SequenceEqual(expected));
    }

    [Fact]
    public void MissingWorld_ReportsErrorWithoutCancellation()
    {
        string missing = Path.Combine(this.root, "Missing");
        OperationResult result = this.runner.Run(this.FillPlan(missing));

        Assert.Equal("error", result.Status);
        Assert.True(!result.Ok);
        Assert.Equal(0, result.Written);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Cancelled);
        Assert.True(result.Errors.Count > 0);
    }

    [Fact]
    public void LockedWorld_ReportsErrorWithoutCancellation()
    {
        using WorldLock worldLock = WorldLock.Acquire(this.paths, this.world);
        OperationResult result = this.runner.Run(this.FillPlan(this.world));

        Assert.Equal("error", result.Status);
        Assert.True(!result.Ok);
        Assert.Equal(0, result.Written);
        Assert.Equal(0, result.Cancelled);
        Assert.True(result.Errors.Count > 0);
    }

    [Fact]
    public void StopOnError_DoesNotReportCancelled()
    {
        var plan = new OperationPlan { Type = OperationType.Fill, WorldPath = this.world, Description = "stop-on-error" };
        byte[] payload = ChunkFiles.CreatePayload((ushort)8, 3);
        plan.Files.Add(new OperationFile("../evil", PlanAction.Create, () => payload));
        plan.Files.Add(new OperationFile("0_0_0.chunk", PlanAction.Create, () => payload));

        OperationResult result = this.runner.Run(plan, new OperationOptions { ContinueOnError = false });

        Assert.Equal("error", result.Status);
        Assert.True(result.Failed > 0);
        Assert.Equal(0, result.Cancelled);
        Assert.True(result.Errors.Count > 0);
        Assert.True(result.NotWritten.Count == 1);
        Assert.Equal("0_0_0.chunk", result.NotWritten[0]);
    }

    [Fact]
    public void ContinueOnError_ReportsPartialWithoutCancellation()
    {
        var plan = new OperationPlan { Type = OperationType.Fill, WorldPath = this.world, Description = "continue" };
        byte[] payload = ChunkFiles.CreatePayload((ushort)8, 3);
        plan.Files.Add(new OperationFile("../evil", PlanAction.Create, () => payload));
        plan.Files.Add(new OperationFile("0_0_0.chunk", PlanAction.Create, () => payload));

        OperationResult result = this.runner.Run(plan, new OperationOptions { ContinueOnError = true });

        Assert.Equal("partial", result.Status);
        Assert.True(result.Written > 0);
        Assert.Equal(0, result.Cancelled);
    }

    [Fact]
    public void CancelledBeforeStart_ReportsAllUnwrittenAsCancelled()
    {
        var plan = new OperationPlan { Type = OperationType.Fill, WorldPath = this.world, Description = "cancel" };
        byte[] payload = ChunkFiles.CreatePayload((ushort)8, 3);
        plan.Files.Add(new OperationFile("0_0_0.chunk", PlanAction.Create, () => payload));
        plan.Files.Add(new OperationFile("0_1_0.chunk", PlanAction.Create, () => payload));

        OperationResult result = this.runner.Run(plan, new OperationOptions { CancellationToken = new CancellationToken(true) });

        Assert.Equal("cancelled", result.Status);
        Assert.True(!result.Ok);
        Assert.Equal(0, result.Written);
        Assert.Equal(2, result.Cancelled);
        Assert.True(result.NotWritten.Count == 2);
    }
}
