namespace ChunkBuilder.Models;

/// <summary>
/// UI-DTO с описанием предстоящей операции. Создаётся ViewModel, проверяется Core.
/// Никакой записи файлов здесь нет.
/// </summary>
public sealed record OperationPlan(
    OperationKind Kind,
    string WorldPath,
    ChunkSpan Span,
    int ChunkCount,
    ushort BlockId,
    byte Data,
    AirLightMode Light,
    string? FilePath,
    string? TargetWorldPath,
    ChunkPoint Offset,
    CollisionPolicy Collision,
    string Description)
{
    public static OperationPlan Empty { get; } = new(
        OperationKind.Fill,
        string.Empty,
        default,
        0,
        0,
        0,
        AirLightMode.Keep,
        null,
        null,
        default,
        CollisionPolicy.Skip,
        "План ещё не подготовлен.");

    public string BoundaryText =>
        $"чанки ({Span.Cx0}, {Span.Cy0}, {Span.Cz0}) – ({Span.Cx1}, {Span.Cy1}, {Span.Cz1}), " +
        $"блоки X {Span.OriginX}..{Span.LastX}, Y {Span.OriginY}..{Span.LastY}, Z {Span.OriginZ}..{Span.LastZ}";
}
