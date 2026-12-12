namespace ChunkBuilder.ViewModels;

/// <summary>
/// ViewModel for chunk range editor. Implements IChunkRangeEditor for ChunkRangePicker.
/// Holds a ChunkRangeState that is preserved across section changes and converts the
/// entered text into a <see cref="ChunkSpan"/> for the 'Generation' plan, preview and run.
/// </summary>
public sealed class ChunkRangeViewModel : ViewModelBase, IChunkRangeEditor
{
    readonly ChunkRangeState state;

    public ChunkRangeViewModel()
    {
        state = new ChunkRangeState();
        ForwardStateChanges();
    }

    public ChunkRangeViewModel(ChunkRangeState state)
    {
        this.state = state;
        ForwardStateChanges();
    }

    void ForwardStateChanges()
    {
        // Поля диапазона правятся через ChunkRangePicker (потеря фокуса/Enter) и через
        // прямые присваивания в тестах: уведомления state поднимаются здесь, чтобы
        // GenerationViewModel пересчитала план, запуск и превью.
        state.PropertyChanged += (_, args) =>
        {
            OnPropertyChanged(args.PropertyName);
            if (args.PropertyName == nameof(ChunkRangeState.ChunkMode))
            {
                OnPropertyChanged(nameof(CoordinateMode));
                OnPropertyChanged(nameof(SecondAxisLabel));
                OnPropertyChanged(nameof(ThirdAxisLabel));
            }
        };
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

    /// <summary>Тумблер «Чанки ↔ Координаты»: включено — ввод в координатах.</summary>
    public bool CoordinateMode
    {
        get => state.CoordinateMode;
        set => state.CoordinateMode = value;
    }

    /// <summary>Подпись второго поля: в «Чанках» — Y, в «Координатах» — Z.</summary>
    public string SecondAxisLabel => state.ChunkMode ? "Y" : "Z";

    /// <summary>Подпись третьего поля: в «Чанках» — Z, в «Координатах» — Y.</summary>
    public string ThirdAxisLabel => state.ChunkMode ? "Z" : "Y";

    /// <summary>Диапазон из введённых полей; false — в полях есть невалидный текст.</summary>
    public bool TryGetSpan(out ChunkSpan span) => state.TryGetSpan(out span);

    /// <summary>Текущий диапазон или пустой при невалидном вводе.</summary>
    public ChunkSpan Span => state.TryGetSpan(out ChunkSpan span) ? span : default;

    /// <summary>Диапазон задан и готов для плана/запуска.</summary>
    public bool HasSpan => state.HasSpan;
}
