using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Старый экран «Импорт»: центральный чанк и файл .bsbuild. Вся работа с архивом
/// выполняется Core-бэкендом HomeViewModel; здесь только состояние для старого макета.
/// </summary>
public sealed class ImportViewModel : ViewModelBase
{
    private readonly HomeViewModel home;
    private bool isFullSha256Visible;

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
        ToggleFullSha256Command = new RelayCommand(() => IsFullSha256Visible = !IsFullSha256Visible);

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
            if (args.PropertyName is nameof(HomeViewModel.HasArchivePreview)
                or nameof(HomeViewModel.IsArchivePreviewBusy)
                or nameof(HomeViewModel.ArchivePreview))
            {
                OnPropertyChanged(nameof(HasArchivePreview));
                OnPropertyChanged(nameof(IsArchivePreviewBusy));
                OnPropertyChanged(nameof(PreviewOrigin));
                OnPropertyChanged(nameof(PreviewSize));
                OnPropertyChanged(nameof(PreviewCounts));
                OnPropertyChanged(nameof(PreviewSha256));
                OnPropertyChanged(nameof(PreviewFiles));
                OnPropertyChanged(nameof(PreviewFormatRows));
                OnPropertyChanged(nameof(PreviewWarnings));
                OnPropertyChanged(nameof(PreviewErrors));
                OnPropertyChanged(nameof(PreviewPlan));
                OnPropertyChanged(nameof(PreviewFullSha256));
                OnPropertyChanged(nameof(HasFullSha256));
                IsFullSha256Visible = false;
            }
            ((RelayCommand)StartCommand).NotifyCanExecuteChanged();
        };
    }

    public event Action<string>? ToastRequested;

    public ICommand StartCommand { get; }
    public ICommand PickFileCommand { get; }
    public ICommand OpenWorldPickerCommand { get; }
    public ICommand ToggleFullSha256Command { get; }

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

    public bool HasArchivePreview => home.HasArchivePreview;
    public bool IsArchivePreviewBusy => home.IsArchivePreviewBusy;
    public string PreviewOrigin => home.ArchivePreview?.OriginText ?? "—";
    public string PreviewSize => home.ArchivePreview?.SizeText ?? "—";
    public string PreviewCounts => home.ArchivePreview?.CountsText ?? "—";
    public string PreviewSha256 => home.ArchivePreview?.Sha256Text ?? "—";
    public string PreviewFullSha256 => home.ArchivePreview?.FullSha256Text ?? string.Empty;
    public bool HasFullSha256 => home.ArchivePreview?.HasFullSha256 == true;

    /// <summary>Полные хеши показываются только по запросу: короткие строки читаемее.</summary>
    public bool IsFullSha256Visible
    {
        get => isFullSha256Visible;
        set
        {
            if (!SetProperty(ref isFullSha256Visible, value))
                return;
            OnPropertyChanged(nameof(FullSha256ToggleLabel));
        }
    }

    public string FullSha256ToggleLabel => isFullSha256Visible
        ? "Скрыть полный SHA256"
        : "Показать полный SHA256";

    public string PreviewFiles => home.ArchivePreview?.FilesText ?? "—";
    public IReadOnlyList<ArchiveFilePreviewRow> PreviewFormatRows =>
        home.ArchiveFormatRows;
    public IReadOnlyList<string> PreviewWarnings =>
        home.ArchivePreview?.Warnings ?? Array.Empty<string>();
    public IReadOnlyList<string> PreviewErrors =>
        home.ArchivePreview?.Errors ?? Array.Empty<string>();
    public string PreviewPlan => home.ArchivePlanText;

    public void SetFile(string path) => home.SetImportPath(path);

    /// <summary>Вызывается представлением после копирования хешей в буфер обмена.</summary>
    public void NotifyFullSha256Copied() => ToastRequested?.Invoke("Полный SHA256 скопирован.");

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
