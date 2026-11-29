using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

/// <summary>Экран «Импорт» из прототипа: центральный чанк + файл .bsbuild.</summary>
public sealed class ImportViewModel : ViewModelBase
{
    private readonly IWorldService worldService;
    private readonly IOperationRunner runner;
    private readonly IDialogService dialogs;
    private string worldPath = string.Empty;
    private string importFile = string.Empty;
    private int centerX, centerY = 64, centerZ;
    private bool isBusy;
    private string status = string.Empty;
    private OperationReport? lastReport;

    public ImportViewModel(IWorldService worldService, IOperationRunner runner, IDialogService dialogs)
    {
        this.worldService = worldService;
        this.runner = runner;
        this.dialogs = dialogs;

        StartCommand = new AsyncRelayCommand(StartAsync, () => !isBusy && worldPath.Length > 0 && importFile.Length > 0);
        PickFileCommand = new RelayCommand(() => FilePickRequested?.Invoke());
    }

    public event Action<string, int>? ProgressStarted;
    public event Action<double, int, int>? ProgressChanged;
    public event Action? ProgressFinished;
    public event Action? FilePickRequested;
    public event Action<string>? ToastRequested;

    public ICommand StartCommand { get; }
    public ICommand PickFileCommand { get; }

    /// <summary>Разрешён ли приём файлов перетаскиванием (настройка из прототипа).</summary>
    public bool AllowDropFiles { get; set; } = true;

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (SetProperty(ref worldPath, value.Trim().Trim('"')))
            {
                OnPropertyChanged(nameof(HasWorld));
                ((AsyncRelayCommand)StartCommand).NotifyCanExecuteChanged();
            }
        }
    }

    public string ImportFile
    {
        get => importFile;
        set
        {
            if (SetProperty(ref importFile, value.Trim().Trim('"')))
            {
                OnPropertyChanged(nameof(HasFile));
                OnPropertyChanged(nameof(FileInfoText));
                ((AsyncRelayCommand)StartCommand).NotifyCanExecuteChanged();
            }
        }
    }

    public int CenterX { get => centerX; set => SetProperty(ref centerX, value); }
    public int CenterY { get => centerY; set => SetProperty(ref centerY, value); }
    public int CenterZ { get => centerZ; set => SetProperty(ref centerZ, value); }

    public string FileInfoText => importFile.Length == 0
        ? "Файл не выбран."
        : $"{System.IO.Path.GetFileName(importFile)} · займёт от 1 до 12 чанков (радиус 2 от центра).";

    public bool HasWorld => worldPath.Length > 0;
    public bool HasFile => importFile.Length > 0;

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
                ((AsyncRelayCommand)StartCommand).NotifyCanExecuteChanged();
        }
    }

    public string Status { get => status; private set => SetProperty(ref status, value); }
    public OperationReport? LastReport { get => lastReport; private set => SetProperty(ref lastReport, value); }

    public void SetFile(string path) => ImportFile = path;

    /// <summary>Файл, принятый drag&amp;drop в зону импорта.</summary>
    public void AcceptDroppedFile(string path)
    {
        SetFile(path);
        ToastRequested?.Invoke("Файл принят: " + System.IO.Path.GetFileName(path));
    }

    private async Task StartAsync()
    {
        if (isBusy) return;
        IsBusy = true;
        Status = "Подготовка импорта…";
        try
        {
            var offset = new ChunkPoint(centerX, centerY, centerZ);
            OperationPlan plan = await worldService.ImportAsync(
                worldPath, importFile, offset, CollisionPolicy.Ask, CancellationToken.None);

            string message =
                $"Разместить постройку из файла {System.IO.Path.GetFileName(importFile)}?{Environment.NewLine}" +
                $"Центральный чанк: ({centerX}, {centerY}, {centerZ}){Environment.NewLine}" +
                $"Целевой мир: {worldPath}{Environment.NewLine}{Environment.NewLine}" +
                "Постройка займёт от 1 до 12 чанков. Продолжить?";

            if (!await dialogs.ConfirmAsync("Подтверждение импорта", message, CancellationToken.None,
                    "Разместить", danger: true))
            {
                Status = "Импорт отменён пользователем.";
                return;
            }

            ProgressStarted?.Invoke("Импорт .bsbuild", Math.Max(1, plan.ChunkCount));
            var progress = new Progress<double>(p =>
                ProgressChanged?.Invoke(p, 1, 1));

            OperationReport report = await runner.RunAsync(plan, progress, CancellationToken.None);
            LastReport = report;
            Status = "Импорт завершён (заглушка Core).";
            ToastRequested?.Invoke("Импорт завершён");
            await dialogs.ShowReportAsync(report, CancellationToken.None);
        }
        finally
        {
            IsBusy = false;
            ProgressFinished?.Invoke();
        }
    }
}
