using CommunityToolkit.Mvvm.ComponentModel;

namespace ChunkBuilder.Models;

/// <summary>Демонстрационная запись контейнера в выделенном диапазоне.</summary>
public sealed class ContainerEntry
{
    public required string Kind { get; init; } // chest | sign
    public required string Position { get; init; }
    public required string Summary { get; init; }

    /// <summary>Содержимое сундука (для таблички пусто).</summary>
    public List<ChestItem> Items { get; init; } = new();

    /// <summary>Четыре строки таблички (для сундука пусто).</summary>
    public List<string> Lines { get; init; } = new();

    public string Icon => Kind == "chest" ? "📦" : "🪧";
    public string Title => (Kind == "chest" ? "Сундук " : "Табличка ") + Position;
}

/// <summary>Одна ячейка сундука.</summary>
public sealed class ChestItem : ObservableObject
{
    private string blockName = string.Empty;
    private int count = 1;
    private int data;

    public string BlockName { get => blockName; set => SetProperty(ref blockName, value); }
    public int Count { get => count; set => SetProperty(ref count, value); }
    public int Data { get => data; set => SetProperty(ref data, value); }
}
