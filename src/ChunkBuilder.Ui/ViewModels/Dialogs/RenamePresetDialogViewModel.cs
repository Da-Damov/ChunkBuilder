using System.Windows.Input;

namespace ChunkBuilder.ViewModels.Dialogs;

/// <summary>
/// Конфликт имени пресета: ввод нового имени. «Переименовать» без непустого имени
/// не закрывает диалог; «Отмена» возвращает null.
/// </summary>
public sealed class RenamePresetDialogViewModel : ViewModelBase
{
    public RenamePresetDialogViewModel(string currentName, string suggestedName)
    {
        CurrentName = currentName ?? "";
        Name = suggestedName ?? "";
        RenameCommand = new RelayCommand(Rename);
        CancelCommand = new RelayCommand(Cancel);
    }

    public event Action<string?>? Closed;

    public string CurrentName { get; }

    public string Name { get; private set; }

    public string Title => "Имя пресета уже используется";

    public string Message => "Имя пресета «" + CurrentName + "» уже используется. Введите новое имя.";

    public ICommand RenameCommand { get; }

    public ICommand CancelCommand { get; }

    void Rename()
    {
        string trimmed = (Name ?? "").Trim();
        if (trimmed.Length == 0)
            return;
        Closed?.Invoke(trimmed);
    }

    void Cancel() => Closed?.Invoke(null);
}
