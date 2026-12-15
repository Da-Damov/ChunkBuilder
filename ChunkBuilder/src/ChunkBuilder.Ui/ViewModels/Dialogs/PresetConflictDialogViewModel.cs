using System.Windows.Input;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>
/// Импорт пресета, у которого id уже занят: пропустить, перезаписать (старый уходит в .trash)
/// или импортировать под новым id.
/// </summary>
public sealed class PresetConflictDialogViewModel : ViewModelBase
{
    public PresetConflictDialogViewModel(string presetId)
    {
        PresetId = presetId ?? "";
        SkipCommand = new RelayCommand(() => Closed?.Invoke(PresetConflictChoice.Skip));
        OverwriteCommand = new RelayCommand(() => Closed?.Invoke(PresetConflictChoice.Overwrite));
        RenameCommand = new RelayCommand(() => Closed?.Invoke(PresetConflictChoice.Rename));
    }

    public event Action<PresetConflictChoice>? Closed;

    public string PresetId { get; }

    public string Title => "Пресет уже существует";
    public string Message => "Пресет «" + PresetId + "» уже есть в пользовательском каталоге.";
    public string SkipHint => "«Пропустить» — ничего не менять.";
    public string OverwriteHint => "«Перезаписать» — старый пресет уйдёт в .trash, новый займёт его место.";
    public string RenameHint => "«Переименовать» — импортировать как «" + PresetId + "-copy».";

    public ICommand SkipCommand { get; }
    public ICommand OverwriteCommand { get; }
    public ICommand RenameCommand { get; }
}
