using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Старый экран «Создать». Настройки мира хранятся в Core SettingsService; создание
/// мира и список шаблонов требуют Core API, которого сейчас нет — UI сообщает об этом
/// в статусе и не пишет файлы мира самостоятельно.
/// </summary>
public sealed class WorldCreatorViewModel : ViewModelBase
{
    private readonly CreateViewModel inner;
    private WorldTemplateOption? selectedTemplateOption;

    public WorldCreatorViewModel(CreateViewModel inner)
    {
        this.inner = inner;
        selectedTemplateOption = TemplateOptions[0];
        inner.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(CreateViewModel.BufferChunks))
                OnPropertyChanged(nameof(AirBufferLabel));
            if (args.PropertyName is nameof(CreateViewModel.KillLayerEnabled))
                OnPropertyChanged(nameof(KillLayer));
            if (args.PropertyName is nameof(CreateViewModel.Status))
            {
                OnPropertyChanged(nameof(Status));
                OnPropertyChanged(nameof(HasStatus));
            }
        };
        inner.CancelRequested += () => CancelRequested?.Invoke();
    }

    public event Action? CancelRequested;

    public IReadOnlyList<WorldTemplateOption> TemplateOptions { get; } = new[]
    {
        new WorldTemplateOption("Свой", "Создать мир с нуля; шаблоны появятся после Core WorldTemplatesService.")
    };

    public WorldTemplateOption? SelectedTemplateOption
    {
        get => selectedTemplateOption;
        set
        {
            if (SetProperty(ref selectedTemplateOption, value))
            {
                OnPropertyChanged(nameof(ShowCustomForm));
                OnPropertyChanged(nameof(TemplateRowText));
                OnPropertyChanged(nameof(TemplateDescription));
            }
        }
    }

    public bool ShowCustomForm => selectedTemplateOption is null || selectedTemplateOption.Name == "Свой";

    public ICommand CreateCommand => inner.CreateCommand;
    public ICommand CancelCommand => inner.CancelCommand;
    public ICommand SelectModeCommand => inner.SelectModeCommand;

    public string WorldName { get => inner.WorldName; set => inner.WorldName = value; }
    public WorldMode Mode { get => inner.Mode; set => inner.Mode = value; }
    public int SpawnX { get => inner.SpawnX; set => inner.SpawnX = value; }
    public int SpawnY { get => inner.SpawnY; set => inner.SpawnY = value; }
    public int SpawnZ { get => inner.SpawnZ; set => inner.SpawnZ = value; }

    public double AirBufferChunks { get => inner.BufferChunks; set => inner.BufferChunks = (int)Math.Round(value); }
    public string AirBufferLabel => "Воздушный буфер: " + inner.BufferChunks.ToString(CultureInfo.InvariantCulture) + " чанк(ов)";
    public bool KillLayer { get => inner.KillLayerEnabled; set => inner.KillLayerEnabled = value; }

    /// <summary>Толщина защитного слоя фиксирована в Core; UI не дублирует этот параметр.</summary>
    public string KillLayerThickness => "1";

    public string TemplateRowText => selectedTemplateOption?.Name ?? "Свой";
    public string TemplateDescription => selectedTemplateOption?.Description ?? inner.TemplateDescription;
    public bool HasStatus => inner.HasStatus;
    public string Status => inner.Status;

    public void SetParentDirectory(string path) => inner.SetParentDirectory(path);
    public void SetImportFile(string path) => inner.SetImportFile(path);
}
