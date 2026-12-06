using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>
/// Диалог мягкого лимита: «Пропустить» (весь диапазон) или «Ограничить»
/// (первые 8192 чанка в порядке перечисления диапазона).
/// </summary>
public sealed class LimitDialogViewModel : ViewModelBase
{
    public LimitDialogViewModel(long planned, long limit)
    {
        Planned = planned;
        Limit = limit;
        SkipCommand = new RelayCommand(() => Closed?.Invoke(LimitChoice.ProcessAll));
        LimitCommand = new RelayCommand(() => Closed?.Invoke(LimitChoice.Limit));
        CancelCommand = new RelayCommand(() => Closed?.Invoke(null));
    }

    public event Action<LimitChoice?>? Closed;

    public long Planned { get; }
    public long Limit { get; }

    public string Title => "Лимит чанков";
    public string PlannedText => "В диапазоне " + Planned.ToString(CultureInfo.InvariantCulture) + " чанков.";
    public string LimitText => "Мягкий лимит за один запуск: " + Limit.ToString(CultureInfo.InvariantCulture) + ".";
    public string SkipHint => "«Пропустить» — продолжить с введённым числом чанков.";
    public string LimitHint => "«Ограничить» — обработать первые "
        + Limit.ToString(CultureInfo.InvariantCulture)
        + " чанка в порядке перечисления диапазона; исходный диапазон останется для сглаживания краёв.";

    public ICommand SkipCommand { get; }
    public ICommand LimitCommand { get; }
    public ICommand CancelCommand { get; }
}
