namespace ChunkBuilder.ViewModels;

/// <summary>
/// Общий контракт редактора диапазона чанков для переиспользования ChunkRangePicker.
/// Координаты — HUD (X, Z, Y); преобразование в мир выполняет Core.
/// </summary>
public interface IChunkRangeEditor
{
    string FromXText { get; set; }
    string FromYText { get; set; }
    string FromZText { get; set; }
    string ToXText { get; set; }
    string ToYText { get; set; }
    string ToZText { get; set; }
}
