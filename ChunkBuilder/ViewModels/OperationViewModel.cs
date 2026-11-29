using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Общая ViewModel для Fill / Export / Import / Cut / Copy.
/// План строится через IWorldService, выполняется через IOperationRunner.
/// </summary>
public sealed class OperationViewModel : ViewModelBase
{
    private readonly IWorldService worldService;
    private readonly IBsBuildService bsBuildService;
    private readonly IOperationRunner runner;
    private readonly IDialogService dialogs;
    private readonly Func<ChunkSpan> spanProvider;
    private readonly Func<CancellationToken> tokenProvider;

    private OperationKind selectedOperation = OperationKind.Fill;
    private string worldPath = string.Empty;
    private string targetWorldPath = string.Empty;
    private string outputFile = "chunks.bsbuild";
    private string importFile = string.Empty;
    private ushort blockId = 1;
    private byte data;
    private AirLightMode light = AirLightMode.Keep;
    private CollisionPolicy collision = CollisionPolicy.Ask;
    private int offsetX, offsetY, offsetZ;
    private bool isBusy;
    private string planText = "Выберите параметров операции и нажмите «Подготовить». ";
    private string status = "Готово к работе.";
    private OperationReport? lastReport;

    public OperationViewModel(
        IWorldService worldService,
        IBsBuildService bsBuildService,
        IOperationRunner runner,
        IDialogService dialogs,
        Func<ChunkSpan> spanProvider,
        Func<CancellationToken> tokenProvider)
    {
        this.worldService = worldService;
        this.bsBuildService = bsBuildService;
        this.runner = runner;
        this.dialogs = dialogs;
        this.spanProvider = spanProvider;
        this.tokenProvider = tokenProvider;

        RunCommand = new AsyncRelayCommand(RunAsync, () => !isBusy && worldPath.Length > 0);
        PickFileCommand = new RelayCommand<string>(kind => FilePickRequested?.Invoke(kind ?? string.Empty));
        PickTargetWorldCommand = new RelayCommand(() => TargetWorldPickRequested?.Invoke());
        SetOperationCommand = new RelayCommand<OperationKind?>(kind =>
        {
            if (kind is OperationKind value) SelectedOperation = value;
        });
        LightModes = Enum.GetValues<AirLightMode>().ToList();
        CollisionPolicies = Enum.GetValues<CollisionPolicy>().ToList();
    }

    public event Action<string, int>? ProgressStarted;
    public event Action<double, int, int>? ProgressChanged;
    public event Action? ProgressFinished;
    public event Action<string>? FilePickRequested;
    public event Action? TargetWorldPickRequested;
    public event Action<string>? ToastRequested;

    public ICommand RunCommand { get; }
    public ICommand PickFileCommand { get; }
    public ICommand PickTargetWorldCommand { get; }
    public ICommand SetOperationCommand { get; }

    public IReadOnlyList<AirLightMode> LightModes { get; }
    public IReadOnlyList<CollisionPolicy> CollisionPolicies { get; }

    public OperationKind SelectedOperation
    {
        get => selectedOperation;
        set
        {
            if (SetProperty(ref selectedOperation, value))
            {
                OnPropertyChanged(nameof(OperationTitle));
                OnPropertyChanged(nameof(NeedsBuildFile));
                OnPropertyChanged(nameof(NeedsTargetWorld));
            }
        }
    }

    public string OperationTitle => selectedOperation switch
    {
        OperationKind.Fill => "Заполнить",
        OperationKind.Export => "Экспорт .bsbuild",
        OperationKind.Import => "Импорт .bsbuild",
        OperationKind.Cut => "Вырезать",
        OperationKind.Copy => "Копировать мир → мир",
        _ => "Операция"
    };

