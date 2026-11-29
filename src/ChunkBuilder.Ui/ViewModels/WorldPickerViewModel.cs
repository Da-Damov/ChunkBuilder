using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Старый экран «Миры» (макет WorldPickerView). Это тонкая оболочка над Core-бэкендом
/// HomeViewModel и WorldsViewModel: здесь нет своей координатной математики, работы с файлами
/// и поблочной логики — только свойства и команды, к которым привязан старый макет.
/// </summary>
public sealed class WorldPickerViewModel : ViewModelBase
{
    private readonly HomeViewModel home;
    private readonly WorldsViewModel worlds;
    private readonly ObservableCollection<ContainerEntry> containers = new();

    public WorldPickerViewModel(HomeViewModel home, WorldsViewModel worlds)
    {
        this.home = home;
        this.worlds = worlds;

        SelectOperationCommand = new RelayCommand<OperationKind?>(kind =>
        {
            if (kind is OperationKind value)
                SelectedOperation = value;
        });
        StartOperationCommand = new RelayCommand<OperationKind?>(kind =>
        {
            if (kind is OperationKind value)
                SelectedOperation = value;
            if (home.RunCommand.CanExecute(null))
                home.RunCommand.Execute(null);
        });
        EditContainerCommand = new RelayCommand<ContainerEntry?>(entry =>
        {
            if (entry is not null)
                ContainerEditRequested?.Invoke(entry);
        });
        OpenContainersCommand = new RelayCommand(() => OpenContainersRequested?.Invoke());

        home.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(HomeViewModel.SelectedOperation))
            {
                OnPropertyChanged(nameof(SelectedOperation));
                OnPropertyChanged(nameof(IsFillOrCut));
                OnPropertyChanged(nameof(IsCut));
                OnPropertyChanged(nameof(IsAirCut));
                OnPropertyChanged(nameof(HasContainers));
                OnPropertyChanged(nameof(ShowExportFile));
            }
            if (args.PropertyName is nameof(HomeViewModel.SelectedCutMode))
            {
                OnPropertyChanged(nameof(SelectedCutMode));
                OnPropertyChanged(nameof(IsAirCut));
                OnPropertyChanged(nameof(CutModeLabel));
            }
            if (args.PropertyName is nameof(HomeViewModel.ResolvedExportPath) or nameof(HomeViewModel.ExportDestinationHint))
            {
                OnPropertyChanged(nameof(ResolvedExportPath));
                OnPropertyChanged(nameof(ExportDestinationHint));
            }
            if (args.PropertyName is not null)
                OnPropertyChanged(args.PropertyName);
        };
        worlds.Chests.CollectionChanged += OnContainersChanged;
        worlds.Signs.CollectionChanged += OnContainersChanged;
        RefreshContainers();
    }

    public event Action<ContainerEntry>? ContainerEditRequested;
    public event Action? OpenContainersRequested;

    public ICommand SelectOperationCommand { get; }
    public ICommand StartOperationCommand { get; }
    public ICommand EditContainerCommand { get; }
    public ICommand OpenContainersCommand { get; }
    public ICommand OpenWorldPickerCommand => home.OpenWorldPickerCommand;
    public ICommand PickTargetWorldCommand => home.PickTargetWorldCommand;
    public ICommand SelectLightModeCommand => home.SelectLightModeCommand;
    public ICommand ApplyPresetCommand => home.ApplyPresetCommand;
    public ICommand PickExportFileCommand => home.PickExportFileCommand;

    public ObservableCollection<ContainerEntry> Containers => containers;

    public IReadOnlyList<BlockEntry> DesignBlocks => home.DesignBlocks;
    public IReadOnlyList<AirLight> Lights => home.Lights;
    public IReadOnlyList<CutModeOption> CutModes { get; } = new[]
    {
        new CutModeOption(CutMode.Delete, "Удалить (по умолчанию)"),
        new CutModeOption(CutMode.Copy, "Копировать (мир не менять)"),
        new CutModeOption(CutMode.Air, "Заместить воздухом (legacy)")
    };

    public string WorldPath => home.WorldPath;
    public string WorldStatus => home.WorldStatus;
    public bool HasWorld => home.HasWorld;
    public string ChunkCountText => home.ChunkCountText;
    public string PlanText => home.PlanText;
    public string Status => home.Status;

    public string FromXText { get => home.FromXText; set => home.FromXText = value; }
    public string FromYText { get => home.FromYText; set => home.FromYText = value; }
    public string FromZText { get => home.FromZText; set => home.FromZText = value; }
    public string ToXText { get => home.ToXText; set => home.ToXText = value; }
    public string ToYText { get => home.ToYText; set => home.ToYText = value; }
    public string ToZText { get => home.ToZText; set => home.ToZText = value; }

    public BlockEntry SelectedBlock { get => home.SelectedBlock; set => home.SelectedBlock = value; }
    public decimal DataValue { get => home.DataValue; set => home.DataValue = value; }
    public AirLight SelectedLight { get => home.SelectedLight; set => home.SelectedLight = value; }
    public bool IsAir => home.IsAir;
    public AirLightMode LightMode => home.LightMode;

    public OperationKind SelectedOperation
    {
        get => ToKind(home.SelectedOperation);
        set
        {
            home.SelectedOperation = ToCore(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsFillOrCut));
            OnPropertyChanged(nameof(IsCut));
            OnPropertyChanged(nameof(IsAirCut));
            OnPropertyChanged(nameof(HasContainers));
            OnPropertyChanged(nameof(ShowExportFile));
        }
    }

    public bool IsFillOrCut => SelectedOperation is OperationKind.Fill or OperationKind.Cut;
    public bool IsCut => SelectedOperation == OperationKind.Cut;
    public bool IsAirCut => home.IsAirCut;
    public bool HasContainers => SelectedOperation is OperationKind.Cut or OperationKind.Export or OperationKind.Copy;
    public bool ShowExportFile => SelectedOperation is OperationKind.Export or OperationKind.Cut;

    public CutMode SelectedCutMode
    {
        get => home.SelectedCutMode;
        set
        {
            home.SelectedCutMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAirCut));
            OnPropertyChanged(nameof(CutModeLabel));
            OnPropertyChanged(nameof(ExportDestinationHint));
        }
    }

    public string CutModeLabel => home.CutModeLabel;
    public string ExportDestinationHint => home.ExportDestinationHint;
    public string ResolvedExportPath => home.ResolvedExportPath;

    public string ExportFileName { get => home.ExportFileName; set => home.ExportFileName = value; }
    public string TargetWorldPath { get => home.TargetWorldPath; set => home.TargetWorldPath = value; }

    public void RefreshContainers()
    {
        containers.Clear();
        foreach (ContainerEntry entry in worlds.Chests)
            containers.Add(entry);
        foreach (ContainerEntry entry in worlds.Signs)
            containers.Add(entry);
        OnPropertyChanged(nameof(HasContainers));
    }

    private void OnContainersChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshContainers();

    private static OperationKind ToKind(OperationType type) => type switch
    {
        OperationType.Export => OperationKind.Export,
        OperationType.Import => OperationKind.Import,
        OperationType.Cut => OperationKind.Cut,
        OperationType.Copy => OperationKind.Copy,
        _ => OperationKind.Fill
    };

    private static OperationType ToCore(OperationKind kind) => kind switch
    {
        OperationKind.Export => OperationType.Export,
        OperationKind.Import => OperationType.Import,
        OperationKind.Cut => OperationType.Cut,
        OperationKind.Copy => OperationType.Copy,
        _ => OperationType.Fill
    };
}
