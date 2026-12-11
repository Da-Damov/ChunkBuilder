using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Выпадающий список пресетов в разделе «Генерация»: «Свой», «Черновики», готовые пресеты
/// (рельеф/поля/красивый мир, скрипты) и меню «…». UI не парсит форматы — все через сервисы.
/// </summary>
public sealed class PresetPickerViewModel : ViewModelBase
{
    readonly AppServices services;
    readonly IDialogService dialogs;

    PresetEntry? selectedEntry;
    string selectedPresetName = "";
    bool canEditPreset = true;

    // ItemsSource для выпадающего списка: «Свой», «Черновики», группы готовых пресетов, «…».
    public ObservableCollection<PresetPickerItem> PresetOptions { get; } = new();

    public PresetPickerItem? SelectedPresetOption
    {
        get => PresetOptions.FirstOrDefault(option => option.IsSelected) ?? PresetOptions.FirstOrDefault();
        set
        {
            if (value == null)
                return;
            foreach (PresetPickerItem option in PresetOptions)
                option.IsSelected = false;
            value.IsSelected = true;
            selectedPresetName = value.DisplayName;
            OnPropertyChanged(nameof(SelectedPresetOption));
            OnPropertyChanged(nameof(SelectedSubItems));
            OnPropertyChanged(nameof(HasSelectedSubItems));
            OnPropertyChanged(nameof(SelectedPresetName));
            // «Свой» открывает существующий пустой черновик или создаёт один.
            SelectedEntry = value.Kind == PresetPickerKind.Own ? EnsureOwnDraftEntry() : value.Entry;
        }
    }

    /// <summary>Подменю выбранного пункта: «Черновики» или группа готовых пресетов.</summary>
    public ObservableCollection<PresetPickerSubItem>? SelectedSubItems => SelectedPresetOption?.SubItems;

    /// <summary>Есть ли у выбранного пункта подменю с элементами.</summary>
    public bool HasSelectedSubItems => SelectedSubItems is { Count: > 0 };

    public string SelectedPresetName
    {
        get => selectedPresetName;
        set
        {
            if (value == selectedPresetName)
                return;
            selectedPresetName = value;
            OnPropertyChanged();
        }
    }

    public bool CanEditPreset
    {
        get => canEditPreset;
        set
        {
            if (value == canEditPreset)
                return;
            canEditPreset = value;
            OnPropertyChanged();
        }
    }

    // Событие: выбор пресета изменился (для GenerationViewModel)
    public event Action<PresetEntry?>? SelectedEntryChanged;

    // Событие: смена пресета (для GenerationViewModel)
    public event Action<PresetEntry?>? SelectionChanged;

    // Событие: запрос открытия папки (для GenerationViewModel)
    public event Action<string>? OpenFolderRequested;

    // Команда сохранения пресета (вызывается из GenerationViewModel)
    public ICommand SavePresetCommand { get; }

