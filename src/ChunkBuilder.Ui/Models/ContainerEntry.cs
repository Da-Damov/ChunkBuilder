namespace ChunkBuilder.Models;

/// <summary>Строка списка контейнеров на вкладке «Миры». Данные берутся из Core.</summary>
public sealed class ContainerEntry
{
    public required string Kind { get; init; } // chest | sign
    public required HudPoint Point { get; init; }
    public required string Summary { get; init; }
    public required string FilePath { get; init; }
    public bool Valid { get; init; } = true;

    /// <summary>Предметы сундука в формате Core.</summary>
    public IReadOnlyList<ChestItem> Items { get; init; } = Array.Empty<ChestItem>();

    /// <summary>Четыре строки таблички.</summary>
    public IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();

    /// <summary>Ключ иконки из Assets/Icons (имя файла без расширения).</summary>
    public string IconKey => Kind == "chest" ? "chest" : "sign";
    public string Position => $"({Point.ScreenX}, {Point.ScreenY}, {Point.ScreenZ})";
    public string Title => (Kind == "chest" ? "Сундук " : "Табличка ") + Position;
    public string KindText => Kind == "chest" ? "Сундук" : "Табличка";
}
