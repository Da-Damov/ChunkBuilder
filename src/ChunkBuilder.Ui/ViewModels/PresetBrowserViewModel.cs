using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Браузер пресетов раздела «Генерация»: список из каталога, поиск, теги, избранное, недавние,
/// скрытые, карточка выбранного и действия над пользовательскими пресетами. Файлы пресета
/// читаются и пишутся сервисами ChunkBuilder.Scripting.
/// </summary>
public sealed class PresetBrowserViewModel : ViewModelBase
{
    readonly AppServices services;
    readonly IDialogService dialogs;
    readonly List<PresetListItem> allItems = new();
    readonly ObservableCollection<PresetTagChip> tags = new();

    CancellationTokenSource? searchCts;
    PresetListItem? selectedItem;
    PresetEntry? draftEntry;
    string searchText = "";
    bool showFavorites;
    bool showRecent;
    bool showHidden;
    bool isBusy;
    int searchDelayMs = 150;
    string statusText = "";
    string detailsStatus = "";

    public PresetBrowserViewModel(AppServices services, IDialogService dialogs)
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        RefreshCommand = new RelayCommand(Refresh);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        ToggleFavoriteCommand = new RelayCommand(ToggleFavorite, () => HasSelection);
        CreateOwnCommand = new AsyncRelayCommand(CreateOwnAsync);
        DuplicateCommand = new AsyncRelayCommand(DuplicateAsync, () => CanDuplicate);
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, () => CanDelete);
        ExportCommand = new AsyncRelayCommand(ExportAsync, () => HasSelection);
        ImportFolderCommand = new AsyncRelayCommand(ImportFolderAsync, () => !IsBusy);
        ImportArchiveCommand = new AsyncRelayCommand(ImportArchiveAsync, () => !IsBusy);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => IsDesktop && HasSelection);

        LoadDraftEntry();
        Refresh();
    }

    /// <summary>Выбран другой пресет: раздел перезагружает редактор и превью.</summary>
    public event Action<PresetEntry?>? SelectionChanged;

    /// <summary>Открыть папку выбранного пресета в файловом менеджере (только десктоп).</summary>
    public event Action<string>? OpenFolderRequested;

    public ObservableCollection<PresetListItem> VisiblePresets { get; } = new();
    public ObservableCollection<PresetTagChip> Tags => tags;
    public ObservableCollection<PresetDiagnosticRow> SelectedDiagnostics { get; } = new();

    public bool IsDesktop => !OperatingSystem.IsAndroid();
    public bool IsAndroid => OperatingSystem.IsAndroid();

    // ---------------------------------------------------------------- фильтры

    public string SearchText
    {
        get => searchText;
        set
        {
            if (!SetProperty(ref searchText, value ?? ""))
                return;
            ScheduleFilter();
        }
    }

    /// <summary>Задержка поиска; тесты выставляют 1 мс и ждут применения.</summary>
    public int SearchDelayMs
    {
        get => searchDelayMs;
        set => searchDelayMs = Math.Max(1, value);
    }

    public bool ShowFavorites
    {
        get => showFavorites;
        set
        {
            if (SetProperty(ref showFavorites, value))
                ApplyFilter();
        }
    }

    public bool ShowRecent
    {
        get => showRecent;
        set
        {
            if (SetProperty(ref showRecent, value))
                ApplyFilter();
        }
    }

    public bool ShowHidden
    {
        get => showHidden;
        set
        {
            if (SetProperty(ref showHidden, value))
                ApplyFilter();
        }
    }

    public bool HasTags => tags.Count > 0;

    public bool HasItems => VisiblePresets.Count > 0;

    public string EmptyText => allItems.Count == 0
        ? "Пресетов нет. Добавьте папку в Presets или создайте свой."
        : "Ничего не найдено. Сбросьте фильтры.";

    void ScheduleFilter()
    {
        searchCts?.Cancel();
        searchCts?.Dispose();
        var cts = new CancellationTokenSource();
        searchCts = cts;
        _ = ApplyFilterAfterDelayAsync(cts.Token);
    }

    async Task ApplyFilterAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(SearchDelayMs, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!ct.IsCancellationRequested)
            ApplyFilter();
    }

    /// <summary>Немедленно применяет поиск/теги (кнопка «Сбросить» и тесты).</summary>
    public void ApplyFilterNow() => ApplyFilter();

    void ApplyFilter()
    {
        string? selectedPath = selectedItem?.FolderPath;
        VisiblePresets.Clear();
        foreach (PresetListItem item in allItems)
        {
            if (Matches(item))
                VisiblePresets.Add(item);
        }

        if (selectedItem != null && !VisiblePresets.Contains(selectedItem))
            VisiblePresets.Insert(0, selectedItem);

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(EmptyText));
        StatusText = VisiblePresets.Count.ToString(CultureInfo.InvariantCulture)
            + " из " + allItems.Count.ToString(CultureInfo.InvariantCulture) + " пресетов.";
    }

    bool Matches(PresetListItem item)
    {
        if (!showHidden && item.IsShadowed)
            return false;
        if (showFavorites && !item.IsFavorite)
            return false;
        if (showRecent && !item.IsRecent)
            return false;

        List<string> selectedTags = tags.Where(tag => tag.IsSelected).Select(tag => tag.Tag).ToList();
        if (selectedTags.Count > 0
            && !selectedTags.All(tag => item.Entry.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)))
            return false;

        string query = (searchText ?? "").Trim();
        if (query.Length == 0)
            return true;
        return item.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
               || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
               || item.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
               || item.TagsText.Contains(query, StringComparison.OrdinalIgnoreCase)
               || item.RuntimeText.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    void ClearFilters()
    {
        ShowFavorites = false;
        ShowRecent = false;
        ShowHidden = false;
        foreach (PresetTagChip tag in tags)
            tag.IsSelected = false;
        SearchText = "";
        ApplyFilterNow();
    }

    public ICommand ClearFiltersCommand { get; }

    // ---------------------------------------------------------------- каталог и список

    public ICommand RefreshCommand { get; }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
                return;
            NotifyActions();
        }
    }

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <summary>Перечитывает каталог из обоих корней и сохраняет выбранный пресет.</summary>
    public void Refresh()
    {
        string? selectedPath = selectedItem?.FolderPath;
        try
        {
            services.Presets.Refresh();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException)
        {
            StatusText = "Каталог не прочитан: " + exception.Message;
            return;
        }

        allItems.Clear();
        foreach (PresetEntry entry in services.Presets.Entries)
        {
            allItems.Add(new PresetListItem(entry,
                services.UiPreferences.IsFavoritePreset(entry.Id),
                services.UiPreferences.RecentPresetIds.Contains(entry.Id, StringComparer.Ordinal)));
        }

        InsertDraftItem();

        // Выбранный пресет исчез из каталога (удалён, черновик перенесён): закрываем редактор.
        if (selectedPath != null && !allItems.Any(item => string.Equals(item.FolderPath, selectedPath, StringComparison.Ordinal)))
        {
            selectedItem = null;
            OnPropertyChanged(nameof(SelectedItem));
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(SelectedEntry));
            SelectionChanged?.Invoke(null);
        }

        RebuildTags();
        ApplyFilter();
        RestoreSelection(selectedPath);
    }

    void InsertDraftItem()
    {
        if (draftEntry == null)
            return;
        var item = new PresetListItem(draftEntry,
            services.UiPreferences.IsFavoritePreset(draftEntry.Id), recent: true);
        int index = allItems.FindIndex(existing => PresetPaths.IsInside(services.PresetPaths.DraftDir, existing.FolderPath));
        if (index >= 0)
            allItems.RemoveAt(index);
        allItems.Insert(index >= 0 ? Math.Min(index, allItems.Count) : 0, item);

        // Выбранный черновик заменяем ссылкой на новую строку без перезагрузки редактора.
        if (selectedItem != null && PresetPaths.IsInside(services.PresetPaths.DraftDir, selectedItem.FolderPath))
        {
            selectedItem = item;
            OnPropertyChanged(nameof(SelectedItem));
        }
    }

    void RestoreSelection(string? selectedPath)
    {
        string? target = selectedPath ?? services.UiPreferences.LastPresetId;
        if (target == null)
        {
            if (selectedItem != null)
                SelectItem(allItems.FirstOrDefault(item => item.FolderPath == selectedItem.FolderPath));
            return;
        }

        PresetListItem? match = allItems.FirstOrDefault(item =>
            string.Equals(item.FolderPath, target, StringComparison.Ordinal))
            ?? allItems.FirstOrDefault(item => string.Equals(item.Id, target, StringComparison.Ordinal));
        if (match != null)
            SelectItem(match);
    }

    void RebuildTags()
    {
        var selected = tags.Where(tag => tag.IsSelected).Select(tag => tag.Tag)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<string> all = allItems
            .SelectMany(item => item.Entry.Tags)
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(tag => tag, StringComparer.CurrentCulture)
            .ToList();
        tags.Clear();
        foreach (string tag in all)
        {
            var chip = new PresetTagChip(tag) { IsSelected = selected.Contains(tag) };
            chip.ToggleCommand = new RelayCommand(() =>
            {
                chip.IsSelected = !chip.IsSelected;
                ApplyFilter();
            });
            tags.Add(chip);
        }
        OnPropertyChanged(nameof(HasTags));
    }

    // ---------------------------------------------------------------- выбор и карточка

    public PresetListItem? SelectedItem
    {
        get => selectedItem;
        set => SelectItem(value);
    }

    void SelectItem(PresetListItem? item)
    {
        // Та же папка (после Refresh это новый объект строки): обновляем ссылку без перезагрузки
        // редактора и без сброса несохранённых правок.
        if (item != null && selectedItem != null
            && string.Equals(item.FolderPath, selectedItem.FolderPath, StringComparison.Ordinal))
        {
            selectedItem = item;
            OnPropertyChanged(nameof(SelectedItem));
            return;
        }

        if (ReferenceEquals(selectedItem, item))
            return;
        selectedItem = item;
        OnPropertyChanged(nameof(SelectedItem));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedEntry));
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedDescription));
        OnPropertyChanged(nameof(SelectedSummary));
        OnPropertyChanged(nameof(SelectedTagsText));
        OnPropertyChanged(nameof(SelectedRuntimeText));
        OnPropertyChanged(nameof(SelectedSourceText));
        OnPropertyChanged(nameof(SelectedSchemaText));
        OnPropertyChanged(nameof(SelectedLayerCountText));
        OnPropertyChanged(nameof(HasSelectedTags));
        OnPropertyChanged(nameof(IsSelectedBuiltIn));
        OnPropertyChanged(nameof(IsSelectedBroken));
        OnPropertyChanged(nameof(IsSelectedDraft));
        OnPropertyChanged(nameof(CanDuplicate));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanOpenFolder));
        OnPropertyChanged(nameof(ShownInEditorText));

        SelectedDiagnostics.Clear();
        if (item != null)
        {
            foreach (PresetDiagnostic diagnostic in item.Diagnostics)
                SelectedDiagnostics.Add(new PresetDiagnosticRow(diagnostic));
            DetailsStatus = "";
            if (!item.IsBroken)
            {
                try
                {
                    PresetLoadResult loaded = services.Presets.Load(item.Entry);
                    DetailsStatus = loaded.Manifest == null
                        ? "Манифест не прочитан."
                        : loaded.Manifest.Layers.Count.ToString(CultureInfo.InvariantCulture) + " слоёв, runtime "
                          + (loaded.Manifest.Runtime == PresetRuntime.Terrain ? "terrain" : "scripts") + ".";
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                  or InvalidOperationException or ArgumentException
                                                  or NullReferenceException)
                {
                    DetailsStatus = "Ошибка чтения: " + exception.Message;
                }
            }
            else
            {
                DetailsStatus = "Пресет повреждён: доступна только диагностика.";
            }

            if (!item.IsShadowed)
            {
                services.UiPreferences.PushRecentPreset(item.Id);
                services.UiPreferences.SetLastPreset(item.Id);
                item.IsRecent = true;
            }
        }

        OnPropertyChanged(nameof(HasSelectedDiagnostics));
        NotifyActions();
        SelectionChanged?.Invoke(item?.Entry);
    }

    public bool HasSelection => selectedItem != null;
    public PresetEntry? SelectedEntry => selectedItem?.Entry;
    public string SelectedTitle => selectedItem?.Name ?? "";
    public string SelectedDescription => selectedItem?.Description ?? "";
    public string SelectedSummary => selectedItem?.Summary ?? "";
    public string SelectedTagsText => selectedItem?.TagsText ?? "";
    public bool HasSelectedTags => selectedItem?.HasTags == true;
    public string SelectedRuntimeText => selectedItem?.RuntimeText ?? "";
    public string SelectedSourceText => selectedItem?.SourceText ?? "";
    public string SelectedSchemaText => selectedItem == null
        ? ""
        : "схема v" + selectedItem.Entry.SchemaVersion.ToString(CultureInfo.InvariantCulture);
    public string SelectedLayerCountText => selectedItem == null ? "" : DetailsStatus;
    public bool IsSelectedBuiltIn => selectedItem?.Entry.Source == PresetSource.BuiltIn;
    public bool IsSelectedBroken => selectedItem?.IsBroken == true;
    public bool IsSelectedDraft => selectedItem != null
        && PresetPaths.IsInside(services.PresetPaths.DraftDir, selectedItem.FolderPath);
    public bool HasSelectedDiagnostics => SelectedDiagnostics.Count > 0;
    public string ShownInEditorText => selectedItem == null ? "" : "Выбран в редакторе: " + selectedItem.Name;

    public string DetailsStatus
    {
        get => detailsStatus;
        private set => SetProperty(ref detailsStatus, value);
    }

    public PresetListItem? FindItem(string folderOrId) => allItems.FirstOrDefault(item =>
        string.Equals(item.FolderPath, folderOrId, StringComparison.Ordinal)
        || string.Equals(item.Id, folderOrId, StringComparison.Ordinal));

    /// <summary>Программный выбор (после импорта, сохранения черновика, дублирования).</summary>
    public void SelectPreset(string folderOrId)
    {
        PresetListItem? item = FindItem(folderOrId);
        if (item != null)
            SelectItem(item);
    }

    // ---------------------------------------------------------------- черновик

    public PresetEntry? DraftEntry => draftEntry;
    public bool HasDraft => draftEntry != null;

    /// <summary>Черновик живёт вне каталога: строка списка обновляется после автосохранения.</summary>
    public void RefreshDraft()
    {
        LoadDraftEntry();
        InsertDraftItem();
        RebuildTags();
        ApplyFilter();
    }

    void LoadDraftEntry()
    {
        PresetLoadResult? draft = services.PresetService.LoadDraft();
        draftEntry = draft?.Entry;
        if (draftEntry != null && draft?.Manifest != null)
        {
            draftEntry = new PresetEntry
            {
                Id = draft.Manifest.Id,
                Name = string.IsNullOrWhiteSpace(draft.Manifest.Name) ? "Свой пресет" : draft.Manifest.Name,
                Description = draft.Manifest.Description,
                Tags = draft.Manifest.Tags,
                Runtime = draft.Manifest.Runtime,
                Source = PresetSource.User,
                FolderPath = services.PresetPaths.DraftDir,
                SchemaVersion = draft.Manifest.SchemaVersion,
                IsBroken = false,
                Diagnostics = draft.Diagnostics
            };
        }

        OnPropertyChanged(nameof(HasDraft));
        OnPropertyChanged(nameof(DraftEntry));
    }

    // ---------------------------------------------------------------- действия

    public ICommand ToggleFavoriteCommand { get; }
    public ICommand CreateOwnCommand { get; }
    public ICommand DuplicateCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ImportFolderCommand { get; }
    public ICommand ImportArchiveCommand { get; }
    public ICommand OpenFolderCommand { get; }

    public bool CanDuplicate => selectedItem is { IsBroken: false };
    public bool CanDelete => selectedItem != null && !IsSelectedBuiltIn && !IsSelectedDraft;
    public bool CanOpenFolder => IsDesktop && HasSelection;

    void ToggleFavorite()
    {
        if (selectedItem == null)
            return;
        services.UiPreferences.ToggleFavoritePreset(selectedItem.Id);
        selectedItem.IsFavorite = services.UiPreferences.IsFavoritePreset(selectedItem.Id);
        ApplyFilter();
    }

    public async Task CreateOwnAsync()
    {
        if (HasDraft)
        {
            bool replace = await dialogs.ConfirmAsync(
                "Свой пресет",
                "Есть несохранённый черновик. Заменить его новым пустым?",
                CancellationToken.None, "Заменить", danger: true);
            if (!replace)
                return;
            services.PresetService.ClearDraft();
        }

        var manifest = new PresetManifest
        {
            SchemaVersion = PresetManifest.CurrentSchemaVersion,
            Id = "draft",
            Name = "Свой пресет",
            Runtime = PresetRuntime.Scripts
        };
        services.PresetWorkspace.SaveDraft(manifest);
        RefreshDraft();
        SelectPreset(services.PresetPaths.DraftDir);
        StatusText = "Создан черновик «Свой пресет».";
    }

    public async Task DuplicateAsync()
    {
        if (selectedItem == null)
            return;
        string id = services.PresetWorkspace.FreeId(selectedItem.Id);
        PresetEntry? copy = services.PresetService.Duplicate(selectedItem.Entry, id,
            selectedItem.Name + " (копия)", out IReadOnlyList<PresetDiagnostic> diagnostics);
        if (copy == null)
        {
            StatusText = "Копия не создана: " + (diagnostics.FirstOrDefault()?.Message ?? "неизвестная ошибка");
            return;
        }

        StatusText = "Создана копия: " + id;
        Refresh();
        SelectPreset(copy.FolderPath);
    }

    /// <summary>Экспорт выбранного пресета в .zip через PresetService.Export (SAF-поток на Android).</summary>
    public async Task ExportAsync()
    {
        if (selectedItem == null)
            return;

        string suggested = (string.IsNullOrWhiteSpace(selectedItem.Id) ? "preset" : selectedItem.Id) + ".zip";
        Stream? stream = await dialogs.SavePresetArchiveStreamAsync(suggested, CancellationToken.None);
        if (stream == null)
            return;

        await using (stream)
        {
            PresetListItem item = selectedItem;
            PresetExportResult result = await Task.Run(() => services.PresetService.Export(item.Entry, stream));
            StatusText = result.Ok
                ? "Экспортировано: " + result.Files.ToString(CultureInfo.InvariantCulture) + " файлов, "
                  + result.Bytes.ToString(CultureInfo.InvariantCulture) + " Б."
                : "Экспорт не удался: "
                  + (result.Diagnostics.FirstOrDefault()?.Message ?? "неизвестная ошибка");
        }
    }

    public async Task DeleteAsync()
    {        if (selectedItem == null || IsSelectedBuiltIn)
            return;
        bool confirmed = await dialogs.ConfirmAsync(
            "Удалить пресет",
            "Удалить «" + selectedItem.Name + "»? Папка переместится в .trash.",
            CancellationToken.None, "Удалить", danger: true);
        if (!confirmed)
            return;

        if (!services.PresetService.Delete(selectedItem.Entry, out string error))
        {
            StatusText = "Не удалено: " + error;
            return;
        }

        StatusText = "Пресет удалён: " + selectedItem.Name;
        SelectItem(null);
        Refresh();
    }

    public async Task ImportFolderAsync()
    {
        IsBusy = true;
        try
        {
            string? folder = await dialogs.ImportPresetFolderAsync("Папка пресета", CancellationToken.None);
            if (string.IsNullOrWhiteSpace(folder))
                return;
            PresetImportResult result = await services.PresetWorkspace.ImportFolderAsync(
                folder, id => dialogs.ConfirmPresetConflictAsync(id, CancellationToken.None));
            ApplyImport(result);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ImportArchiveAsync()
    {
        IsBusy = true;
        try
        {
            Stream? stream = await dialogs.PickPresetArchiveAsync(CancellationToken.None);
            if (stream == null)
                return;
            await using (stream)
            {
                PresetImportResult result = await services.PresetWorkspace.ImportArchiveAsync(
                    stream, id => dialogs.ConfirmPresetConflictAsync(id, CancellationToken.None));
                ApplyImport(result);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    void ApplyImport(PresetImportResult result)
    {
        Refresh();
        if (result.Entry != null)
        {
            SelectPreset(result.Entry.FolderPath);
            StatusText = "Импортирован пресет: " + result.Entry.NameOrFolder;
        }
        else
        {
            StatusText = result.Diagnostics.FirstOrDefault(d => d.Severity == PresetSeverity.Error)?.Message
                ?? "Импорт отменён.";
        }
    }

    void OpenFolder()
    {
        if (selectedItem != null)
            OpenFolderRequested?.Invoke(selectedItem.FolderPath);
    }

    /// <summary>После сохранения/переноса черновика браузер перечитывает каталог.</summary>
    public void ReloadAfterSave(string? selectFolder = null)
    {
        Refresh();
        if (selectFolder != null)
            SelectPreset(selectFolder);
    }

    void NotifyActions()
    {
        OnPropertyChanged(nameof(CanDuplicate));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanOpenFolder));
        ((RelayCommand)ToggleFavoriteCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)DuplicateCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)DeleteCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)ExportCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)ImportFolderCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)ImportArchiveCommand).NotifyCanExecuteChanged();
        ((RelayCommand)OpenFolderCommand).NotifyCanExecuteChanged();
    }
}
