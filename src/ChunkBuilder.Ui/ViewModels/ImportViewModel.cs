using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Старый экран «Импорт»: центральный чанк и файл .bsbuild. Вся работа с архивом
/// выполняется Core-бэкендом HomeViewModel; здесь только состояние для старого макета.
/// </summary>
public sealed class ImportViewModel : ViewModelBase
{
    private readonly HomeViewModel home;

    public ImportViewModel(HomeViewModel home)
    {
        this.home = home;

        StartCommand = new RelayCommand(() =>
        {
            home.SelectedOperation = OperationType.Import;
            if (home.RunCommand.CanExecute(null))
                home.RunCommand.Execute(null);
        }, CanStart);
        PickFileCommand = new RelayCommand(() => home.PickImportFileCommand.Execute(null));
        OpenWorldPickerCommand = new RelayCommand(() => home.OpenWorldPickerCommand.Execute(null));

        home.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(HomeViewModel.WorldPath))
            {
                OnPropertyChanged(nameof(HasWorld));
                OnPropertyChanged(nameof(WorldPath));
                OnPropertyChanged(nameof(WorldName));
            }
            if (args.PropertyName is nameof(HomeViewModel.ImportFileName) or nameof(HomeViewModel.HasImportFile))
            {
                OnPropertyChanged(nameof(HasFile));
                OnPropertyChanged(nameof(FileInfoText));
            }
            if (args.PropertyName is nameof(HomeViewModel.Status))
                OnPropertyChanged(nameof(Status));
            if (args.PropertyName is nameof(HomeViewModel.IsBusy))
                OnPropertyChanged(nameof(IsBusy));
            ((RelayCommand)StartCommand).NotifyCanExecuteChanged();
        };
    }

    public event Action<string>? ToastRequested;

    public ICommand StartCommand { get; }
    public ICommand PickFileCommand { get; }
    public ICommand OpenWorldPickerCommand { get; }

    /// <summary>Drag&amp;drop разрешён только на Desktop: SAF не даёт гарантированный локальный путь.</summary>
    public bool AllowDropFiles => !OperatingSystem.IsAndroid();

    public string WorldPath => home.WorldPath;
    public string WorldName => string.IsNullOrWhiteSpace(home.WorldPath)
        ? string.Empty
        : WorldPaths.WorldName(home.WorldPath);
    public bool HasWorld => home.HasWorld;

    public string ImportFile => home.ImportFileName;
    public bool HasFile => home.HasImportFile;

    public string FileInfoText => !HasFile
        ? "Файл не выбран."
        : ImportFile + " · готов к импорту.";

    public int CenterX { get => home.CenterX; set => home.CenterX = value; }
    public int CenterY { get => home.CenterY; set => home.CenterY = value; }
    public int CenterZ { get => home.CenterZ; set => home.CenterZ = value; }

    public bool IsBusy => home.IsBusy;
    public string Status => home.Status;

    public void SetFile(string path) => home.SetImportPath(path);

    public void AcceptDroppedFile(string path)
    {
        SetFile(path);
        ToastRequested?.Invoke("Файл принят: " + Path.GetFileName(path));
    }

    private bool CanStart() => !home.IsBusy && home.HasWorld && home.HasImportFile;

    public string CenterText => string.Format(
        CultureInfo.GetCultureInfo("ru-RU"),
        "HUD ({0}, {1}, {2})",
        CenterX,
        CenterY,
        CenterZ);
}
