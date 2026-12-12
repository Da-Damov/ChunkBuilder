using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Редактор пресета: заголовок, параметры прогона, terrain-форма, слои и узлы, пулы построек,
/// текстовый редактор скриптов, диагностика и черновик. Читает и пишет только через
/// сервисы ChunkBuilder.Scripting; сам не исполняет скрипты и не считает рельеф.
/// </summary>
public sealed class PresetEditorViewModel : ViewModelBase
{
    readonly AppServices services;
    readonly IDialogService dialogs;
    readonly ObservableCollection<PresetTagRow> tags = new();
    readonly ObservableCollection<PresetFileItem> scriptFiles = new();
    readonly ObservableCollection<PresetDiagnosticRow> diagnostics = new();

    PresetEntry? entry;
    PresetManifest? manifest;
    PresetCompileResult? compile;
    IReadOnlyList<PresetDiagnostic> loadDiagnostics = Array.Empty<PresetDiagnostic>();
    bool broken;
    PresetLayerItem? selectedLayer;
    PresetNodeItem? selectedNode;
    PresetFileItem? selectedFile;
    TerrainPresetSettings? terrainCache;
    CancellationTokenSource? draftCts;
    string draftId = "";
    bool isReadOnly;
    bool isDirty;
    bool isChecking;
    bool forking;
    bool autoForked;
    string scriptText = "";
    string scriptStatus = "";
    int scriptSelectionStart;
    int scriptSelectionEnd;
    string newScriptName = "";
    string newTag = "";
    string draftStatus = "";
    string compileStatus = "Проверка не выполнялась.";
    string statusText = "Выберите пресет.";
    int draftAutoSaveDelayMs = 1000;

