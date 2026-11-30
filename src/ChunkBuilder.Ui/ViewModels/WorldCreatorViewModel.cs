using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Вкладка «Создать» в стиле макета. Данные и операции полностью делегируются
/// CreateViewModel/Core; здесь только представление для XAML. Список шаблонов берётся
/// из Core WorldTemplatesService; «Свой» — служебный пункт без шаблона.
/// </summary>
public sealed class WorldCreatorViewModel : ViewModelBase
{
    readonly CreateViewModel inner;
    readonly WorldTemplateOption customOption = new(
        "Свой", "Без шаблона: мета-файлы задаются вручную.", true);
    WorldTemplateOption? selectedTemplateOption;

    public WorldCreatorViewModel(CreateViewModel inner)
    {
        this.inner = inner;
        TemplateOptions.Add(customOption);
        SelectedTemplateOption = customOption;
        ReloadTemplates();

        inner.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is null)
                return;
            OnPropertyChanged(args.PropertyName);
            if (args.PropertyName == nameof(CreateViewModel.Status))
                OnPropertyChanged(nameof(HasStatus));
            if (args.PropertyName == nameof(CreateViewModel.ExistingMetaText))
                OnPropertyChanged(nameof(HasMeta));
            if (args.PropertyName == nameof(CreateViewModel.CanApply))
                OnPropertyChanged(nameof(CanApply));
            if (args.PropertyName == nameof(CreateViewModel.CoreTemplates))
                ReloadTemplates();
            if (args.PropertyName == nameof(CreateViewModel.HasCurrentSpawn))
                OnPropertyChanged(nameof(HasCurrentSpawn));
            if (args.PropertyName == nameof(CreateViewModel.CurrentSpawnText))
                OnPropertyChanged(nameof(CurrentSpawnText));
            if (args.PropertyName == nameof(CreateViewModel.IsTemplateDraft))
            {
                OnPropertyChanged(nameof(IsTemplateDraft));
                OnPropertyChanged(nameof(CanCopyTemplate));
            }
            if (args.PropertyName == nameof(CreateViewModel.TemplateDraftName))
                OnPropertyChanged(nameof(TemplateDraftName));
        };
        inner.TemplatesChanged += ReloadTemplates;
        inner.CancelRequested += () => CancelRequested?.Invoke();
    }

    public event Action? CancelRequested;

    public ObservableCollection<WorldTemplateOption> TemplateOptions { get; } = new();

    public WorldTemplateOption? SelectedTemplateOption
    {
        get => selectedTemplateOption;
        set
        {
            if (!SetProperty(ref selectedTemplateOption, value))
                return;
            OnPropertyChanged(nameof(ShowCustomForm));
            OnPropertyChanged(nameof(TemplateRowText));
            OnPropertyChanged(nameof(TemplateDescription));
            inner.ApplyTemplate(value?.Core);
        }
    }

    public bool ShowCustomForm => selectedTemplateOption is null || selectedTemplateOption.IsCustom;

    public ICommand ApplyCommand => inner.ApplyCommand;
    public ICommand CancelCommand => inner.CancelCommand;
    public ICommand PickWorldFolderCommand => inner.PickWorldFolderCommand;
    public ICommand ImportArchiveCommand => inner.ImportArchiveCommand;
    public ICommand ExportArchiveCommand => inner.ExportArchiveCommand;
    public ICommand CopyTemplateCommand => inner.CopyTemplateCommand;
    public ICommand UseCurrentSpawnCommand => inner.UseCurrentSpawnCommand;
    public ICommand SelectModeCommand => inner.SelectModeCommand;

    public string WorldFolder { get => inner.WorldFolder; set => inner.WorldFolder = value; }
    public bool HasWorldFolder => inner.HasWorldFolder;
    public string WorldName { get => inner.WorldName; set => inner.WorldName = value; }
    public string Seed { get => inner.Seed; set => inner.Seed = value; }
    public WorldMode Mode { get => inner.Mode; set => inner.Mode = value; }
    public IReadOnlyList<WorldMode> Modes => inner.Modes;

    public int SpawnX { get => inner.SpawnX; set => inner.SpawnX = value; }
    public int SpawnY { get => inner.SpawnY; set => inner.SpawnY = value; }
    public int SpawnZ { get => inner.SpawnZ; set => inner.SpawnZ = value; }
    public bool HasCurrentSpawn => inner.HasCurrentSpawn;
    public string CurrentSpawnText => inner.CurrentSpawnText;

    public string ExistingMetaText => inner.ExistingMetaText;
    public bool HasMeta => inner.HasMeta;

    public string TemplateRowText => selectedTemplateOption?.Name ?? "Свой";
    public string TemplateDescription => selectedTemplateOption?.Description ?? string.Empty;
    public bool HasStatus => inner.HasStatus;
    public string Status => inner.Status;
    public bool IsBusy => inner.IsBusy;
    public bool CanApply => inner.CanApply;
    public bool IsAndroid => inner.IsAndroid;
    public bool IsDesktop => !IsAndroid;
    public bool IsTemplateDraft => inner.IsTemplateDraft;
    public bool CanCopyTemplate => inner.CanCopyTemplate;
    public string TemplateDraftName => inner.TemplateDraftName;

    public void SetWorldFolder(string path)
    {
        if (!ReferenceEquals(selectedTemplateOption, customOption))
            SelectedTemplateOption = customOption;
        inner.SetWorldFolder(path);
    }
    public void Refresh() => inner.Refresh();

    void ReloadTemplates()
    {
        string? selectedName = selectedTemplateOption?.Name;
        List<WorldTemplateOption> options = new() { customOption };
        foreach (TemplateInfo template in inner.CoreTemplates)
            options.Add(new WorldTemplateOption(template.Name, Describe(template), false, template));

        TemplateOptions.Clear();
        foreach (WorldTemplateOption option in options)
            TemplateOptions.Add(option);

        WorldTemplateOption? next = options.FirstOrDefault(o =>
            string.Equals(o.Name, selectedName, StringComparison.Ordinal)) ?? customOption;
        if (!ReferenceEquals(SelectedTemplateOption, next))
            SelectedTemplateOption = next;
        else
        {
            OnPropertyChanged(nameof(TemplateRowText));
            OnPropertyChanged(nameof(TemplateDescription));
        }
    }

    /// <summary>Подпись шаблона собирается из Core-полей; настройки буфера и слоя в UI не показываем.</summary>
    static string Describe(TemplateInfo template)
    {
        string label = template.Mode switch
        {
            "Story" => "История",
            "Exploring" => "Творческий",
            "Survival" => "Выживание",
            "Hardcore" => "Хардкор",
            _ => template.Mode
        };
        string mode = string.IsNullOrWhiteSpace(template.Mode)
            ? "режим не задан"
            : "режим: " + label;
        return string.IsNullOrWhiteSpace(template.Description)
            ? mode
            : template.Description + "\n" + mode;
    }
}
