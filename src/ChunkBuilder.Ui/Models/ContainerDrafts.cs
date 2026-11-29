namespace ChunkBuilder.Models;

/// <summary>Черновик правки сундука в памяти UI; запись на диск — отдельные кнопки Core.</summary>
public sealed record ChestDraft(HudPoint Point, int Slot, string ItemName, byte Data, uint Count);

/// <summary>Черновик правки таблички в памяти UI.</summary>
public sealed record SignDraft(HudPoint Point, string Text);
