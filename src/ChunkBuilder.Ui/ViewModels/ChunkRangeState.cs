namespace ChunkBuilder.ViewModels;

/// <summary>
/// State of the chunk range editor for the 'Generation' section.
/// Holds coordinate and chunk fields as strings; not reset on section change.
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
        set => SetProperty(ref chunkMode, value);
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