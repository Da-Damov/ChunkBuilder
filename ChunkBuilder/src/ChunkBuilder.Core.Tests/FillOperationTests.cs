using System;
using System.IO;
using System.IO.Compression;
using ChunkBuilder;
using Xunit;

namespace ChunkBuilder.Core.Tests;

public class FillOperationTests
{
    static ChunkSpan OneChunk() => new(0, 0, 0, 0, 0, 0);

    [Fact]
    public void BuildOperation_ProducesSingleCreateFileWithSolidPayload()
    {
        using var world = TestWorld.Create("CoreTests-Fill");
        OperationPlan plan = FillOperation.BuildOperation(world.Root, OneChunk(), new BlockEntry(8, "Stone", "Stone", "Камень"), 3);

        Assert.Equal(OperationType.Fill, plan.Type);
        Assert.Single(plan.Files);
        Assert.Equal(PlanAction.Create, plan.Files[0].Action);
        Assert.Equal(1, plan.ActionableCount);
        Assert.Equal(OneChunk(), plan.Span);
        Assert.Empty(plan.Errors);

        byte[] payload = plan.Files[0].Content!();
        Assert.Equal(7, payload.Length);
        Assert.Equal(1, payload[0] | (payload[1] << 8));
        Assert.Equal(32768, payload[2] | (payload[3] << 8));
        Assert.Equal(8, payload[4]);
        Assert.Equal(0, payload[5]);
        Assert.Equal(3, payload[6]);
    }

    [Fact]
    public void Validate_ReportsBlockAndSpanErrors()
    {
        using var world = TestWorld.Create("CoreTests-FillValidate");
        var errors = new System.Collections.Generic.List<string>();
        var warnings = new System.Collections.Generic.List<string>();

        FillOperation.Validate(world.Root, OneChunk(), new BlockEntry(0, "Air", "Air", "Воздух"), errors, warnings);
        Assert.True(errors.Count > 0);

        errors.Clear();
        FillOperation.Validate(world.Root, new ChunkSpan(0, 0, 0, 0, 0, 8192), new BlockEntry(8, "Stone", "Stone", "Камень"), errors, warnings);
        Assert.True(errors.Count > 0);
    }
}
