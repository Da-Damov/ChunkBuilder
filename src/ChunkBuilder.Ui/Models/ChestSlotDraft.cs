using System.Globalization;

namespace ChunkBuilder.Models;

/// <summary>Один из 16 слотов редактора сундука.</summary>
public sealed class ChestSlotDraft : ObservableObject
{
    private string name;
    private int data;
    private int count;
    private BlockEntry? selectedBlock;

    public ChestSlotDraft(int index, string name, int data, int count, bool occupied)
    {
        Index = index;
        this.name = name;
        this.data = data;
        this.count = count;
        IsOccupied = occupied;
    }

    public int Index { get; }
    public bool IsOccupied { get; }

    public string SlotLabel => (Index + 1).ToString(CultureInfo.InvariantCulture);

    public string Name
    {
        get => name;
        set => SetProperty(ref name, value);
    }

    public int Data
    {
        get => data;
        set => SetProperty(ref data, Math.Clamp(value, 0, 255));
    }

    public int Count
    {
        get => count;
        set => SetProperty(ref count, Math.Max(0, value));
    }

    /// <summary>Выбранный блок каталога; его Name становится значением ChestItem.Name.</summary>
    public BlockEntry? SelectedBlock
    {
        get => selectedBlock;
        set
        {
            if (SetProperty(ref selectedBlock, value) && value is BlockEntry block)
                Name = block.Name;
        }
    }
}