    // Свойство SelectedEntry для доступа из GenerationViewModel
    public PresetEntry? SelectedEntry
    {
        get => selectedEntry;
        set
        {
            if (selectedEntry != value)
            {
                selectedEntry = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanOpenMenu));
                SelectedEntryChanged?.Invoke(value);
                SelectionChanged?.Invoke(value);
            }
        }
    }

    /// <summary>Кнопка «…» у выбранного пресета: открыть папку в файловом менеджере (десктоп).</summary>
    public ICommand OpenMenuCommand { get; }

    /// <summary>Доступна ли кнопка «…»: есть выбранный пресет и платформа позволяет открыть папку.</summary>
    public bool CanOpenMenu => SelectedEntry is { } entry && !OperatingSystem.IsAndroid();

    public PresetPickerViewModel(AppServices services, IDialogService dialogs)
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        SavePresetCommand = new RelayCommand(SavePreset, () => CanEditPreset && services.PresetService != null);
        OpenMenuCommand = new RelayCommand(() =>
        {
            if (SelectedEntry?.FolderPath is { Length: > 0 } folder)
                OpenFolderRequested?.Invoke(folder);
        }, () => CanOpenMenu);

        RefreshPresets();
        RefreshDrafts();

        // После инициализации выбираем текущий черновик («Свой») или ничего.
        SelectedEntry = PresetOptions.FirstOrDefault(option => option.IsSelected)?.Entry;
    }

    /// <summary>Перечитывает каталог пресетов: группы готовых пресетов и список черновиков.</summary>
    public void Refresh()
    {
        RefreshPresets();
    }

    public void RefreshPresets()
    {
        services.Presets.Refresh();
        PresetOptions.Clear();
        PresetOptions.Add(new PresetPickerItem { DisplayName = "Свой", Kind = PresetPickerKind.Own, IsSelected = true, Entry = LoadCurrentDraftEntry() });
        PresetOptions.Add(new PresetPickerItem { DisplayName = "Черновики", Kind = PresetPickerKind.Drafts });
        PresetOptions.Add(new PresetPickerItem { DisplayName = "Рельеф", Kind = PresetPickerKind.Terrain });
        PresetOptions.Add(new PresetPickerItem { DisplayName = "Поля", Kind = PresetPickerKind.Fields });
        PresetOptions.Add(new PresetPickerItem { DisplayName = "Красивый мир", Kind = PresetPickerKind.Beautiful });
        PresetOptions.Add(new PresetPickerItem { DisplayName = "Скрипты", Kind = PresetPickerKind.Scripts });
        PresetOptions.Add(new PresetPickerItem { DisplayName = "…", Kind = PresetPickerKind.Menu });

        RefreshDrafts();

        foreach (PresetEntry entry in services.Presets.Entries.OrderBy(entry => entry.NameOrFolder, StringComparer.Ordinal))
        {
            if (entry.Runtime == PresetRuntime.Terrain)
            {
                PresetManifest? manifest = services.Presets.Load(entry).Manifest;
                GenerationMode mode = manifest?.Layers
                        .SelectMany(layer => layer.Nodes)
                        .FirstOrDefault(node => node.Kind == PresetNodeKind.Terrain)?.Terrain?.Mode
                    ?? manifest?.Terrain?.Mode
                    ?? GenerationMode.Terrain;
                PresetPickerKind kind = mode == GenerationMode.Fields
                    ? PresetPickerKind.Fields
                    : mode == GenerationMode.Beautiful
                        ? PresetPickerKind.Beautiful
                        : PresetPickerKind.Terrain;
                AddReadySubitem(kind, entry);
            }
            else
            {
                AddReadySubitem(PresetPickerKind.Scripts, entry);
            }
        }

        OnPropertyChanged(nameof(PresetOptions));
        OnPropertyChanged(nameof(SelectedSubItems));
        OnPropertyChanged(nameof(HasSelectedSubItems));
    }

    public void RefreshDrafts()
    {
        PresetPickerItem? draftItem = PresetOptions.FirstOrDefault(option => option.Kind == PresetPickerKind.Drafts);
        List<PresetPickerSubItem> items = new();
        foreach (PresetDraftInfo draft in services.PresetService.ListDrafts())
        {
            items.Add(new PresetPickerSubItem
            {
                DisplayName = draft.Name,
                DraftInfo = draft,
                Entry = LoadDraftEntry(draft),
                OnSelect = () => SelectDraft(draft),
                OnOpenFolder = () => OpenFolderRequested?.Invoke(draft.FolderPath),
                SelectCommand = new RelayCommand(() => SelectDraft(draft))
            });
        }

        draftItem?.SubItems = new ObservableCollection<PresetPickerSubItem>(items);
        OnPropertyChanged(nameof(PresetOptions));
        OnPropertyChanged(nameof(SelectedSubItems));
        OnPropertyChanged(nameof(HasSelectedSubItems));
    }

    /// <summary>Программный выбор пресета по id или полному пути папки.</summary>
    public void SelectPreset(string folderOrId)
    {
        foreach (PresetPickerItem? group in PresetOptions)
        {
            if (group?.SubItems == null)
                continue;
            foreach (PresetPickerSubItem? subItem in group.SubItems)
            {
                if (subItem?.Entry == null)
                    continue;
                if (string.Equals(subItem.Entry.FolderPath, folderOrId, StringComparison.Ordinal)
                    || string.Equals(subItem.Entry.Id, folderOrId, StringComparison.Ordinal))
                {
                    SelectEntry(subItem.Entry);
                    return;
                }
            }
        }

        SelectedEntry = null;
    }

    void SelectEntry(PresetEntry? entry)
    {
        SelectedEntry = entry;
        SelectedPresetName = entry?.NameOrFolder ?? "";
    }

    void SelectDraft(PresetDraftInfo draft)
    {
        SelectedEntry = LoadDraftEntry(draft);
    }

    PresetEntry? LoadDraftEntry(PresetDraftInfo draft)
    {
        if (draft == null)
            return null;
        return services.PresetService.LoadDraft(draft.Id) is { } loaded
            ? loaded.Entry
            : new PresetEntry
            {
                Id = draft.Id,
                Name = draft.Name,
                FolderPath = draft.FolderPath,
                Runtime = draft.Runtime,
                Source = PresetSource.User,
                IsBroken = draft.IsBroken,
                Diagnostics = draft.Diagnostics
            };
    }

    PresetEntry? LoadCurrentDraftEntry()
        => services.PresetService.LoadDraft() is { } loaded ? loaded.Entry : null;

    /// <summary>
    /// «Свой»: открывает существующий пустой черновик (структурно пустой, без узлов),
    /// иначе создаёт ровно один пустой черновик через FreeDraftId("draft") и SaveDraft.
    /// </summary>
    PresetEntry? EnsureOwnDraftEntry()
    {
        foreach (PresetDraftInfo draft in services.PresetService.ListDrafts())
        {
            if (draft.IsEmpty && !draft.IsBroken)
                return LoadDraftEntry(draft);
        }

        string id = services.PresetService.FreeDraftId("draft");
        var manifest = new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = id,
            Name = "Свой пресет",
            Runtime = PresetRuntime.Scripts,
            Layers = { new PresetLayer { Id = "layer", Name = "Слой 1" } }
        };
        PresetSaveResult saved = services.PresetService.SaveDraft(manifest, id);
        if (string.IsNullOrEmpty(saved.FolderPath))
            return null;
        PresetEntry? entry = services.PresetService.LoadDraft(id)?.Entry;
        if (entry is not null)
            RefreshDrafts();
        return entry;
    }

    void AddReadySubitem(PresetPickerKind kind, PresetEntry entry)
    {
        PresetPickerItem? group = PresetOptions.FirstOrDefault(option => option.Kind == kind);
        if (group == null)
            return;
        List<PresetPickerSubItem> items = group.SubItems?.ToList() ?? new List<PresetPickerSubItem>();
        items.Add(new PresetPickerSubItem
        {
            DisplayName = entry.NameOrFolder,
            Entry = entry,
            OnSelect = () => SelectEntry(entry),
            OnOpenFolder = () => OpenFolderRequested?.Invoke(entry.FolderPath),
            SelectCommand = new RelayCommand(() => SelectEntry(entry))
        });
        group.SubItems = new ObservableCollection<PresetPickerSubItem>(items);
    }

    void SavePreset()
    {
        // Сохраняет текущий черновик в пользовательский пресет
        // Вызывается из GenerationViewModel
        SelectedEntryChanged?.Invoke(SelectedEntry);
    }
}