    public PresetEditorViewModel(AppServices services, IDialogService dialogs)
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        AddTagCommand = new RelayCommand(AddTag);
        AddLayerCommand = new RelayCommand(AddLayer);
        RemoveLayerCommand = new RelayCommand(RemoveLayer, () => CanRemoveLayer);
        DuplicateLayerCommand = new RelayCommand(DuplicateLayer, () => CanRemoveLayer);
        MoveLayerUpCommand = new RelayCommand(() => MoveLayer(-1), () => SelectedLayer != null);
        MoveLayerDownCommand = new RelayCommand(() => MoveLayer(1), () => SelectedLayer != null);
        AddScriptNodeCommand = new RelayCommand(AddScriptNode, () => SelectedLayer != null);
        AddBuildNodeCommand = new RelayCommand(AddBuildNode, () => SelectedLayer != null);
        RemoveNodeCommand = new RelayCommand(RemoveNode, () => selectedNode != null);
        DuplicateNodeCommand = new RelayCommand(DuplicateNode, () => selectedNode != null);
        MoveNodeUpCommand = new RelayCommand(() => MoveNode(-1), () => selectedNode != null);
        MoveNodeDownCommand = new RelayCommand(() => MoveNode(1), () => selectedNode != null);
        AddGlobalBuildCommand = new AsyncRelayCommand(AddGlobalBuildAsync, () => IsEditable);
        RemoveGlobalBuildCommand = new RelayCommand<string?>(RemoveGlobalBuild);
        AddLayerBuildCommand = new AsyncRelayCommand(AddLayerBuildAsync, () => SelectedLayer != null && IsEditable);
        RemoveLayerBuildCommand = new RelayCommand<string?>(RemoveLayerBuild);
        ImportBuildCommand = new AsyncRelayCommand(ImportBuildAsync, () => IsEditable);
        SaveScriptCommand = new AsyncRelayCommand(SaveScriptAsync, () => HasSelectedScript && IsEditable);
        ReloadScriptCommand = new RelayCommand(LoadScriptText, () => HasSelectedScript);
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => HasManifest);
        CheckScriptCommand = new AsyncRelayCommand(CheckAsync, () => HasManifest);
        CreateScriptCommand = new AsyncRelayCommand(CreateScriptAsync, () => IsEditable);
        ImportScriptCommand = new AsyncRelayCommand(ImportScriptAsync, () => IsEditable);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => IsEditable && !IsBuiltIn);
        SaveAsCommand = new AsyncRelayCommand(SaveDraftAsAsync, () => IsDraft);
        DiscardDraftCommand = new RelayCommand(ReloadFromDisk, () => HasManifest);
        DeleteDraftCommand = new RelayCommand(DeleteDraft, () => IsDraft);
        DuplicateToUserCommand = new AsyncRelayCommand(DuplicateToUserAsync, () => IsBuiltIn && HasManifest);
        SelectTerrainModeCommand = new RelayCommand<GenerationMode?>(mode =>
        {
            if (mode is not GenerationMode value)
                return;
            if (TerrainMode == value)
            {
                // Повторный клик не снимает отметку с выбранного режима.
                OnPropertyChanged(nameof(TerrainMode));
                return;
            }
            TerrainMode = value;
        });
    }

    /// <summary>Пресет изменён: превью и план устарели.</summary>
    public event Action? ManifestChanged;

    /// <summary>Черновик сохранён: браузеру нужно обновить строку «Черновик».</summary>
    public event Action<PresetEntry>? DraftSaved;

    /// <summary>Каталог изменился (сохранение, перенос черновика, удаление, дублирование).</summary>
    public event Action<string?>? PresetListChanged;

    // ---------------------------------------------------------------- заголовок

    public PresetEntry? CurrentEntry => entry;
    public PresetManifest? Manifest => manifest;
    public bool HasManifest => manifest != null;
    public bool IsDraft => entry != null
        && PresetPaths.IsInside(services.PresetPaths.DraftDir, entry.FolderPath);

    /// <summary>Папка текущего черновика (пусто, если выбран не черновик).</summary>
    public string CurrentDraftId => IsDraft ? draftId : "";

    public bool IsBuiltIn => entry?.Source == PresetSource.BuiltIn;
    public bool IsReadOnly => isReadOnly;
    public bool IsEditable => manifest != null && !isReadOnly;
    public bool IsTerrain => manifest?.Runtime == PresetRuntime.Terrain;
    public bool IsScripts => manifest != null && !IsTerrain;
    public bool CanEditId => IsEditable && IsDraft;
    public bool CanEditHeader => IsEditable;

    /// <summary>Terrain-пресет: один слой и один узел, добавление структуры недоступно.</summary>
    public bool CanAddStructure => IsEditable && IsScripts;
    public bool ShowLayers => HasManifest;
    public bool HasTerrainError => IsTerrain && manifest?.Layers
        .SelectMany(layer => layer.Nodes)
        .Count(node => node.Kind == PresetNodeKind.Terrain) != 1;

    /// <summary>
    /// Разрешает правку: встроенный пресет при первом изменении автоматически копируется
    /// в пользовательский корень, и дальше редактируется уже копия. Оригинал не меняется.
    /// </summary>
    public bool EnsureWritable()
    {
        if (manifest == null || isReadOnly)
            return false;
        return !IsBuiltIn || ForkBuiltIn();
    }

    bool ForkBuiltIn()
    {
        if (forking || manifest == null || entry is not { Source: PresetSource.BuiltIn } builtIn
            || broken)
            return false;

        forking = true;
        try
        {
            string suffix = Guid.NewGuid().ToString("N")[..4];
            string baseId = SanitizeId(manifest.Id, "preset");
            if (baseId.Length > 58)
                baseId = baseId[..58];
            string id = baseId + "-" + suffix;
            for (int i = 2; services.PresetService.UserPresetExists(id); i++)
                id = baseId + "-" + suffix + "-" + i.ToString(CultureInfo.InvariantCulture);
            string name = (string.IsNullOrWhiteSpace(manifest.Name) ? "Пресет" : manifest.Name.Trim())
                          + "-" + suffix;

            PresetEntry? copy = services.PresetService.Duplicate(builtIn, id, name,
                out IReadOnlyList<PresetDiagnostic> duplicate);
            if (copy == null)
            {
                LoadDiagnostics(duplicate);
                StatusText = "Пользовательская копия не создана: "
                             + (duplicate.FirstOrDefault(d => d.Severity == PresetSeverity.Error)?.Message
                                ?? "неизвестная ошибка");
                return false;
            }

            entry = copy;
            root = copy.FolderPath;
            isReadOnly = false;
            manifest.Id = id;
            manifest.Name = name;
            autoForked = true;
            IsDirty = true;
            DraftStatus = "Встроенный пресет изменён: создана копия " + id + ".";
            StatusText = DraftStatus;
            NotifyHeader();
            return true;
        }
        finally
        {
            forking = false;
        }
    }

    public string HeaderTitle => manifest == null ? "Пресет не выбран" : manifest.Name;
    public string SourceText => entry == null
        ? ""
        : IsDraft ? "черновик" : entry.Source == PresetSource.BuiltIn ? "встроенный" : "пользовательский";
    public string SchemaText => "схема v" + (manifest?.SchemaVersion ?? 0).ToString(CultureInfo.InvariantCulture);
    public string RuntimeText => IsTerrain ? "Рельеф" : "Скрипты";

    public string ReadOnlyBanner
    {
        get
        {
            if (manifest == null)
                return "";
            if (broken)
                return "Пресет повреждён: доступна только диагностика.";
            if (isReadOnly)
                return "Версия схемы новее поддерживаемой: обновите приложение. Пресет только для чтения.";
            if (IsBuiltIn)
                return "Встроенный пресет: при изменении значений автоматически создаётся пользовательская копия. Оригинал не меняется.";
            return "";
        }
    }

    public bool HasReadOnlyBanner => ReadOnlyBanner.Length > 0;

    public object Editor => this;

    public string Id
    {
        get => manifest?.Id ?? "";
        set
        {
            if (manifest == null || !CanEditId || string.Equals(manifest.Id, value, StringComparison.Ordinal))
                return;
            manifest.Id = value ?? "";
            NotifyIdChanged("пресета");
            OnPropertyChanged();
            OnManifestEdited();
        }
    }

    public string Name
    {
        get => manifest?.Name ?? "";
        set
        {
            if (manifest == null || string.Equals(manifest.Name, value, StringComparison.Ordinal))
                return;
            if (!EnsureWritable())
                return;
            manifest.Name = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(HeaderTitle));
            OnManifestEdited();
        }
    }

    public string Description
    {
        get => manifest?.Description ?? "";
        set
        {
            if (manifest == null || string.Equals(manifest.Description, value, StringComparison.Ordinal))
                return;
            if (!EnsureWritable())
                return;
            manifest.Description = value ?? "";
            OnPropertyChanged();
            OnManifestEdited();
        }
    }

    public string Author
    {
        get => manifest?.Author ?? "";
        set
        {
            if (manifest == null || string.Equals(manifest.Author, value, StringComparison.Ordinal))
                return;
            if (!EnsureWritable())
                return;
            manifest.Author = value ?? "";
            OnPropertyChanged();
            OnManifestEdited();
        }
    }

    public ObservableCollection<PresetTagRow> Tags => tags;
    public bool HasTags => tags.Count > 0;

    public string NewTag
    {
        get => newTag;
        set => SetProperty(ref newTag, value ?? "");
    }

    public ICommand AddTagCommand { get; }

    void AddTag()
    {
        string tag = (newTag ?? "").Trim();
        if (tag.Length == 0 || manifest == null)
            return;
        if (tag.Length > 32)
            tag = tag[..32];
        if (manifest.Tags.Contains(tag, StringComparer.Ordinal))
            return;
        if (!EnsureWritable())
            return;
        manifest.Tags.Add(tag);
        tags.Add(new PresetTagRow(tag, new RelayCommand(() => RemoveTag(tag))));
        NewTag = "";
        OnPropertyChanged(nameof(HasTags));
        OnManifestEdited();
    }

    void RemoveTag(string? tag)
    {
        if (manifest == null || tag is null || !manifest.Tags.Contains(tag))
            return;
        if (!EnsureWritable())
            return;
        manifest.Tags.Remove(tag);
        if (tags.FirstOrDefault(row => row.Tag == tag) is { } row)
            tags.Remove(row);
        OnPropertyChanged(nameof(HasTags));
        OnManifestEdited();
    }

    // ---------------------------------------------------------------- параметры прогона

    public int Seed
    {
        get => manifest?.Seed ?? 12345;
        set
        {
            if (manifest == null || manifest.Seed == value)
                return;
            if (!EnsureWritable())
                return;
            manifest.Seed = value;
            OnPropertyChanged();
            OnManifestEdited();
        }
    }

    public int DefaultLight
    {
        get => manifest?.DefaultLight ?? 1;
        set
        {
            if (manifest == null)
                return;
            int next = Math.Clamp(value, 0, 15);
            if (manifest.DefaultLight == next)
                return;
            if (!EnsureWritable())
                return;
            manifest.DefaultLight = next;
            OnPropertyChanged();
            OnManifestEdited();
        }
    }

    public bool OverwriteExisting
    {
        get => manifest?.Run.Overwrite ?? false;
        set
        {
            if (manifest == null || manifest.Run.Overwrite == value)
                return;
            if (!EnsureWritable())
                return;
            manifest.Run.Overwrite = value;
            OnPropertyChanged();
            OnManifestEdited();
        }
    }

    // ---------------------------------------------------------------- terrain-форма

    /// <summary>Узел «Встроенный генератор» текущего terrain-пресета (если он уже есть).</summary>
    PresetNode? TerrainNode => manifest?.Layers
        .SelectMany(layer => layer.Nodes)
        .FirstOrDefault(node => node.Kind == PresetNodeKind.Terrain);

    TerrainPresetSettings TerrainModel => terrainCache ??= TerrainNode?.Terrain
        ?? manifest?.Terrain ?? new TerrainPresetSettings();

    void SetTerrain(Action<TerrainPresetSettings> change)
    {
        if (manifest == null || !EnsureWritable())
            return;
        TerrainPresetSettings terrain;
        if (TerrainNode is { } node)
        {
            terrain = node.Terrain ??= new TerrainPresetSettings();
        }
        else
        {
            terrain = manifest.Terrain ??= new TerrainPresetSettings();
        }

        terrainCache = terrain;
        change(terrain);
        OnManifestEdited();
    }

    public GenerationMode TerrainMode
    {
        get => TerrainModel.Mode;
        set
        {
            if (TerrainModel.Mode == value)
                return;
            SetTerrain(terrain => terrain.Mode = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowTerrainAmplitude));
            OnPropertyChanged(nameof(ShowTerrainWaterfalls));
            OnPropertyChanged(nameof(ShowTerrainFlatHeight));
            OnPropertyChanged(nameof(ShowTerrainSourcePresets));
            OnPropertyChanged(nameof(TerrainAmplitudeHint));
        }
    }

    public ICommand SelectTerrainModeCommand { get; }
    public IReadOnlyList<TerrainPreset> TerrainPresetsList => TerrainPresets.All;
    public bool ShowTerrainSourcePresets => TerrainMode == GenerationMode.Beautiful;

    public TerrainPreset? SelectedTerrainPreset
    {
        get
        {
            TerrainPresetSettings model = TerrainModel;
            return TerrainPresets.All.FirstOrDefault(preset =>
                preset.BaseHeight == model.BaseHeight
                && preset.Amplitude == model.Amplitude
                && Math.Abs(preset.Frequency - model.Frequency) < 0.000001
                && preset.FadeWidth == model.FadeWidth
                && preset.WaterLevel == model.WaterLevel
                && preset.CoalPercent == model.CoalPercent
                && preset.IronPercent == model.IronPercent
                && preset.GoldPercent == model.GoldPercent
                && preset.RiverDepth == model.RiverDepth);
        }
        set
        {
            if (value == null)
                return;
            SetTerrain(terrain =>
            {
                terrain.BaseHeight = value.BaseHeight;
                terrain.Amplitude = value.Amplitude;
                terrain.Frequency = value.Frequency;
                terrain.FadeWidth = value.FadeWidth;
                terrain.WaterLevel = value.WaterLevel;
                terrain.CoalPercent = value.CoalPercent;
                terrain.IronPercent = value.IronPercent;
                terrain.GoldPercent = value.GoldPercent;
                terrain.RiverDepth = value.RiverDepth;
            });
            NotifyTerrainFields();
        }
    }

    public bool ShowTerrainAmplitude => TerrainMode != GenerationMode.Fields;
    public bool ShowTerrainWaterfalls => TerrainMode != GenerationMode.Fields;
    public bool ShowTerrainFlatHeight => TerrainMode != GenerationMode.Beautiful;
    public string TerrainAmplitudeHint => ShowTerrainAmplitude
        ? ""
        : "Поля: амплитуда принудительно 0.";

    public int TerrainBaseHeight
    {
        get => TerrainModel.BaseHeight;
        set { if (TerrainModel.BaseHeight != value) SetTerrain(terrain => terrain.BaseHeight = value); }
    }

    public int TerrainAmplitude
    {
        get => TerrainModel.Amplitude;
        set { if (TerrainModel.Amplitude != value) SetTerrain(terrain => terrain.Amplitude = value); }
    }

    public decimal TerrainFrequency
    {
        get => (decimal)Math.Round(TerrainModel.Frequency, 6);
        set { if ((decimal)Math.Round(TerrainModel.Frequency, 6) != value) SetTerrain(terrain => terrain.Frequency = (double)value); }
    }

    public int TerrainFadeWidth
    {
        get => TerrainModel.FadeWidth;
        set { if (TerrainModel.FadeWidth != value) SetTerrain(terrain => terrain.FadeWidth = value); }
    }

    public int TerrainFlatHeight
    {
        get => TerrainModel.FlatHeight;
        set { if (TerrainModel.FlatHeight != value) SetTerrain(terrain => terrain.FlatHeight = value); }
    }

    public int TerrainWaterLevel
    {
        get => TerrainModel.WaterLevel;
        set { if (TerrainModel.WaterLevel != value) SetTerrain(terrain => terrain.WaterLevel = value); }
    }

    public int TerrainRiverDepth
    {
        get => TerrainModel.RiverDepth;
        set { if (TerrainModel.RiverDepth != value) SetTerrain(terrain => terrain.RiverDepth = value); }
    }

    public int TerrainSeed
    {
        get => TerrainModel.Seed;
        set { if (TerrainModel.Seed != value) SetTerrain(terrain => terrain.Seed = value); }
    }

    public int TerrainCoalPercent
    {
        get => TerrainModel.CoalPercent;
        set { if (TerrainModel.CoalPercent != value) SetTerrain(terrain => terrain.CoalPercent = value); }
    }

    public int TerrainIronPercent
    {
        get => TerrainModel.IronPercent;
        set { if (TerrainModel.IronPercent != value) SetTerrain(terrain => terrain.IronPercent = value); }
    }

    public int TerrainGoldPercent
    {
        get => TerrainModel.GoldPercent;
        set { if (TerrainModel.GoldPercent != value) SetTerrain(terrain => terrain.GoldPercent = value); }
    }

    public bool TerrainWaterfalls
    {
        get => TerrainModel.Waterfalls;
        set { if (TerrainModel.Waterfalls != value) SetTerrain(terrain => terrain.Waterfalls = value); }
    }

    public int TerrainSunLevel
    {
        get => TerrainModel.SunLevel;
        set { if (TerrainModel.SunLevel != value) SetTerrain(terrain => terrain.SunLevel = value); }
    }

    void NotifyTerrainFields()
    {
        OnPropertyChanged(nameof(TerrainMode));
        OnPropertyChanged(nameof(SelectedTerrainPreset));
        OnPropertyChanged(nameof(TerrainBaseHeight));
        OnPropertyChanged(nameof(TerrainAmplitude));
        OnPropertyChanged(nameof(TerrainFrequency));
        OnPropertyChanged(nameof(TerrainFadeWidth));
        OnPropertyChanged(nameof(TerrainFlatHeight));
        OnPropertyChanged(nameof(TerrainWaterLevel));
        OnPropertyChanged(nameof(TerrainSeed));
        OnPropertyChanged(nameof(TerrainRiverDepth));
        OnPropertyChanged(nameof(TerrainCoalPercent));
        OnPropertyChanged(nameof(TerrainIronPercent));
        OnPropertyChanged(nameof(TerrainGoldPercent));
        OnPropertyChanged(nameof(TerrainWaterfalls));
        OnPropertyChanged(nameof(TerrainSunLevel));
        OnPropertyChanged(nameof(ShowTerrainAmplitude));
        OnPropertyChanged(nameof(ShowTerrainWaterfalls));
        OnPropertyChanged(nameof(ShowTerrainFlatHeight));
        OnPropertyChanged(nameof(ShowTerrainSourcePresets));
        OnPropertyChanged(nameof(TerrainAmplitudeHint));
    }

    // ---------------------------------------------------------------- слои

    public ObservableCollection<PresetLayerItem> Layers { get; } = new();
    public bool HasLayers => Layers.Count > 0;

    public PresetLayerItem? SelectedLayer
    {
        get => selectedLayer;
        set
        {
            if (!SetProperty(ref selectedLayer, value))
                return;
            OnPropertyChanged(nameof(HasSelectedLayer));
            OnPropertyChanged(nameof(Nodes));
            OnPropertyChanged(nameof(LayerBuilds));
            SelectedNode = null;
            NotifyLayerCommands();
        }
    }

    public bool HasSelectedLayer => selectedLayer != null;
    public ObservableCollection<PresetNodeItem>? Nodes => selectedLayer?.Nodes;
    public ObservableCollection<PresetBuildPoolRow>? LayerBuilds => selectedLayer?.Builds;
    public bool CanRemoveLayer => selectedLayer != null && IsEditable;

    public PresetNodeItem? SelectedNode
    {
        get => selectedNode;
        set
        {
            if (SetProperty(ref selectedNode, value))
            {
                OnPropertyChanged(nameof(HasSelectedNode));
                NotifyNodeCommands();
            }
        }
    }

    public bool HasSelectedNode => selectedNode != null;

    public ICommand AddLayerCommand { get; }
    public ICommand RemoveLayerCommand { get; }
    public ICommand DuplicateLayerCommand { get; }
    public ICommand MoveLayerUpCommand { get; }
    public ICommand MoveLayerDownCommand { get; }
    public ICommand AddScriptNodeCommand { get; }
    public ICommand AddBuildNodeCommand { get; }
    public ICommand RemoveNodeCommand { get; }
    public ICommand DuplicateNodeCommand { get; }
    public ICommand MoveNodeUpCommand { get; }
    public ICommand MoveNodeDownCommand { get; }

    void AddLayer()
    {
        if (manifest == null || IsTerrain || !EnsureWritable())
            return;
        var layer = new PresetLayer
        {
            Id = FreeLayerId("layer"),
            Name = "Слой " + (manifest.Layers.Count + 1).ToString(CultureInfo.InvariantCulture)
        };
        manifest.Layers.Add(layer);
        RebuildLayers(selectId: layer.Id);
        OnManifestEdited();
    }

    void RemoveLayer()
    {
        if (manifest == null || selectedLayer == null || IsTerrain || !EnsureWritable())
            return;
        int index = manifest.Layers.IndexOf(selectedLayer.Model);
        if (index < 0)
            return;
        manifest.Layers.RemoveAt(index);
        RebuildLayers(selectIndex: Math.Min(index, manifest.Layers.Count - 1));
        OnManifestEdited();
    }

    void DuplicateLayer()
    {
        if (manifest == null || selectedLayer == null || !EnsureWritable())
            return;
        int index = manifest.Layers.IndexOf(selectedLayer.Model);
        PresetLayer copy = CloneLayer(selectedLayer.Model);
        copy.Id = FreeLayerId(selectedLayer.Model.Id);
        copy.Name = selectedLayer.Model.Name + " (копия)";
        manifest.Layers.Insert(index + 1, copy);
        RebuildLayers(selectId: copy.Id);
        OnManifestEdited();
    }

    PresetLayer CloneLayer(PresetLayer source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Enabled = source.Enabled,
        Builds = new List<string>(source.Builds),
        DisabledBuilds = new List<string>(source.DisabledBuilds),
        Nodes = source.Nodes.Select(CloneNode).ToList()
    };

    static PresetNode CloneNode(PresetNode source)
    {
        var copy = new PresetNode
        {
            Id = source.Id,
            Kind = source.Kind,
            Name = source.Name,
            Enabled = source.Enabled,
            Script = source.Script,
            Generator = source.Generator,
            Terrain = source.Terrain == null ? null : new TerrainPresetSettings
            {
                Mode = source.Terrain.Mode,
                Seed = source.Terrain.Seed,
                BaseHeight = source.Terrain.BaseHeight,
                Amplitude = source.Terrain.Amplitude,
                Frequency = source.Terrain.Frequency,
                FadeWidth = source.Terrain.FadeWidth,
                FlatHeight = source.Terrain.FlatHeight,
                WaterLevel = source.Terrain.WaterLevel,
                RiverDepth = source.Terrain.RiverDepth,
                CoalPercent = source.Terrain.CoalPercent,
                IronPercent = source.Terrain.IronPercent,
                GoldPercent = source.Terrain.GoldPercent,
                Waterfalls = source.Terrain.Waterfalls,
                SunLevel = source.Terrain.SunLevel
            },
            Parameters = source.Parameters.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            Build = source.Build,
            Placement = source.Placement == null ? null : new BuildPlacement
            {
                Mode = source.Placement.Mode,
                ChancePercent = source.Placement.ChancePercent,
                Anchor = source.Placement.Anchor,
                Offset = (int[])(source.Placement.Offset ?? new[] { 16, 0, 16 }).Clone(),
                MinY = source.Placement.MinY,
                MaxY = source.Placement.MaxY,
                Radius = source.Placement.Radius
            }
        };
        NormalizeNode(copy);
        return copy;
    }

    void MoveLayer(int delta)
    {
        if (manifest == null || selectedLayer == null || !EnsureWritable())
            return;
        int index = manifest.Layers.IndexOf(selectedLayer.Model);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= manifest.Layers.Count)
            return;
        (manifest.Layers[index], manifest.Layers[target]) = (manifest.Layers[target], manifest.Layers[index]);
        RebuildLayers(selectIndex: target);
        OnManifestEdited();
    }

    void AddScriptNode()
    {
        if (selectedLayer == null || IsTerrain || !EnsureWritable())
            return;
        var node = new PresetNode
        {
            Id = FreeNodeId(selectedLayer.Model, "node"),
            Kind = PresetNodeKind.Script,
            Name = "Новый скрипт",
            Script = ScriptPaths.FirstOrDefault(),
            Generator = null,
            Build = null,
            Placement = null,
            Terrain = null
        };
        selectedLayer.Model.Nodes.Add(node);
        selectedLayer.Reload();
        SelectedNode = selectedLayer.Nodes.LastOrDefault();
        OnManifestEdited();
    }

    void AddBuildNode()
    {
        if (selectedLayer == null || IsTerrain || !EnsureWritable())
            return;
        var node = new PresetNode
        {
            Id = FreeNodeId(selectedLayer.Model, "build"),
            Kind = PresetNodeKind.Build,
            Name = "Новая постройка",
            Build = BuildPaths.FirstOrDefault(),
            Script = null,
            Generator = null,
            Terrain = null,
            Placement = new BuildPlacement()
        };
        selectedLayer.Model.Nodes.Add(node);
        selectedLayer.Reload();
        SelectedNode = selectedLayer.Nodes.LastOrDefault();
        OnManifestEdited();
    }

    void RemoveNode()
    {
        if (selectedLayer == null || selectedNode == null || IsTerrain || !EnsureWritable())
            return;
        int index = selectedLayer.Model.Nodes.IndexOf(selectedNode.Model);
        if (index < 0)
            return;
        selectedLayer.Model.Nodes.RemoveAt(index);
        selectedLayer.Reload();
        SelectedNode = selectedLayer.Nodes.ElementAtOrDefault(Math.Min(index, selectedLayer.Nodes.Count - 1));
        OnManifestEdited();
    }

    void DuplicateNode()
    {
        if (selectedLayer == null || selectedNode == null || !EnsureWritable())
            return;
        int index = selectedLayer.Model.Nodes.IndexOf(selectedNode.Model);
        PresetNode copy = CloneNode(selectedNode.Model);
        copy.Id = FreeNodeId(selectedLayer.Model, selectedNode.Model.Id);
        copy.Name += " (копия)";
        selectedLayer.Model.Nodes.Insert(index + 1, copy);
        selectedLayer.Reload();
        SelectedNode = selectedLayer.Nodes.ElementAtOrDefault(index + 1);
        OnManifestEdited();
    }

    void MoveNode(int delta)
    {
        if (selectedLayer == null || selectedNode == null || !EnsureWritable())
            return;
        List<PresetNode> nodes = selectedLayer.Model.Nodes;
        int index = nodes.IndexOf(selectedNode.Model);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= nodes.Count)
            return;
        (nodes[index], nodes[target]) = (nodes[target], nodes[index]);
        selectedLayer.Reload();
        SelectedNode = selectedLayer.Nodes[target];
        OnManifestEdited();
    }

    public IReadOnlyList<string> ScriptPaths => scriptFiles.Where(f => f.IsScript).Select(f => f.RelativePath).ToList();
    public IReadOnlyList<string> BuildPaths => scriptFiles.Where(f => f.IsBuild).Select(f => f.RelativePath).ToList();

    string FreeLayerId(string basis)
    {
        var used = new HashSet<string>(manifest?.Layers.Select(layer => layer.Id) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        string candidate = SanitizeId(basis, "layer");
        for (int i = 2; used.Contains(candidate); i++)
            candidate = SanitizeId(basis, "layer") + "-" + i.ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    static string FreeNodeId(PresetLayer layer, string basis)
    {
        var used = new HashSet<string>(layer.Nodes.Select(node => node.Id), StringComparer.Ordinal);
        string candidate = SanitizeId(basis, "node");
        for (int i = 2; used.Contains(candidate); i++)
            candidate = SanitizeId(basis, "node") + "-" + i.ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    static string SanitizeId(string? text, string fallback)
    {
        string source = (text ?? "").Trim().ToLowerInvariant();
        var builder = new StringBuilder(source.Length);
        foreach (char c in source)
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
        string result = builder.ToString().Trim('-', '.', '_');
        if (result.Length == 0 || !char.IsAsciiLetterOrDigit(result[0]))
            result = fallback;
        return result.Length > 64 ? result[..64] : result;
    }

    void RebuildLayers(string? selectId = null, int selectIndex = -1)
    {
        string? keepId = selectId ?? selectedLayer?.Model.Id;
        int keepIndex = selectIndex >= 0
            ? selectIndex
            : Layers.ToList().FindIndex(layer => layer.Model.Id == keepId);
        var expanded = new HashSet<string>(
            Layers.Where(layer => layer.IsExpanded).Select(layer => layer.Model.Id), StringComparer.Ordinal);

        Layers.Clear();
        foreach (PresetLayer layer in manifest?.Layers ?? new List<PresetLayer>())
        {
            var item = new PresetLayerItem(this, layer);
            item.IsExpanded = expanded.Contains(layer.Id)
                || (selectId != null && string.Equals(layer.Id, selectId, StringComparison.Ordinal)
                    && !expanded.Contains(layer.Id));
            Layers.Add(item);
        }

        OnPropertyChanged(nameof(HasLayers));
        OnPropertyChanged(nameof(ScriptPaths));
        OnPropertyChanged(nameof(BuildPaths));
        SelectedLayer = keepId != null
            ? Layers.FirstOrDefault(layer => layer.Model.Id == keepId)
            : keepIndex >= 0 && keepIndex < Layers.Count ? Layers[keepIndex] : Layers.FirstOrDefault();
        NotifyLayerCommands();
    }

    // ---------------------------------------------------------------- пулы построек

    public ObservableCollection<PresetBuildPoolRow> GlobalBuildPool { get; } = new();
    public ICommand AddGlobalBuildCommand { get; }
    public ICommand RemoveGlobalBuildCommand { get; }
    public ICommand AddLayerBuildCommand { get; }
    public ICommand RemoveLayerBuildCommand { get; }
    public ICommand ImportBuildCommand { get; }

    async Task AddGlobalBuildAsync()
    {
        if (IsTerrain)
            return;
        string? relative = await PickBuildAsync();
        if (relative == null || manifest == null)
            return;
        if (!manifest.BuildPool.Contains(relative, StringComparer.Ordinal))
            manifest.BuildPool.Add(relative);
        GlobalBuildPool.Add(CreateGlobalBuildRow(relative));
        OnManifestEdited();
    }

    void RemoveGlobalBuild(string? relative)
    {
        if (manifest == null || !EnsureWritable() || relative == null)
            return;
        manifest.BuildPool.Remove(relative);
        if (GlobalBuildPool.FirstOrDefault(row => row.RelativePath == relative) is { } row)
            GlobalBuildPool.Remove(row);
        OnManifestEdited();
    }

    PresetBuildPoolRow CreateGlobalBuildRow(string relative)
    {
        string captured = relative;
        return new PresetBuildPoolRow(captured,
            new RelayCommand(() => RemoveGlobalBuild(captured)),
            preview: CreateBuildPreview(() => captured));
    }

    async Task AddLayerBuildAsync()
    {
        if (selectedLayer == null || IsTerrain)
            return;
        string? relative = await PickBuildAsync();
        if (relative == null)
            return;
        if (!selectedLayer.Model.Builds.Contains(relative, StringComparer.Ordinal))
        {
            selectedLayer.Model.Builds.Add(relative);
            selectedLayer.Builds.Add(selectedLayer.CreateBuildRow(relative));
            selectedLayer.NotifyBuildsChanged();
            OnManifestEdited();
        }
    }

    void RemoveLayerBuild(string? relative)
    {
        if (selectedLayer == null || !EnsureWritable() || relative == null)
            return;
        selectedLayer.Model.Builds.Remove(relative);
        selectedLayer.Model.DisabledBuilds.Remove(relative);
        if (selectedLayer.Builds.FirstOrDefault(row => row.RelativePath == relative) is { } row)
            selectedLayer.Builds.Remove(row);
        selectedLayer.NotifyBuildsChanged();
        OnManifestEdited();
    }

    /// <summary>Предпросмотр .bsbuild для строки слоя/пула: путь резолвится внутри пресета.</summary>
    public PresetBuildPreviewViewModel CreateBuildPreview(Func<string?> relativeProvider)
        => new(() => ResolvePresetPath(relativeProvider()), services.UiPreferences);

    string? ResolvePresetPath(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || string.IsNullOrWhiteSpace(root))
            return null;
        return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>Импорт .bsbuild прямо в выбранный узел постройки.</summary>
    async Task ImportBuildAsync()
    {
        string? relative = await PickBuildAsync();
        if (relative == null || selectedNode == null)
            return;
        selectedNode.SelectedBuild = relative;
    }

    /// <summary>Импорт .bsbuild в конкретную строку узла-постройки (кнопка внутри аккордеона).</summary>
    public async Task ImportBuildIntoNodeAsync(PresetNodeItem node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Model.Kind != PresetNodeKind.Build)
            return;
        string? relative = await PickBuildAsync();
        if (relative != null)
            node.SelectedBuild = relative;
    }

    /// <summary>Выбирает .bsbuild и кладёт его в builds/ пресета, возвращая относительный путь.</summary>
    async Task<string?> PickBuildAsync()
    {
        string? source = await dialogs.PickBuildFileAsync(CancellationToken.None);
        if (string.IsNullOrWhiteSpace(source))
            return null;
        if (!EnsureWritable())
            return null;
        if (!services.PresetService.ImportBuild(rootSafe, source, out string? relative,
                out IReadOnlyList<PresetDiagnostic> diagnostics))
        {
            LoadDiagnostics(diagnostics);
            StatusText = "Постройка не добавлена.";
            return null;
        }

        RebuildFiles(relative);
        return relative;
    }

    string rootSafe => string.IsNullOrWhiteSpace(root) ? services.PresetPaths.UserRoot : root;

    // ---------------------------------------------------------------- скрипты

    string root = "";

    public ObservableCollection<PresetFileItem> Files => scriptFiles;
    public bool HasFiles => scriptFiles.Count > 0;

    public PresetFileItem? SelectedFile
    {
        get => selectedFile;
        set
        {
            if (!SetProperty(ref selectedFile, value))
                return;
            OnPropertyChanged(nameof(HasSelectedScript));
            OnPropertyChanged(nameof(CanEditScript));
            OnPropertyChanged(nameof(SelectedFileIsBuild));
            OnPropertyChanged(nameof(SelectedFileHint));
            LoadScriptText();
        }
    }

    public bool HasSelectedScript => selectedFile is { IsScript: true };
    public bool CanEditScript => HasSelectedScript && IsEditable;
    public bool SelectedFileIsBuild => selectedFile is { IsBuild: true };

    public string SelectedFileHint => selectedFile == null
        ? "Выберите файл дерева."
        : selectedFile.IsBuild
            ? "Постройка .bsbuild: бинарный формат, текстом не редактируется."
            : selectedFile.RelativePath;

    public string ScriptText
    {
        get => scriptText;
        set => SetProperty(ref scriptText, value ?? "");
    }

    public string ScriptStatus
    {
        get => scriptStatus;
        private set => SetProperty(ref scriptStatus, value);
    }

    public string NewScriptName
    {
        get => newScriptName;
        set => SetProperty(ref newScriptName, value ?? "");
    }

    public ICommand SaveScriptCommand { get; }
    public ICommand ReloadScriptCommand { get; }
    public ICommand CheckScriptCommand { get; }
    public ICommand CreateScriptCommand { get; }
    public ICommand ImportScriptCommand { get; }

    void LoadScriptText()
    {
        ScriptStatus = "";
        if (selectedFile is not { IsScript: true } file)
        {
            ScriptText = "";
            return;
        }

        string? text = services.PresetService.ReadScript(root, file.RelativePath, out IReadOnlyList<PresetDiagnostic> read);
        if (text == null)
        {
            ScriptText = "";
            LoadDiagnostics(read);
            ScriptStatus = "Скрипт не прочитан.";
            return;
        }

        ScriptText = text;
        ScriptStatus = "Файл открыт: " + file.RelativePath;
    }

    public async Task SaveScriptAsync()
    {
        if (selectedFile is not { IsScript: true } file)
            return;
        if (!EnsureWritable())
            return;
        if (!services.PresetService.WriteScript(root, file.RelativePath, ScriptText, out IReadOnlyList<PresetDiagnostic> written))
        {
            LoadDiagnostics(written);
            ScriptStatus = "Скрипт не сохранён.";
            return;
        }

        ScriptStatus = "Сохранено: " + file.RelativePath;
        await CheckAsync();
    }

    async Task CreateScriptAsync()
    {
        if (!EnsureWritable())
            return;
        string name = SanitizeId(NewScriptName, "скрипт");
        string relative = "scripts/" + name + ".cubic";
        if (services.PresetService.Exists(root, relative))
        {
            ScriptStatus = "Файл уже существует: " + relative;
            return;
        }

        string template =
            "@генератор(\"" + name + "\", слой=\"слой\")\n" +
            "функция " + name + "(чанк):\n" +
            "    параметр высота = 8\n" +
            "    чанк.заполнить(\"stone\", 0, высота)\n";
        if (!services.PresetService.WriteScript(root, relative, template, out IReadOnlyList<PresetDiagnostic> written))
        {
            LoadDiagnostics(written);
            return;
        }

        NewScriptName = "";
        RebuildFiles(relative);
        await CheckAsync();
    }

    async Task ImportScriptAsync()
    {
        await ImportScriptFileAsync();
    }

    /// <summary>Импорт .cubic в конкретный узел (кнопка внутри аккордеона узла).</summary>
    public async Task ImportScriptIntoNodeAsync(PresetNodeItem node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Model.Kind != PresetNodeKind.Script)
            return;
        string? relative = await ImportScriptFileAsync();
        if (relative != null)
            node.SelectedScript = relative;
    }

    /// <summary>Копирует выбранный .cubic в папку пресета и возвращает относительный путь.</summary>
    async Task<string?> ImportScriptFileAsync()
    {
        string? source = await dialogs.PickCubicFileAsync(CancellationToken.None);
        if (string.IsNullOrWhiteSpace(source))
            return null;
        if (!EnsureWritable())
            return null;
        if (!services.PresetService.ImportScript(root, source, out string? relative,
                out IReadOnlyList<PresetDiagnostic> diagnostics))
        {
            LoadDiagnostics(diagnostics);
            ScriptStatus = "Скрипт не импортирован.";
            return null;
        }

        RebuildFiles(relative);
        await CheckAsync();
        return relative;
    }

    void RebuildFiles(string? selectRelative = null)
    {
        string? selected = selectRelative ?? selectedFile?.RelativePath;
        scriptFiles.Clear();
        if (manifest != null)
        {
            foreach (string relative in services.PresetService.ListFiles(root))
                scriptFiles.Add(new PresetFileItem(relative, UsedByNodes(relative)));
        }

        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(ScriptPaths));
        OnPropertyChanged(nameof(BuildPaths));
        foreach (PresetLayerItem layer in Layers)
        {
            foreach (PresetNodeItem node in layer.Nodes)
                node.NotifyFileOptions();
        }
        SelectedFile = scriptFiles.FirstOrDefault(file => file.RelativePath == selected)
            ?? scriptFiles.FirstOrDefault();
    }

    bool UsedByNodes(string relative)
    {
        if (manifest == null)
            return false;
        if (manifest.BuildPool.Contains(relative, StringComparer.Ordinal))
            return true;
        foreach (PresetLayer layer in manifest.Layers)
        {
            if (layer.Builds.Contains(relative, StringComparer.Ordinal))
                return true;
            foreach (PresetNode node in layer.Nodes)
            {
                if (string.Equals(node.Script, relative, StringComparison.Ordinal)
                    || string.Equals(node.Build, relative, StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    // ---------------------------------------------------------------- диагностика и проверка

    public ObservableCollection<PresetDiagnosticRow> Diagnostics => diagnostics;
    public bool HasDiagnostics => diagnostics.Count > 0;
    public bool HasErrors => diagnostics.Any(row => row.IsError);
    public bool ShowDiagnostics => HasManifest || HasDiagnostics;

    public string DiagnosticsSummary => HasDiagnostics
        ? "ошибок: " + diagnostics.Count(row => row.IsError).ToString(CultureInfo.InvariantCulture)
          + ", предупреждений: " + diagnostics.Count(row => !row.IsError).ToString(CultureInfo.InvariantCulture)
        : "Диагностика пуста.";

    public string CompileStatus
    {
        get => compileStatus;
        private set => SetProperty(ref compileStatus, value);
    }

    public bool IsChecking
    {
        get => isChecking;
        private set
        {
            if (SetProperty(ref isChecking, value))
            {
                ((AsyncRelayCommand)CheckCommand).NotifyCanExecuteChanged();
                ((AsyncRelayCommand)CheckScriptCommand).NotifyCanExecuteChanged();
            }
        }
    }

    public ICommand CheckCommand { get; }

    public Task CheckAsync()
    {
        if (manifest == null)
            return Task.CompletedTask;

        var all = new List<PresetDiagnostic>();
        all.AddRange(loadDiagnostics);

        try
        {
            if (manifest.Runtime == PresetRuntime.Terrain)
            {
                all.AddRange(PresetValidator.Validate(manifest, root));
                TerrainPresetSettings? terrain = TerrainNode?.Terrain ?? manifest.Terrain;
                if (terrain != null)
                {
                    GenerationRequest request = terrain.ToRequest(
                        new ChunkSpan(0, 0, 0, 0, 0, 0), terrain.Seed, terrain.SunLevel);
                    var errors = new List<string>();
                    var warnings = new List<string>();
                    request.Validate(errors, warnings);
                    foreach (string error in errors)
                        all.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                            "terrain: " + error, root));
                    foreach (string warning in warnings)
                        all.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Warning,
                            "terrain: " + warning, root));
                }

                compile = null;
                LoadDiagnostics(all);
                CompileStatus = diagnostics.Any(row => row.IsError)
                    ? "Параметры рельефа содержат ошибки."
                    : "Параметры рельефа корректны.";
                return Task.CompletedTask;
            }

            PresetCompileResult result = PresetCompiler.Compile(manifest, root);
            compile = result;
            all.AddRange(result.Diagnostics);
            LoadDiagnostics(all);

            CompileStatus = result.Ok
                ? "Пресет компилируется: слоёв " + result.Layers.Count.ToString(CultureInfo.InvariantCulture)
                  + ", экземпляров " + result.Instances.Count.ToString(CultureInfo.InvariantCulture) + "."
                : diagnostics.Any(row => row.IsError)
                    ? "Пресет не компилируется: " + diagnostics.Count(row => row.IsError).ToString(CultureInfo.InvariantCulture)
                      + " ошибок."
                    : "Пресет пуст: добавьте слой с узлом.";

            RefreshDescriptorRows();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            compile = null;
            all.Add(new PresetDiagnostic(PresetDiagnosticCodes.ScriptInvalid, PresetSeverity.Error,
                "Проверка пресета не удалась: " + exception.Message, root));
            LoadDiagnostics(all);
            CompileStatus = "Пресет не проверен: " + exception.Message;
        }

        return Task.CompletedTask;
    }

    void RefreshDescriptorRows()
    {
        foreach (PresetLayerItem layer in Layers)
        {
            foreach (PresetNodeItem node in layer.Nodes)
            {
                node.RefreshGenerators(selectFirst: false);
                node.RebuildParameters();
            }
        }
    }

    void LoadDiagnostics(IEnumerable<PresetDiagnostic> messages)
    {
        diagnostics.Clear();
        foreach (PresetDiagnostic message in messages
                     .GroupBy(m => (m.Code, m.Severity, m.Message, m.Path, m.Line, m.Column))
                     .Select(group => group.First()))
        {
            PresetDiagnostic captured = message;
            diagnostics.Add(new PresetDiagnosticRow(captured,
                new RelayCommand(() => OpenDiagnostic(captured.Path, captured.Line))));
        }

        OnPropertyChanged(nameof(HasDiagnostics));
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(DiagnosticsSummary));
        OnPropertyChanged(nameof(ShowDiagnostics));
    }

    // Позиция выделения в редакторе скрипта: клик по диагностике открывает файл и строку.
    public int ScriptSelectionStart
    {
        get => scriptSelectionStart;
        private set => SetProperty(ref scriptSelectionStart, value);
    }

    public int ScriptSelectionEnd
    {
        get => scriptSelectionEnd;
        private set => SetProperty(ref scriptSelectionEnd, value);
    }

    void OpenDiagnostic(string path, int line)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        string relative;
        try
        {
            relative = Path.IsPathRooted(path)
                ? Path.GetRelativePath(root, path).Replace('\\', '/')
                : path.Replace('\\', '/');
        }
        catch (ArgumentException)
        {
            relative = path.Replace('\\', '/');
        }

        PresetFileItem? file = scriptFiles.FirstOrDefault(item =>
                                 string.Equals(item.RelativePath, relative, StringComparison.Ordinal))
                             ?? scriptFiles.FirstOrDefault(item =>
                                 string.Equals(item.FileName, Path.GetFileName(path), StringComparison.Ordinal));
        if (file == null)
            return;
        SelectedFile = file;
        if (!file.IsScript || line <= 0)
            return;

        int start = LineStart(ScriptText, line);
        ScriptSelectionStart = start;
        ScriptSelectionEnd = start + LineLength(ScriptText, start);
    }

    static int LineStart(string text, int line)
    {
        int index = 0;
        for (int current = 1; current < line && index < text.Length; current++)
        {
            int newline = text.IndexOf('\n', index);
            if (newline < 0)
                return text.Length;
            index = newline + 1;
        }

        return Math.Min(index, text.Length);
    }

    static int LineLength(string text, int start)
    {
        int newline = text.IndexOf('\n', start);
        return (newline < 0 ? text.Length : newline) - start;
    }

    /// <summary>Дескрипторы генераторов выбранного файла из последней компиляции.</summary>
    public IReadOnlyList<GeneratorDescriptor> DescriptorsForScript(string? script)
    {
        if (compile?.Program == null || string.IsNullOrWhiteSpace(script))
            return Array.Empty<GeneratorDescriptor>();
        string module = ModuleOf(script);
        return compile.Program.Generators
            .Where(descriptor => string.Equals(ModuleOfQualified(descriptor.QualifiedName), module, StringComparison.Ordinal))
            .ToList();
    }

    public GeneratorDescriptor? FindGeneratorDescriptor(string? script, string? generator)
    {
        IReadOnlyList<GeneratorDescriptor> list = DescriptorsForScript(script);
        if (list.Count == 0)
            return null;
        if (!string.IsNullOrWhiteSpace(generator))
            return list.FirstOrDefault(descriptor => string.Equals(descriptor.Name, generator, StringComparison.Ordinal))
                ?? list[0];
        return list.Count == 1 ? list[0] : null;
    }

    static string ModuleOf(string path)
    {
        string normalized = path.Replace('\\', '/').TrimStart('.', '/');
        return normalized.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase)
            ? normalized[..^".cubic".Length]
            : normalized;
    }

    static string ModuleOfQualified(string qualified)
    {
        int index = qualified.IndexOf("::", StringComparison.Ordinal);
        return index >= 0 ? qualified[..index] : qualified;
    }

    // ---------------------------------------------------------------- сохранение и черновик

    public bool IsDirty
    {
        get => isDirty;
        private set => SetProperty(ref isDirty, value);
    }

    public string DraftStatus
    {
        get => draftStatus;
        private set
        {
            if (SetProperty(ref draftStatus, value))
                OnPropertyChanged(nameof(HasDraftStatus));
        }
    }

    public bool HasDraftStatus => !string.IsNullOrWhiteSpace(draftStatus);

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <summary>Задержка автосохранения черновика; тесты выставляют 1 мс.</summary>
    public int DraftAutoSaveDelayMs
    {
        get => draftAutoSaveDelayMs;
        set => draftAutoSaveDelayMs = Math.Max(1, value);
    }

    public ICommand SaveCommand { get; }
    public ICommand SaveAsCommand { get; }
    public ICommand DiscardDraftCommand { get; }
    public ICommand DeleteDraftCommand { get; }
    public ICommand DuplicateToUserCommand { get; }

    /// <summary>Любая правка манифеста: уведомляет превью/план и планирует сохранение черновика.</summary>
    public void OnManifestEdited()
    {
        if (manifest == null)
            return;
        ManifestChanged?.Invoke();
        if (IsDraft)
        {
            ScheduleDraftSave();
        }
        else if (autoForked)
        {
            // Первая правка встроенного пресета: копия уже создана, сразу фиксируем её на диск.
            autoForked = false;
            SaveForkedNow();
        }
        else
        {
            IsDirty = true;
        }
        ((AsyncRelayCommand)SaveCommand).NotifyCanExecuteChanged();
    }

    void SaveForkedNow()
    {
        if (manifest == null || entry == null)
            return;
        try
        {
            PresetSaveResult saved = services.PresetService.Save(manifest, Path.GetFileName(entry.FolderPath));
            LoadDiagnostics(saved.Diagnostics);
            IsDirty = false;
            string folder = entry.FolderPath;
            // Браузер обновляется после текущей правки: редактор к этому моменту уже сохранён.
            Dispatcher.UIThread.Post(() => PresetListChanged?.Invoke(folder));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException)
        {
            StatusText = "Копия не сохранена: " + exception.Message;
            IsDirty = true;
        }
    }

    /// <summary>
    /// id слоя/узла/пресета входит в имя экземпляра и поток случайности: предупреждаем,
    /// что после переименования результат генерации изменится.
    /// </summary>
    public void NotifyIdChanged(string what)
    {
        StatusText = "id " + what + " изменён: имя входит в поток случайности, результат генерации изменится.";
    }

    void ScheduleDraftSave()
    {
        draftCts?.Cancel();
        draftCts?.Dispose();
        var cts = new CancellationTokenSource();
        draftCts = cts;
        _ = SaveDraftAfterDelayAsync(cts.Token);
    }

    async Task SaveDraftAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(DraftAutoSaveDelayMs, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ct.IsCancellationRequested)
            return;
        if (Dispatcher.UIThread.CheckAccess())
            SaveDraftNow();
        else
            Dispatcher.UIThread.Post(SaveDraftNow);
    }

    /// <summary>Немедленное сохранение черновика (кнопка и тесты).</summary>
    public void SaveDraftNow()
    {
        if (!IsDraft || manifest == null)
            return;
        try
        {
            string id = draftId.Length > 0 ? draftId : DraftIdOf(entry!);
            PresetEntry draft = services.PresetWorkspace.SaveDraft(manifest, id);
            draftId = id;
            entry = draft;
            root = draft.FolderPath;
            DraftStatus = "Черновик сохранён.";
            IsDirty = false;
            DraftSaved?.Invoke(draft);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DraftStatus = "Черновик не сохранён: " + exception.Message;
        }
    }

    public async Task SaveAsync()
    {
        if (manifest == null || !EnsureWritable())
            return;
        if (IsDraft)
        {
            SaveDraftNow();
            return;
        }

        string? folderName = entry != null && !IsDraft ? Path.GetFileName(entry.FolderPath) : null;
        PresetSaveResult result = services.PresetService.Save(manifest, folderName);
        LoadDiagnostics(result.Diagnostics);
        StatusText = result.Ok ? "Пресет сохранён: " + result.FolderPath : "Пресет сохранён с ошибками.";
        IsDirty = false;
        PresetListChanged?.Invoke(null);
        await CheckAsync();
    }

    public async Task SaveDraftAsAsync()
    {
        if (manifest == null || !IsDraft)
            return;
        string draftId = CurrentDraftId;
        if (draftId.Length == 0)
        {
            StatusText = "Черновик не найден.";
            return;
        }
        string id = SanitizeId(Id, "preset");
        string name = string.IsNullOrWhiteSpace(Name) ? "Свой пресет" : Name.Trim();
        bool overwrite = false;
        if (services.PresetService.UserPresetExists(id))
        {
            overwrite = await dialogs.ConfirmAsync(
                "Сохранить пресет",
                "Пресет «" + id + "» уже существует. Перезаписать его (старый уйдёт в .trash)?",
                CancellationToken.None, "Перезаписать", danger: true);
            if (!overwrite)
                return;
        }

        PresetEntry? promoted = services.PresetWorkspace.PromoteDraft(manifest, draftId, id, name, overwrite,
            out IReadOnlyList<PresetDiagnostic> promote);
        LoadDiagnostics(promote);
        if (promoted == null)
        {
            StatusText = "Черновик не сохранён как пресет.";
            return;
        }

        StatusText = "Черновик сохранён как пресет: " + id;
        DraftStatus = "";
        // PromoteDraft переносит папку черновика: удалять его отдельно не нужно.
        PresetListChanged?.Invoke(promoted.FolderPath);
        if (entry == null || IsDraft
            || !string.Equals(entry.FolderPath, promoted.FolderPath, StringComparison.Ordinal))
            Load(promoted);
        await CheckAsync();
    }

    void DeleteDraft()
    {
        if (!IsDraft)
            return;
        draftCts?.Cancel();
        draftCts?.Dispose();
        draftCts = null;
        if (draftId.Length > 0)
            services.PresetService.DeleteDraft(draftId);
        DraftStatus = "";
        entry = null;
        manifest = null;
        root = "";
        draftId = "";
        IsDirty = false;
        ClearAll();
        PresetListChanged?.Invoke(null);
    }

    void ReloadFromDisk()
    {
        if (entry == null)
            return;
        Load(entry);
    }

    public async Task DuplicateToUserAsync()
    {
        if (entry == null || manifest == null)
            return;
        string id = services.PresetWorkspace.FreeId(manifest.Id);
        PresetEntry? copy = services.PresetService.Duplicate(entry, id, manifest.Name + " (копия)",
            out IReadOnlyList<PresetDiagnostic> duplicate);
        LoadDiagnostics(duplicate);
        if (copy == null)
        {
            StatusText = "Копия не создана.";
            return;
        }

        StatusText = "Создана пользовательская копия: " + id;
        PresetListChanged?.Invoke(copy.FolderPath);
        Load(copy);
        await CheckAsync();
    }

    // ---------------------------------------------------------------- загрузка

    public void Load(PresetEntry? preset)
    {
        draftCts?.Cancel();
        draftCts?.Dispose();
        draftCts = null;

        entry = preset;
        root = preset?.FolderPath ?? "";
        terrainCache = null;
        compile = null;

        if (preset == null)
        {
            manifest = null;
            broken = false;
            loadDiagnostics = Array.Empty<PresetDiagnostic>();
            isReadOnly = false;
            draftId = "";
            ClearAll();
            return;
        }

        draftId = IsDraft ? DraftIdOf(preset) : "";

        PresetLoadResult loaded;
        try
        {
            loaded = IsDraft && services.PresetService.LoadDraft(draftId) is { } draft
                ? draft
                : services.PresetService.Load(preset.FolderPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            manifest = null;
            isReadOnly = true;
            LoadDiagnostics(new[]
            {
                new PresetDiagnostic(PresetDiagnosticCodes.JsonInvalid, PresetSeverity.Error,
                    "Пресет не прочитан: " + exception.Message, preset.FolderPath)
            });
            StatusText = "Пресет не прочитан: " + exception.Message;
            NotifyHeader();
            return;
        }

        manifest = loaded.Manifest;
        IReadOnlyList<PresetDiagnostic> validation = Array.Empty<PresetDiagnostic>();
        if (manifest != null)
        {
            NormalizeManifest(manifest);
            NormalizeTerrain(manifest);
            // Диагностика чтения пересчитывается по нормализованной модели: старые ошибки
            // (например, лишнее размещение у script-узла) больше не блокируют правку.
            validation = PresetValidator.Validate(manifest, root);
        }

        loadDiagnostics = loaded.Diagnostics
            .Where(message => message.Code is PresetDiagnosticCodes.JsonInvalid
                or PresetDiagnosticCodes.ManifestMissing)
            .Concat(validation)
            .ToList();
        broken = manifest == null
            || loadDiagnostics.Any(message => message.Severity == PresetSeverity.Error);
        isReadOnly = loaded.ReadOnly || broken;
        IsDirty = false;
        DraftStatus = IsDraft ? "Черновик восстановлен." : "";

        tags.Clear();
        if (manifest != null)
        {
            foreach (string tag in manifest.Tags ?? new List<string>())
                tags.Add(new PresetTagRow(tag, new RelayCommand(() => RemoveTag(tag))));
        }

        GlobalBuildPool.Clear();
        foreach (string build in manifest?.BuildPool ?? new List<string>())
            GlobalBuildPool.Add(CreateGlobalBuildRow(build));

        RebuildLayers();
        RebuildFiles();
        LoadDiagnostics(loadDiagnostics);

        NotifyHeader();
        CheckAsync();
    }

    /// <summary>Папка черновика задаёт его id; fallback — manifest.id.</summary>
    static string DraftIdOf(PresetEntry entry)
    {
        string folder = Path.GetFileName(entry.FolderPath.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return folder.Length > 0 ? folder : entry.Id;
    }

    /// <summary>
    /// Null-коллекции из ручного JSON приводятся к пустым: редактор показывает пресет,
    /// не падая на полях, которые пользователь мог записать как null.
    /// </summary>
    static void NormalizeManifest(PresetManifest manifest)
    {
        if (manifest.Tags is null)
            manifest.Tags = new List<string>();
        if (manifest.Layers is null)
            manifest.Layers = new List<PresetLayer>();
        if (manifest.BuildPool is null)
            manifest.BuildPool = new List<string>();
        if (manifest.Run is null)
            manifest.Run = new PresetRunSettings();
        foreach (PresetLayer layer in manifest.Layers)
        {
            if (layer.Builds is null)
                layer.Builds = new List<string>();
            if (layer.DisabledBuilds is null)
                layer.DisabledBuilds = new List<string>();
            if (layer.Nodes is null)
                layer.Nodes = new List<PresetNode>();
            foreach (PresetNode node in layer.Nodes)
            {
                if (node.Parameters is null)
                    node.Parameters = new Dictionary<string, object?>();
                NormalizeNode(node);
            }
        }
    }

    /// <summary>
    /// Поля узла приводятся к его виду: placement/build есть только у постройки, script/generator
    /// только у скрипта, terrain — только у встроенного генератора. Это же снимает placement,
    /// который мог появиться у script-узла из старого JSON или из привязок UI.
    /// </summary>
    static void NormalizeNode(PresetNode node)
    {
        switch (node.Kind)
        {
            case PresetNodeKind.Script:
                node.Build = null;
                node.Placement = null;
                node.Terrain = null;
                break;
            case PresetNodeKind.Build:
                node.Script = null;
                node.Generator = null;
                node.Terrain = null;
                node.Placement ??= new BuildPlacement();
                break;
            default:
                node.Script = null;
                node.Generator = null;
                node.Build = null;
                node.Placement = null;
                break;
        }
    }

    /// <summary>
    /// Terrain-пресет показывается одним слоем и узлом «Встроенный генератор». Старый
    /// manifest.terrain остаётся fallback: при загрузке значения переносятся в узел, чтобы
    /// редактор и запуск работали с одним источником.
    /// </summary>
    static void NormalizeTerrain(PresetManifest manifest)
    {
        if (manifest.Runtime != PresetRuntime.Terrain)
            return;
        if (manifest.Layers.Count == 0)
        {
            manifest.Layers.Add(new PresetLayer
            {
                Id = FreeTerrainLayerId(manifest),
                Name = "Слои"
            });
        }

        PresetLayer layer = manifest.Layers[0];
        PresetNode? node = manifest.Layers
            .SelectMany(item => item.Nodes)
            .FirstOrDefault(item => item.Kind == PresetNodeKind.Terrain);
        if (node == null)
        {
            layer.Nodes.Add(new PresetNode
            {
                Id = "terrain",
                Kind = PresetNodeKind.Terrain,
                Name = "Встроенный генератор",
                Terrain = manifest.Terrain ?? new TerrainPresetSettings()
            });
        }
        else
        {
            node.Terrain ??= manifest.Terrain ?? new TerrainPresetSettings();
        }

        // Узел стал единственным источником: старый fallback больше не нужен и не должен
        // расходиться со значениями формы.
        manifest.Terrain = null;
    }

    static string FreeTerrainLayerId(PresetManifest manifest)
    {
        var used = new HashSet<string>(manifest.Layers.Select(layer => layer.Id), StringComparer.Ordinal);
        string candidate = "layers";
        for (int i = 2; used.Contains(candidate); i++)
            candidate = "layers-" + i.ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    void ClearAll()
    {
        tags.Clear();
        GlobalBuildPool.Clear();
        Layers.Clear();
        scriptFiles.Clear();
        diagnostics.Clear();
        selectedLayer = null;
        selectedNode = null;
        selectedFile = null;
        ScriptText = "";
        ScriptStatus = "";
        CompileStatus = "Проверка не выполнялась.";
        NotifyHeader();
        OnPropertyChanged(nameof(HasLayers));
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(HasSelectedLayer));
        OnPropertyChanged(nameof(Nodes));
        OnPropertyChanged(nameof(LayerBuilds));
        OnPropertyChanged(nameof(HasDiagnostics));
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(DiagnosticsSummary));
        OnPropertyChanged(nameof(ShowDiagnostics));
        OnPropertyChanged(nameof(HasSelectedScript));
        OnPropertyChanged(nameof(CanEditScript));
        OnPropertyChanged(nameof(SelectedFileIsBuild));
        OnPropertyChanged(nameof(SelectedFileHint));
    }

    void NotifyHeader()
    {
        foreach (string property in new[]
                 {
                     nameof(CurrentEntry), nameof(Manifest), nameof(HasManifest), nameof(IsDraft),
                     nameof(IsBuiltIn), nameof(IsReadOnly), nameof(IsEditable), nameof(IsTerrain),
                     nameof(IsScripts), nameof(CanEditId), nameof(CanEditHeader), nameof(HeaderTitle),
                     nameof(SourceText), nameof(SchemaText), nameof(RuntimeText), nameof(ReadOnlyBanner),
                     nameof(HasReadOnlyBanner), nameof(Id), nameof(Name), nameof(Description),
                     nameof(Author), nameof(HasTags), nameof(Seed), nameof(DefaultLight),
                     nameof(OverwriteExisting), nameof(IsDirty),
                     nameof(DraftStatus), nameof(CanEditScript), nameof(CanAddStructure),
                     nameof(ShowLayers), nameof(HasTerrainError)
                 })
            OnPropertyChanged(property);
        NotifyTerrainFields();
    }

    void NotifyLayerCommands()
    {
        ((RelayCommand)RemoveLayerCommand).NotifyCanExecuteChanged();
        ((RelayCommand)DuplicateLayerCommand).NotifyCanExecuteChanged();
        ((RelayCommand)MoveLayerUpCommand).NotifyCanExecuteChanged();
        ((RelayCommand)MoveLayerDownCommand).NotifyCanExecuteChanged();
        ((RelayCommand)AddScriptNodeCommand).NotifyCanExecuteChanged();
        ((RelayCommand)AddBuildNodeCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)AddLayerBuildCommand).NotifyCanExecuteChanged();
    }

    void NotifyNodeCommands()
    {
        ((RelayCommand)RemoveNodeCommand).NotifyCanExecuteChanged();
        ((RelayCommand)DuplicateNodeCommand).NotifyCanExecuteChanged();
        ((RelayCommand)MoveNodeUpCommand).NotifyCanExecuteChanged();
        ((RelayCommand)MoveNodeDownCommand).NotifyCanExecuteChanged();
    }

    string? SetStatus(string text)
    {
        StatusText = text;
        return null;
    }
}
