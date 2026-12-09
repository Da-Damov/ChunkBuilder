namespace ChunkBuilder.ViewModels;

/// <summary>
/// ViewModel for chunk range editor. Implements IChunkRangeEditor for ChunkRangePicker.
/// Holds a ChunkRangeState that is preserved across section changes.
/// </summary>
public sealed class ChunkRangeViewModel : ViewModelBase, IChunkRangeEditor
{
    readonly ChunkRangeState state;

    public ChunkRangeViewModel()
    {
        state = new ChunkRangeState();
    }

    public ChunkRangeViewModel(ChunkRangeState state)
    {
        this.state = state;
    }

    public string FromXText
    {
        get => state.FromXText;
        set => state.FromXText = value;
    }

    public string FromYText
    {
        get => state.FromYText;
        set => state.FromYText = value;
    }

    public string FromZText
    {
        get => state.FromZText;
        set => state.FromZText = value;
    }

    public string ToXText
    {
        get => state.ToXText;
        set => state.ToXText = value;
    }

    public string ToYText
    {
        get => state.ToYText;
        set => state.ToYText = value;
    }

    public string ToZText
    {
        get => state.ToZText;
        set => state.ToZText = value;
    }

    public bool ChunkMode
    {
        get => state.ChunkMode;
        set => state.ChunkMode = value;
    }
}