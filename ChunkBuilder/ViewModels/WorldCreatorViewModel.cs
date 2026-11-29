using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

public sealed class WorldCreatorViewModel : ViewModelBase
{
    private readonly IWorldService worldService;
    private readonly IDialogService dialogs;
    private string parentDirectory = string.Empty;
    private string worldName = string.Empty;
    private WorldMode mode = WorldMode.Creative;
    private string seed = string.Empty;
    private int spawnX, spawnY = 64, spawnZ;
    private int airBufferChunks = 4;
    private bool killLayer = true;
    private string optionalImportFile = string.Empty;
    private string status = string.Empty;
    private string selectedTemplate = "custom";
    private int killLayerThickness = 2;

    public WorldCreatorViewModel(IWorldService worldService, IDialogService dialogs)
    {
        this.worldService = worldService;
        this.dialogs = dialogs;
        CreateCommand = new AsyncRelayCommand(CreateAsync, () => worldName.Trim().Length > 0);
        CancelCommand = new RelayCommand(() => CancelRequested?.Invoke());
        PickImportFileCommand = new RelayCommand(() => ImportFilePickRequested?.Invoke());
        PickParentDirectoryCommand = new RelayCommand(() => ParentDirectoryPickRequested?.Invoke());
        Modes = Enum.GetValues<WorldMode>().ToList();
        Templates = new[] { "custom", "forest", "desert", "mountains", "sky", "nether" };
        TemplateOptions = new[]
        {
            new WorldTemplateOption("custom", "Свой"),
            new WorldTemplateOption("forest", "Лесной"),
            new WorldTemplateOption("desert", "Пустынный"),
            new WorldTemplateOption("mountains", "Горный"),
            new WorldTemplateOption("sky", "Небесный"),
            new WorldTemplateOption("nether", "Незер")
        };
        SelectModeCommand = new RelayCommand<WorldMode?>(value =>
        {
            if (value is WorldMode mode) Mode = mode;
        });
    }

    public event Action? ImportFilePickRequested;
    public event Action? ParentDirectoryPickRequested;
    public event Action? CancelRequested;

    public IReadOnlyList<WorldMode> Modes { get; }
    public IReadOnlyList<string> Templates { get; }
    public IReadOnlyList<WorldTemplateOption> TemplateOptions { get; }

    /// <summary>Выбранный шаблон в списке с русскими названиями.</summary>
    public WorldTemplateOption? SelectedTemplateOption
    {
        get => TemplateOptions.FirstOrDefault(t => t.Id == selectedTemplate);
        set => SelectedTemplate = value?.Id ?? "custom";
    }

    public ICommand CreateCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand PickImportFileCommand { get; }
    public ICommand PickParentDirectoryCommand { get; }
    public ICommand SelectModeCommand { get; }

    public string ParentDirectory { get => parentDirectory; set => SetProperty(ref parentDirectory, value); }
    public string WorldName
    {
        get => worldName;
        set
        {
            if (SetProperty(ref worldName, value))
                ((AsyncRelayCommand)CreateCommand).NotifyCanExecuteChanged();
        }
    }

    public WorldMode Mode { get => mode; set => SetProperty(ref mode, value); }
    public string Seed { get => seed; set => SetProperty(ref seed, value); }

    public string SelectedTemplate
    {
        get => selectedTemplate;
        set
        {
            if (SetProperty(ref selectedTemplate, value))
            {
                OnPropertyChanged(nameof(TemplateDescription));
                OnPropertyChanged(nameof(ShowCustomForm));
                OnPropertyChanged(nameof(SelectedTemplateOption));
                OnPropertyChanged(nameof(TemplateName));
                OnPropertyChanged(nameof(TemplateRowText));
            }
        }
    }

    public bool ShowCustomForm => selectedTemplate == "custom";

    public string TemplateName => SelectedTemplateOption?.Name ?? "Свой";
    public string TemplateRowText => "Шаблон: " + TemplateName;

    public string AirBufferLabel => $"Воздушный буфер вокруг постройки: {airBufferChunks} чанк(ов)";

    public bool HasStatus => status.Length > 0;

    public string TemplateDescription => selectedTemplate switch
    {
        "forest" => "Лесной биом, холмистый",
        "desert" => "Песчаные дюны",
        "mountains" => "Высокие горы и пещеры",
        "sky" => "Плавающие острова",
        "nether" => "Нижний мир",
        _ => "Создать мир с нуля, без шаблона."
    };

    // HUD-порядок: X, Y (глубина), Z (высота).
    public int SpawnX { get => spawnX; set { SetProperty(ref spawnX, value); OnPropertyChanged(nameof(SpawnWorldText)); } }
    public int SpawnY { get => spawnY; set { SetProperty(ref spawnY, value); OnPropertyChanged(nameof(SpawnWorldText)); } }
    public int SpawnZ { get => spawnZ; set { SetProperty(ref spawnZ, value); OnPropertyChanged(nameof(SpawnWorldText)); } }

    public string SpawnWorldText => $"Мир XYZ для last.pos: ({spawnX}, {spawnZ}, {spawnY})";

    public int AirBufferChunks
    {
        get => airBufferChunks;
        set
        {
            if (SetProperty(ref airBufferChunks, Math.Clamp(value, 0, 16)))
                OnPropertyChanged(nameof(AirBufferLabel));
        }
    }
    public bool KillLayer { get => killLayer; set => SetProperty(ref killLayer, value); }
    public int KillLayerThickness { get => killLayerThickness; set => SetProperty(ref killLayerThickness, Math.Clamp(value, 1, 8)); }
    public string OptionalImportFile { get => optionalImportFile; set => SetProperty(ref optionalImportFile, value); }
    public string Status
    {
        get => status;
        private set
        {
            if (SetProperty(ref status, value))
                OnPropertyChanged(nameof(HasStatus));
        }
    }

    public void SetImportFile(string path) => OptionalImportFile = path;
    public void SetParentDirectory(string path) => ParentDirectory = path;

    private async Task CreateAsync()
    {
        string name = string.IsNullOrWhiteSpace(worldName)
            ? "world_" + selectedTemplate
            : worldName.Trim();

        var hud = new ChunkPoint(spawnX, spawnY, spawnZ);
        var worldSpawn = await worldService.CreateWorldAsync(
            parentDirectory,
            name,
            mode,
            seed,
            hud,
            airBufferChunks,
            killLayer && killLayerThickness > 0,
            CancellationToken.None);

        Status = $"Заглушка Core: мир «{name}» не создан. last.pos = ({worldSpawn.X}, {worldSpawn.Y}, {worldSpawn.Z})." +
                 (killLayer ? $" Защитный слой: {killLayerThickness}." : string.Empty);
        await dialogs.ShowReportAsync(
            OperationReport.Empty(OperationPlan.Empty with { Description = Status }),
            CancellationToken.None);
    }
}
