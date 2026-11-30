namespace ChunkBuilder.Models;

/// <summary>Строка списка контейнеров на вкладке «Миры». Данные берутся из Core.</summary>
public sealed class ContainerEntry : ObservableObject
{
    private bool isEditorOpen;

    public required string Kind { get; init; } // chest | sign
    public required HudPoint Point { get; init; }
    private string summary = string.Empty;
    private bool valid = true;
    private IReadOnlyList<ChestItem> items = Array.Empty<ChestItem>();
    private IReadOnlyList<string> warnings = Array.Empty<string>();

    public required string Summary
    {
        get => summary;
        set => SetProperty(ref summary, value);
    }
    public required string FilePath { get; init; }
    public bool Valid
    {
        get => valid;
        set => SetProperty(ref valid, value);
    }

    /// <summary>Предметы сундука.</summary>
    public IReadOnlyList<ChestItem> Items
    {
        get => items;
        set => SetProperty(ref items, value);
    }

    /// <summary>Четыре строки таблички.</summary>
    public IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();

    /// <summary>Предупреждения (round-trip gate, отсутствующий чанк).</summary>
    public IReadOnlyList<string> Warnings
    {
        get => warnings;
        set => SetProperty(ref warnings, value);
    }

    /// <summary>Редактор раскрывается только под этой строкой.</summary>
    public bool IsEditorOpen
    {
        get => isEditorOpen;
        set => SetProperty(ref isEditorOpen, value);
    }

    public bool IsChest => Kind == "chest";
    public bool IsSign => !IsChest;

    /// <summary>Ключ иконки из Assets/Icons (имя файла без расширения).</summary>
    public string IconKey => IsChest ? "chest" : "sign";
    public string Position => $"({Point.ScreenX}, {Point.ScreenY}, {Point.ScreenZ})";
    public string Title => (IsChest ? "Сундук " : "Табличка ") + Position;
    public string KindText => IsChest ? "Сундук" : "Табличка";
}
