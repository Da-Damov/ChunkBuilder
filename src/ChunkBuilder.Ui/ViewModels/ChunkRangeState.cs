using System.Globalization;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// State of the chunk range editor for the 'Generation' section.
/// Holds coordinate and chunk fields as strings; not reset on section change.
/// Координаты — X, Z, Y (HUD); чанки — X, Y, Z (как в имени cx_cy_cz.chunk).
/// </summary>
public sealed class ChunkRangeState : ViewModelBase
{
    private string fromXText = "";
    private string fromYText = "";
    private string fromZText = "";
    private string toXText = "";
    private string toYText = "";
    private string toZText = "";
    private bool chunkMode = false; // false = coordinates mode, true = chunks mode

    /// <summary>Координата X «От» (HUD порядок X, Z, Y).</summary>
    public string FromXText
    {
        get => fromXText;
        set => SetProperty(ref fromXText, value);
    }

    /// <summary>Координата Z «От» (HUD порядок X, Z, Y).</summary>
    public string FromYText
    {
        get => fromYText;
        set => SetProperty(ref fromYText, value);
    }

    /// <summary>Координата Y «От» (HUD порядок X, Z, Y).</summary>
    public string FromZText
    {
        get => fromZText;
        set => SetProperty(ref fromZText, value);
    }

    /// <summary>Координата X «До» (HUD порядок X, Z, Y).</summary>
    public string ToXText
    {
        get => toXText;
        set => SetProperty(ref toXText, value);
    }

    /// <summary>Координата Z «До» (HUD порядок X, Z, Y).</summary>
    public string ToYText
    {
        get => toYText;
        set => SetProperty(ref toYText, value);
    }

    /// <summary>Координата Y «До» (HUD порядок X, Z, Y).</summary>
    public string ToZText
    {
        get => toZText;
        set => SetProperty(ref toZText, value);
    }

    /// <summary>Режим «Чанки»: когда включен, поля вводятся как X Y Z (как в cx_cy_cz.chunk).</summary>
    public bool ChunkMode
    {
        get => chunkMode;
        set
        {
            if (SetProperty(ref chunkMode, value))
                OnPropertyChanged(nameof(CoordinateMode));
        }
    }

    /// <summary>Обратное к <see cref="ChunkMode"/>: тумблер «Чанки ↔ Координаты».</summary>
    public bool CoordinateMode
    {
        get => !chunkMode;
        set => ChunkMode = !value;
    }

    /// <summary>Пустое поле «До» означает один чанк (не ограничивать диапазон).</summary>
    public bool ToIsEmpty
    {
        get
        {
            // Пустое «До» если все три поля пустые
            return string.IsNullOrWhiteSpace(ToXText) && string.IsNullOrWhiteSpace(ToYText) && string.IsNullOrWhiteSpace(ToZText);
        }
    }

    /// <summary>Пустое поле «От» означает начало мира.</summary>
    public bool FromIsEmpty
    {
        get
        {
            return string.IsNullOrWhiteSpace(FromXText) && string.IsNullOrWhiteSpace(FromYText) && string.IsNullOrWhiteSpace(FromZText);
        }
    }

    /// <summary>
    /// Диапазон чанков из введённых полей. Пустое поле «От» = 0, пустое «До» = один чанк
    /// (по каждому полю — значение «От»). Невалидный текст сохраняется в поле, а диапазон
    /// считается незаданным. В режиме «Чанки» поля идут X, Y, Z; в «Координатах» — X, Z, Y.
    /// </summary>
    public bool TryGetSpan(out ChunkSpan span)
    {
        span = default;
        if (!TryRead(FromXText, 0, out int fromX)
            || !TryRead(FromYText, 0, out int fromY)
            || !TryRead(FromZText, 0, out int fromZ)
            || !TryRead(ToXText, fromX, out int toX)
            || !TryRead(ToYText, fromY, out int toY)
            || !TryRead(ToZText, fromZ, out int toZ))
        {
            return false;
        }

        if (ChunkMode)
        {
            span = new ChunkSpan(
                Math.Min(fromX, toX), Math.Min(fromY, toY), Math.Min(fromZ, toZ),
                Math.Max(fromX, toX), Math.Max(fromY, toY), Math.Max(fromZ, toZ));
            return true;
        }

        span = ChunkSpan.Between(new HudPoint(fromX, fromY, fromZ), new HudPoint(toX, toY, toZ));
        return true;
    }

    /// <summary>Диапазон задан и в полях нет невалидного текста.</summary>
    public bool HasSpan => TryGetSpan(out _);

    static bool TryRead(string? text, int fallback, out int value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = fallback;
            return true;
        }

        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public ChunkRangeState()
    {
        // По умолчанию пустые поля — значит «один чанк» в'origine (0,0,0)"
        FromXText = "";
        FromYText = "";
        FromZText = "";
        ToXText = "";
        ToYText = "";
        ToZText = "";
    }
}