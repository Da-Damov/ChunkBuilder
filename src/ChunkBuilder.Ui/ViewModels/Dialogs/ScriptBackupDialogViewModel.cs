using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Scripting;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>
/// Диалог бэкапа для большого скриптового прогона:
/// «Затронутые файлы» / «Без бэкапа» / «Отмена».
/// </summary>
public sealed class ScriptBackupDialogViewModel : ViewModelBase
{
    public ScriptBackupDialogViewModel(long plannedChunks, int threshold)
    {
        PlannedChunks = plannedChunks;
        Threshold = threshold;
        TouchedCommand = new RelayCommand(() => Closed?.Invoke(ScriptBackupMode.Touched));
        NoneCommand = new RelayCommand(() => Closed?.Invoke(ScriptBackupMode.None));
        CancelCommand = new RelayCommand(() => Closed?.Invoke(null));
    }

    public event Action<ScriptBackupMode?>? Closed;

    public long PlannedChunks { get; }
    public int Threshold { get; }

    public string Title => "Бэкап перед запуском";
    public string PlannedText =>
        "В диапазоне " + PlannedChunks.ToString(CultureInfo.InvariantCulture) + " чанков.";
    public string ThresholdText =>
        "Порог предупреждения: " + Threshold.ToString(CultureInfo.InvariantCulture) + ".";
    public string TouchedHint =>
        "«Затронутые файлы» — сохранить копии только тех чанков, которые будут записаны.";
    public string NoneHint =>
        "«Без бэкапа» — запустить быстрее, но без возможности откатить изменённые файлы.";
    public string CancelHint => "«Отмена» — ничего не записывать.";

    public ICommand TouchedCommand { get; }
    public ICommand NoneCommand { get; }
    public ICommand CancelCommand { get; }
}
