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

    /// <summary>Режим «Чанки»: подписи полей идут X, Y, Z; иначе X, Z, Y.</summary>
    bool ChunkMode { get; }

    /// <summary>Подпись второго поля в текущем режиме.</summary>
    string SecondAxisLabel { get; }

    /// <summary>Подпись третьего поля в текущем режиме.</summary>
    string ThirdAxisLabel { get; }
}
