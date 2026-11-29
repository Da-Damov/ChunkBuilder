using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Вкладка «Создать». Список шаблонов и создание мира должны прийти из Core
/// (WorldTemplatesService.ListTemplates + create-world service); в текущем Core их нет,
/// поэтому UI не выдумывает шаблоны и не пишет мета-файлы мира сам.
/// </summary>
public sealed class CreateViewModel : ViewModelBase
{
    private readonly AppServices services;
    private int spawnX, spawnY = 64, spawnZ;
    private int bufferChunks = 5;
    private bool killLayerEnabled;
    private string parentDirectory = string.Empty;
    private string status;

    public CreateViewModel(AppServices services)
    {
        this.services = services;
        Settings current = services.Settings.GetCurrent();
        bufferChunks = current.BufferChunks;
        killLayerEnabled = current.KillLayerEnabled;
        status = "Создание мира недоступно: в Core нет WorldTemplatesService.ListTemplates() и сервиса создания мира.";

        Modes = Enum.GetValues<WorldMode>().ToList();
        Templates = Array.Empty<string>();

        CreateCommand = new RelayCommand(() =>
            Status = "Запрошено отсутствующее Core API: WorldTemplatesService.ListTemplates() и create-world service.",
            () => false);
        CancelCommand = new RelayCommand(() => CancelRequested?.Invoke());
        PickParentDirectoryCommand = new RelayCommand(() => ParentDirectoryPickRequested?.Invoke());
        PickImportFileCommand = new RelayCommand(() => ImportFilePickRequested?.Invoke());
        SelectModeCommand = new RelayCommand<WorldMode?>(value =>
        {
            if (value is WorldMode selected) Mode = selected;
        });
    }

    public event Action? ImportFilePickRequested;
    public event Action? ParentDirectoryPickRequested;
    public event Action? CancelRequested;

    public IReadOnlyList<WorldMode> Modes { get; }
    public IReadOnlyList<string> Templates { get; }

    public ICommand CreateCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand PickParentDirectoryCommand { get; }
    public ICommand PickImportFileCommand { get; }
    public ICommand SelectModeCommand { get; }

    public string ParentDirectory
    {
        get => parentDirectory;
        set => SetProperty(ref parentDirectory, value);
    }

    public string WorldName { get; set; } = string.Empty;
    public string Seed { get; set; } = string.Empty;
    public WorldMode Mode { get; set; } = WorldMode.Creative;
    public string OptionalImportFile { get; set; } = string.Empty;

    public int SpawnX { get => spawnX; set => SetCoord(ref spawnX, value); }
    public int SpawnY { get => spawnY; set => SetCoord(ref spawnY, value); }
    public int SpawnZ { get => spawnZ; set => SetCoord(ref spawnZ, value); }

    /// <summary>Сообщение об ordine координат: HUD (X, Y, Z) → мир (X, Z, Y).</summary>
    public string SpawnWorldText => $"Мир XYZ для last.pos: ({spawnX}, {spawnZ}, {spawnY})";

    public int BufferChunks
    {
        get => bufferChunks;
        set
        {
            if (SetProperty(ref bufferChunks, Math.Clamp(value, 0, 32)))
                services.Settings.Update(s => s.BufferChunks = bufferChunks);
        }
    }

    public bool KillLayerEnabled
    {
        get => killLayerEnabled;
        set
        {
            if (SetProperty(ref killLayerEnabled, value))
                services.Settings.Update(s => s.KillLayerEnabled = value);
        }
    }

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public bool HasStatus => status.Length > 0;
    public bool CanCreate => false;
    public string TemplateDescription => "Шаблоны не перечислены: Core не предоставляет WorldTemplatesService.ListTemplates().";
    public string BufferLabel => "Воздушный буфер вокруг постройки: " + BufferChunks.ToString(System.Globalization.CultureInfo.InvariantCulture) + " чанк(ов)";

    public void SetParentDirectory(string path) => ParentDirectory = path;
    public void SetImportFile(string path) => OptionalImportFile = path;

    private void SetCoord(ref int field, int value)
    {
        if (SetProperty(ref field, value))
            OnPropertyChanged(nameof(SpawnWorldText));
    }
}
