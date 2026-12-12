using System.Collections.ObjectModel;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Выпадающий список пресетов в разделе «Генерация»: «Свой», «Черновики», готовые пресеты
/// (рельеф/поля/красивый мир, скрипты) и отдельное меню «…». UI не парсит форматы — все через сервисы.
/// </summary>
public sealed class PresetPickerViewModel : ViewModelBase
{
    readonly AppServices services;
    readonly IDialogService dialogs;

    PresetEntry? selectedEntry;
    string selectedPresetName = "";
    string operationStatus = "";
    bool canEditPreset = true;

    // ItemsSource для выпадающего списка: «Свой», «Черновики» и группы готовых пресетов.
    public ObservableCollection<PresetPickerItem> PresetOptions { get; } = new();

    public PresetPickerItem? SelectedPresetOption
    {
        get => PresetOptions.FirstOrDefault(option => option.IsSelected);
        set
        {
            if (value == null)
                return;
            foreach (PresetPickerItem option in PresetOptions)
                option.IsSelected = false;
            value.IsSelected = true;
            OnPropertyChanged(nameof(SelectedPresetOption));
            OnPropertyChanged(nameof(SelectedSubItems));
            OnPropertyChanged(nameof(HasSelectedSubItems));
            // «Свой» открывает существующий пустой черновик или создаёт один.
            PresetEntry? entry = value.Kind == PresetPickerKind.Own ? EnsureOwnDraftEntry() : value.Entry;
            SelectedPresetName = entry?.NameOrFolder ?? "";
            SelectedEntry = entry;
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
            selectedPresetName = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedPresetText));
            OnPropertyChanged(nameof(HasSelectedPresetName));
        }
    }

    /// <summary>Подпись выбранного пресета под выпадающим списком.</summary>
    public string SelectedPresetText => SelectedEntry == null
        ? ""
        : "Выбран пресет: " + (string.IsNullOrWhiteSpace(selectedPresetName)
            ? SelectedEntry.NameOrFolder
            : selectedPresetName);

    public bool HasSelectedPresetName => SelectedEntry != null && !string.IsNullOrWhiteSpace(SelectedPresetText);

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

    /// <summary>Результат последнего действия меню «…» (импорт, экспорт, удаление).</summary>
    public string OperationStatus
    {
        get => operationStatus;
        private set
        {
            if (value == operationStatus)
                return;
            operationStatus = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasOperationStatus));
        }
    }

    public bool HasOperationStatus => OperationStatus.Length > 0;

    // Событие: смена пресета (для GenerationViewModel)
    public event Action<PresetEntry?>? SelectionChanged;

    // Событие: запрос открытия папки (для GenerationViewModel)
    public event Action<string>? OpenFolderRequested;

    // Свойство SelectedEntry для доступа из GenerationViewModel
    public PresetEntry? SelectedEntry
    {
        get => selectedEntry;
        set
        {
            if (ReferenceEquals(selectedEntry, value))
                return;
            selectedEntry = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedPresetText));
            OnPropertyChanged(nameof(HasSelectedPresetName));
            OnPropertyChanged(nameof(CanExport));
            OnPropertyChanged(nameof(CanDelete));
            NotifyMenuCommands();
            SelectionChanged?.Invoke(value);
        }
    }

    public ICommand ImportFolderCommand { get; }
    public ICommand ImportArchiveCommand { get; }
    public ICommand ExportArchiveCommand { get; }
    public ICommand DuplicateCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand RefreshCommand { get; }

    /// <summary>Меню «…» доступно всегда: импорт и обновление не требуют выбранного пресета.</summary>
    public bool CanOpenMenu => true;

    /// <summary>Открытие папки в файловом менеджере недоступно на Android (SAF).</summary>
    public bool CanOpenFolder => SelectedEntry is not null && !OperatingSystem.IsAndroid();

    public bool IsAndroid => OperatingSystem.IsAndroid();

    public bool CanExport => SelectedEntry is not null;

    /// <summary>Удалять можно пользовательские пресеты и черновики; встроенные — нет.</summary>
    public bool CanDelete => SelectedEntry is not null
        && (SelectedEntry.Source == PresetSource.User || IsDraftEntry(SelectedEntry));

    public PresetPickerViewModel(AppServices services, IDialogService dialogs)
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        ImportFolderCommand = new AsyncRelayCommand(ImportFolderAsync);
        ImportArchiveCommand = new AsyncRelayCommand(ImportArchiveAsync);
        ExportArchiveCommand = new AsyncRelayCommand(ExportArchiveAsync, () => CanExport);
        DuplicateCommand = new AsyncRelayCommand(DuplicateAsync, () => CanExport);
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, () => CanDelete);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => CanOpenFolder);
        RefreshCommand = new RelayCommand(RefreshPresets);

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

        RestoreSelection();

        OnPropertyChanged(nameof(PresetOptions));
        OnPropertyChanged(nameof(SelectedPresetOption));
        OnPropertyChanged(nameof(SelectedSubItems));
        OnPropertyChanged(nameof(HasSelectedSubItems));
    }

    /// <summary>После перечитывания каталога сохраняет выбор пресета, если он ещё есть.</summary>
    void RestoreSelection()
    {
        if (SelectedEntry == null)
            return;
        PresetPickerSubItem? match = null;
        PresetPickerKind? matchKind = null;
        foreach (PresetPickerItem group in PresetOptions)
        {
            if (group.SubItems == null)
                continue;
            foreach (PresetPickerSubItem item in group.SubItems)
            {
                if (item.Entry == null)
                    continue;
                if (string.Equals(item.Entry.FolderPath, SelectedEntry.FolderPath, StringComparison.Ordinal)
                    || string.Equals(item.Entry.Id, SelectedEntry.Id, StringComparison.Ordinal))
                {
                    match = item;
                    matchKind = group.Kind;
                    break;
                }
            }
            if (match != null)
                break;
        }
        if (match?.Entry == null || matchKind == null)
            return;
        SelectGroup(matchKind.Value);
        SelectEntry(match.Entry);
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

        if (draftItem != null)
            draftItem.SubItems = new ObservableCollection<PresetPickerSubItem>(items);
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
                    SelectGroup(group.Kind);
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
        SelectGroup(PresetPickerKind.Drafts);
        SelectEntry(LoadDraftEntry(draft));
    }

    /// <summary>Отмечает пункт выпадающего списка без смены выбранного пресета.</summary>
    void SelectGroup(PresetPickerKind kind)
    {
        foreach (PresetPickerItem option in PresetOptions)
            option.IsSelected = option.Kind == kind;
        OnPropertyChanged(nameof(SelectedPresetOption));
        OnPropertyChanged(nameof(SelectedSubItems));
        OnPropertyChanged(nameof(HasSelectedSubItems));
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
            OnSelect = () => SelectGroupAndEntry(kind, entry),
            OnOpenFolder = () => OpenFolderRequested?.Invoke(entry.FolderPath),
            SelectCommand = new RelayCommand(() => SelectGroupAndEntry(kind, entry))
        });
        group.SubItems = new ObservableCollection<PresetPickerSubItem>(items);
    }

    void SelectGroupAndEntry(PresetPickerKind kind, PresetEntry entry)
    {
        SelectGroup(kind);
        SelectEntry(entry);
    }

    // ---------------------------------------------------------------- меню «…»

    bool IsDraftEntry(PresetEntry entry)
        => PresetPaths.IsInside(services.PresetPaths.DraftDir, entry.FolderPath);

    string DraftIdOf(PresetEntry entry)
    {
        string folder = Path.GetFileName(entry.FolderPath.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return folder.Length > 0 ? folder : entry.Id;
    }

    async Task ImportFolderAsync()
    {
        string? folder = await dialogs.ImportPresetFolderAsync("Импорт пресета", CancellationToken.None);
        if (string.IsNullOrWhiteSpace(folder))
            return;
        PresetImportResult result = await services.PresetWorkspace.ImportFolderAsync(folder,
            id => dialogs.ConfirmPresetConflictAsync(id, CancellationToken.None));
        ReportImport(result, "Импорт пресета");
    }

    async Task ImportArchiveAsync()
    {
        Stream? archive = await dialogs.PickPresetArchiveAsync(CancellationToken.None);
        if (archive == null)
            return;
        try
        {
            PresetImportResult result = await services.PresetWorkspace.ImportArchiveAsync(archive,
                id => dialogs.ConfirmPresetConflictAsync(id, CancellationToken.None));
            ReportImport(result, "Импорт архива");
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    void ReportImport(PresetImportResult result, string what)
    {
        if (result.Entry is { } entry)
        {
            RefreshPresets();
            SelectPreset(entry.FolderPath);
            OperationStatus = what + ": " + entry.NameOrFolder;
            return;
        }

        string error = result.Diagnostics
            .FirstOrDefault(diagnostic => diagnostic.Severity == PresetSeverity.Error)?.Message
            ?? "пресет не импортирован.";
        OperationStatus = what + ": " + error;
        RefreshPresets();
    }

    async Task ExportArchiveAsync()
    {
        if (SelectedEntry is not { } entry)
            return;
        Stream? archive = await dialogs.SavePresetArchiveStreamAsync(
            entry.NameOrFolder + ".zip", CancellationToken.None);
        if (archive == null)
            return;
        try
        {
            PresetExportResult result = services.PresetService.Export(entry, archive);
            OperationStatus = result.Ok
                ? "Экспорт: " + entry.NameOrFolder
                  + " (файлов " + result.Files.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")"
                : "Экспорт: " + (result.Diagnostics
                    .FirstOrDefault(diagnostic => diagnostic.Severity == PresetSeverity.Error)?.Message
                    ?? "ошибка экспорта.");
        }
        finally
        {
            await archive.DisposeAsync();
        }
    }

    async Task DuplicateAsync()
    {
        if (SelectedEntry is not { } entry)
            return;
        string id = services.PresetService.FreeId(entry.Id);
        PresetEntry? copy = services.PresetService.Duplicate(entry, id,
            entry.NameOrFolder + " (копия)", out IReadOnlyList<PresetDiagnostic> diagnostics);
        if (copy == null)
        {
            OperationStatus = "Копия: " + (diagnostics
                .FirstOrDefault(diagnostic => diagnostic.Severity == PresetSeverity.Error)?.Message
                ?? "не создана.");
            return;
        }

        RefreshPresets();
        SelectPreset(copy.FolderPath);
        OperationStatus = "Копия: " + copy.NameOrFolder;
    }

    async Task DeleteAsync()
    {
        if (SelectedEntry is not { } entry)
            return;
        bool confirmed = await dialogs.ConfirmAsync(
            "Удалить пресет",
            "Удалить пресет «" + entry.NameOrFolder + "»?",
            CancellationToken.None, "Удалить", danger: true);
        if (!confirmed)
            return;

        if (IsDraftEntry(entry))
        {
            services.PresetService.DeleteDraft(DraftIdOf(entry));
            OperationStatus = "Черновик удалён: " + entry.NameOrFolder;
        }
        else if (services.PresetService.Delete(entry, out string error))
        {
            OperationStatus = "Удалён пресет: " + entry.NameOrFolder;
        }
        else
        {
            OperationStatus = "Удаление: " + error;
            return;
        }

        RefreshPresets();
        SelectGroup(PresetPickerKind.Scripts);
        SelectedEntry = null;
        SelectedPresetName = "";
    }

    void OpenFolder()
    {
        if (SelectedEntry?.FolderPath is { Length: > 0 } folder)
            OpenFolderRequested?.Invoke(folder);
    }

    void NotifyMenuCommands()
    {
        OnPropertyChanged(nameof(CanOpenFolder));
        ((AsyncRelayCommand)ExportArchiveCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)DuplicateCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)DeleteCommand).NotifyCanExecuteChanged();
        ((RelayCommand)OpenFolderCommand).NotifyCanExecuteChanged();
    }
}
