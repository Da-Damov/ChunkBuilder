using System.Text.Json.Serialization;

namespace ChunkBuilder;

/// <summary>A coordinate triple with stable JSON keys (HUD axes or world block axes).</summary>
public sealed record PlanPoint(
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("z")] int Z);

/// <summary>Inclusive world block bounds of a preview.</summary>
public sealed record PlanBlockBounds(
    [property: JsonPropertyName("minX")] int MinX,
    [property: JsonPropertyName("minY")] int MinY,
    [property: JsonPropertyName("minZ")] int MinZ,
    [property: JsonPropertyName("maxX")] int MaxX,
    [property: JsonPropertyName("maxY")] int MaxY,
    [property: JsonPropertyName("maxZ")] int MaxZ);

/// <summary>HUD (counter) bounds of a preview; null when the plan has no span.</summary>
public sealed record PlanHudBounds(
    [property: JsonPropertyName("from")] PlanPoint From,
    [property: JsonPropertyName("to")] PlanPoint To);

/// <summary>
/// Stable, immutable preview contract shared by UI and CLI. It contains only values:
/// no payload delegates, no live lists and no disk access.
/// </summary>
public sealed record OperationPlanDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("worldPath")] string WorldPath,
    [property: JsonPropertyName("worldName")] string WorldName,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("needsBackup")] bool NeedsBackup,
    [property: JsonPropertyName("chunkCount")] int ChunkCount,
    [property: JsonPropertyName("blocks")] PlanBlockBounds? Blocks,
    [property: JsonPropertyName("hud")] PlanHudBounds? Hud,
    [property: JsonPropertyName("create")] string[] Create,
    [property: JsonPropertyName("overwrite")] string[] Overwrite,
    [property: JsonPropertyName("delete")] string[] Delete,
    [property: JsonPropertyName("skip")] string[] Skip,
    [property: JsonPropertyName("backupAlso")] string[] BackupAlso,
    [property: JsonPropertyName("warnings")] string[] Warnings,
    [property: JsonPropertyName("errors")] string[] Errors,
    [property: JsonPropertyName("actionableCount")] int ActionableCount);

public static class OperationPlanContract
{
    public static OperationPlanDto ToDto(this OperationPlan plan)
    {
        if (plan is null)
            throw new ArgumentNullException(nameof(plan));

        PlanBlockBounds? blocks = null;
        PlanHudBounds? hud = null;
        if (plan.Span is { } span)
        {
            // HUD counter is (X, Z, Y) = world (X, Y, Z).
            blocks = new PlanBlockBounds(span.OriginX, span.OriginY, span.OriginZ,
                span.LastX, span.LastY, span.LastZ);
            hud = new PlanHudBounds(
                new PlanPoint(span.OriginX, span.OriginZ, span.OriginY),
                new PlanPoint(span.LastX, span.LastZ, span.LastY));
        }

        return new OperationPlanDto(
            plan.Type.ToString().ToLowerInvariant(),
            plan.WorldPath,
            plan.WorldName,
            plan.Description,
            plan.NeedsBackup,
            plan.ChunkCount,
            blocks,
            hud,
            plan.Create.ToArray(),
            plan.Overwrite.ToArray(),
            plan.Delete.ToArray(),
            plan.Skip.ToArray(),
            plan.BackupAlso.ToArray(),
            plan.Warnings.ToArray(),
            plan.Errors.ToArray(),
            plan.ActionableCount);
    }
}