    public bool NeedsBuildFile => selectedOperation is OperationKind.Import or OperationKind.Cut;
    public bool NeedsTargetWorld => selectedOperation == OperationKind.Copy;

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (SetProperty(ref worldPath, value.Trim().Trim('"')))
                ((AsyncRelayCommand)RunCommand).NotifyCanExecuteChanged();
        }
    }

    public string TargetWorldPath
    {
        get => targetWorldPath;
        set => SetProperty(ref targetWorldPath, value.Trim().Trim('"'));
    }

    public string OutputFile { get => outputFile; set => SetProperty(ref outputFile, value); }
    public string ImportFile { get => importFile; set => SetProperty(ref importFile, value); }
    public ushort BlockId { get => blockId; set => SetProperty(ref blockId, value); }
    public byte Data { get => data; set => SetProperty(ref data, value); }
    public AirLightMode Light { get => light; set => SetProperty(ref light, value); }
    public CollisionPolicy Collision { get => collision; set => SetProperty(ref collision, value); }
    public int OffsetX { get => offsetX; set => SetProperty(ref offsetX, value); }
    public int OffsetY { get => offsetY; set => SetProperty(ref offsetY, value); }
    public int OffsetZ { get => offsetZ; set => SetProperty(ref offsetZ, value); }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
                ((AsyncRelayCommand)RunCommand).NotifyCanExecuteChanged();
        }
    }

    public string PlanText { get => planText; private set => SetProperty(ref planText, value); }
    public string Status { get => status; private set => SetProperty(ref status, value); }
    public OperationReport? LastReport { get => lastReport; private set => SetProperty(ref lastReport, value); }

    public void SetImportFile(string path)
    {
        ImportFile = path;
        SelectedOperation = OperationKind.Import;
    }

    public void SetOutputFile(string path) => OutputFile = path;
    public void SetTargetWorld(string path) => TargetWorldPath = path;

    private async Task RunAsync()
    {
        if (isBusy) return;
        IsBusy = true;
        Status = "Подготовка плана…";
        try
        {
            OperationPlan plan = await BuildPlanAsync();
            PlanText = plan.Description + Environment.NewLine + plan.BoundaryText;

            string message =
                $"Операция: {OperationTitle}{Environment.NewLine}" +
                $"Диапазон: {plan.BoundaryText}{Environment.NewLine}" +
                $"Чанков: {plan.ChunkCount}{Environment.NewLine}{Environment.NewLine}" +
                "Продолжить?";

            string confirmLabel = selectedOperation switch
            {
                OperationKind.Fill or OperationKind.Copy => "Перезаписать",
                OperationKind.Cut => "Вырезать",
                OperationKind.Export => "Экспортировать",
                _ => "Продолжить"
            };
            bool confirmed = await dialogs.ConfirmAsync("Подтверждение операции", message,
                CancellationToken.None, confirmLabel, selectedOperation != OperationKind.Export);
            if (!confirmed)
            {
                Status = "Операция отменена пользователем.";
                return;
            }

            ProgressStarted?.Invoke(OperationTitle, Math.Max(1, plan.ChunkCount));
            CancellationToken ct = tokenProvider();
            var progress = new Progress<double>(p =>
                ProgressChanged?.Invoke(
                    p,
                    (int)Math.Round(plan.ChunkCount * p / 100d, MidpointRounding.AwayFromZero),
                    Math.Max(1, plan.ChunkCount)));

            OperationReport report = await runner.RunAsync(plan, progress, ct);
            LastReport = report;
            Status = report.Success
                ? "Операция завершена. Реальная запись появится после Core."
                : "Операция завершилась с ошибкой.";
            ToastRequested?.Invoke(OperationTitle + ": операция завершена");
            await dialogs.ShowReportAsync(report, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            Status = "Операция отменена.";
        }
        finally
        {
            IsBusy = false;
            ProgressFinished?.Invoke();
        }
    }

    private Task<OperationPlan> BuildPlanAsync()
    {
        ChunkSpan span = spanProvider();
        var offset = new ChunkPoint(offsetX, offsetY, offsetZ);

        return selectedOperation switch
        {
            OperationKind.Fill => worldService.FillAsync(worldPath, span, blockId, data, CancellationToken.None),
            OperationKind.Export => worldService.ExportAsync(worldPath, span, outputFile, CancellationToken.None),
            OperationKind.Import => worldService.ImportAsync(worldPath, importFile, offset, collision, CancellationToken.None),
            OperationKind.Cut => worldService.CutAsync(worldPath, span, light, CancellationToken.None),
            OperationKind.Copy => worldService.CopyAsync(worldPath, targetWorldPath, span, offset, CancellationToken.None),
            _ => Task.FromResult(OperationPlan.Empty)
        };
    }
}
