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
    PresetLayerItem? selectedLayer;
    PresetNodeItem? selectedNode;
    PresetFileItem? selectedFile;
    TerrainPresetSettings? terrainCache;
    CancellationTokenSource? draftCts;
    bool isReadOnly;
    bool isDirty;
    bool isChecking;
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

        BackupOptions = new[]
        {
            new PresetBackupOption("Затронутые файлы", PresetBackupMode.Touched),
            new PresetBackupOption("Без бэкапа", PresetBackupMode.None)
        };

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
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => IsEditable);
        SaveAsCommand = new AsyncRelayCommand(SaveDraftAsAsync, () => IsDraft);
        DiscardDraftCommand = new RelayCommand(ReloadFromDisk, () => HasManifest);
        DeleteDraftCommand = new RelayCommand(DeleteDraft, () => IsDraft);
        DuplicateToUserCommand = new AsyncRelayCommand(DuplicateToUserAsync, () => IsBuiltIn && HasManifest);
        SelectTerrainModeCommand = new RelayCommand<GenerationMode?>(mode =>
        {
            if (mode is GenerationMode value)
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
    public bool IsBuiltIn => entry?.Source == PresetSource.BuiltIn;
    public bool IsReadOnly => isReadOnly;
    public bool IsEditable => manifest != null && !isReadOnly;
    public bool IsTerrain => manifest?.Runtime == PresetRuntime.Terrain;
    public bool IsScripts => manifest != null && !IsTerrain;
    public bool CanEditId => IsEditable && IsDraft;
    public bool CanEditHeader => IsEditable;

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
            if (entry?.IsBroken == true)
                return "Пресет повреждён: доступна только диагностика.";
            if (isReadOnly && IsBuiltIn)
                return "Встроенный пресет только для чтения. «Дублировать в пользовательские» создаст копию.";
            if (isReadOnly)
                return "Версия схемы новее поддерживаемой: обновите приложение. Пресет только для чтения.";
            return "";
        }
    }

    public bool HasReadOnlyBanner => ReadOnlyBanner.Length > 0;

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
            if (manifest == null || !IsEditable || string.Equals(manifest.Name, value, StringComparison.Ordinal))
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
            if (manifest == null || !IsEditable || string.Equals(manifest.Description, value, StringComparison.Ordinal))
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
            if (manifest == null || !IsEditable || string.Equals(manifest.Author, value, StringComparison.Ordinal))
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
        if (tag.Length == 0 || manifest == null || !IsEditable)
            return;
        if (tag.Length > 32)
            tag = tag[..32];
        if (manifest.Tags.Contains(tag, StringComparer.Ordinal))
            return;
        manifest.Tags.Add(tag);
        tags.Add(new PresetTagRow(tag, new RelayCommand(() => RemoveTag(tag))));
        NewTag = "";
        OnPropertyChanged(nameof(HasTags));
        OnManifestEdited();
    }

    void RemoveTag(string? tag)
    {
        if (manifest == null || !IsEditable || tag is null)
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
            if (manifest == null || !IsEditable || manifest.Seed == value)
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
            if (manifest == null || !IsEditable)
                return;
            int next = Math.Clamp(value, 0, 15);
            if (manifest.DefaultLight == next)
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
            if (manifest == null || !IsEditable || manifest.Run.Overwrite == value)
                return;
            manifest.Run.Overwrite = value;
            OnPropertyChanged();
            OnManifestEdited();
        }
    }

    public IReadOnlyList<PresetBackupOption> BackupOptions { get; }

    public PresetBackupOption? SelectedBackupOption
    {
        get => BackupOptions.FirstOrDefault(option => option.Mode == (manifest?.Run.Backup ?? PresetBackupMode.Touched));
        set
        {
            if (manifest == null || !IsEditable || value == null || manifest.Run.Backup == value.Mode)
                return;
            manifest.Run.Backup = value.Mode;
            OnPropertyChanged();
            OnManifestEdited();
        }
    }

    // ---------------------------------------------------------------- terrain-форма

    TerrainPresetSettings TerrainModel => terrainCache ??= manifest?.Terrain ?? new TerrainPresetSettings();

    void SetTerrain(Action<TerrainPresetSettings> change)
    {
        if (manifest == null || !IsEditable)
            return;
        TerrainPresetSettings terrain = manifest.Terrain ??= new TerrainPresetSettings();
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
        get => null;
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
        set => SetTerrain(terrain => terrain.BaseHeight = value);
    }

    public int TerrainAmplitude
    {
        get => TerrainModel.Amplitude;
        set => SetTerrain(terrain => terrain.Amplitude = value);
    }

    public decimal TerrainFrequency
    {
        get => (decimal)Math.Round(TerrainModel.Frequency, 6);
        set => SetTerrain(terrain => terrain.Frequency = (double)value);
    }

    public int TerrainFadeWidth
    {
        get => TerrainModel.FadeWidth;
        set => SetTerrain(terrain => terrain.FadeWidth = value);
    }

    public int TerrainFlatHeight
    {
        get => TerrainModel.FlatHeight;
        set => SetTerrain(terrain => terrain.FlatHeight = value);
    }

    public int TerrainWaterLevel
    {
        get => TerrainModel.WaterLevel;
        set => SetTerrain(terrain => terrain.WaterLevel = value);
    }

    public int TerrainRiverDepth
    {
        get => TerrainModel.RiverDepth;
        set => SetTerrain(terrain => terrain.RiverDepth = value);
    }

    public int TerrainSeed
    {
        get => TerrainModel.Seed;
        set => SetTerrain(terrain => terrain.Seed = value);
    }

    public int TerrainCoalPercent
    {
        get => TerrainModel.CoalPercent;
        set => SetTerrain(terrain => terrain.CoalPercent = value);
    }

    public int TerrainIronPercent
    {
        get => TerrainModel.IronPercent;
        set => SetTerrain(terrain => terrain.IronPercent = value);
    }

    public int TerrainGoldPercent
    {
        get => TerrainModel.GoldPercent;
        set => SetTerrain(terrain => terrain.GoldPercent = value);
    }

    public bool TerrainWaterfalls
    {
        get => TerrainModel.Waterfalls;
        set => SetTerrain(terrain => terrain.Waterfalls = value);
    }

    public int TerrainSunLevel
    {
        get => TerrainModel.SunLevel;
        set => SetTerrain(terrain => terrain.SunLevel = value);
    }

    void NotifyTerrainFields()
    {
        OnPropertyChanged(nameof(TerrainMode));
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
        if (manifest == null || !IsEditable)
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
        if (manifest == null || selectedLayer == null || !IsEditable)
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
        if (manifest == null || selectedLayer == null || !IsEditable)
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
        Nodes = source.Nodes.Select(CloneNode).ToList()
    };

    static PresetNode CloneNode(PresetNode source) => new()
    {
        Id = source.Id,
        Kind = source.Kind,
        Name = source.Name,
        Script = source.Script,
        Generator = source.Generator,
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

    void MoveLayer(int delta)
    {
        if (manifest == null || selectedLayer == null || !IsEditable)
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
        if (selectedLayer == null || !IsEditable)
            return;
        var node = new PresetNode
        {
            Id = FreeNodeId(selectedLayer.Model, "node"),
            Kind = PresetNodeKind.Script,
            Name = "Новый скрипт",
            Script = ScriptPaths.FirstOrDefault(),
            Generator = null
        };
        selectedLayer.Model.Nodes.Add(node);
        selectedLayer.Reload();
        SelectedNode = selectedLayer.Nodes.LastOrDefault();
        OnManifestEdited();
    }

    void AddBuildNode()
    {
        if (selectedLayer == null || !IsEditable)
            return;
        var node = new PresetNode
        {
            Id = FreeNodeId(selectedLayer.Model, "build"),
            Kind = PresetNodeKind.Build,
            Name = "Новая постройка",
            Build = BuildPaths.FirstOrDefault(),
            Placement = new BuildPlacement()
        };
        selectedLayer.Model.Nodes.Add(node);
        selectedLayer.Reload();
        SelectedNode = selectedLayer.Nodes.LastOrDefault();
        OnManifestEdited();
    }

    void RemoveNode()
    {
        if (selectedLayer == null || selectedNode == null || !IsEditable)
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
        if (selectedLayer == null || selectedNode == null || !IsEditable)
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
        if (selectedLayer == null || selectedNode == null || !IsEditable)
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
        Layers.Clear();
        foreach (PresetLayer layer in manifest?.Layers ?? new List<PresetLayer>())
            Layers.Add(new PresetLayerItem(this, layer));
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
        string? relative = await PickBuildAsync();
        if (relative == null || manifest == null)
            return;
        if (!manifest.BuildPool.Contains(relative, StringComparer.Ordinal))
            manifest.BuildPool.Add(relative);
        GlobalBuildPool.Add(new PresetBuildPoolRow(relative,
            new RelayCommand(() => RemoveGlobalBuild(relative))));
        OnManifestEdited();
    }

    void RemoveGlobalBuild(string? relative)
    {
        if (manifest == null || !IsEditable || relative == null)
            return;
        manifest.BuildPool.Remove(relative);
        if (GlobalBuildPool.FirstOrDefault(row => row.RelativePath == relative) is { } row)
            GlobalBuildPool.Remove(row);
        OnManifestEdited();
    }

    async Task AddLayerBuildAsync()
    {
        if (selectedLayer == null)
            return;
        string? relative = await PickBuildAsync();
        if (relative == null)
            return;
        if (!selectedLayer.Model.Builds.Contains(relative, StringComparer.Ordinal))
        {
            selectedLayer.Model.Builds.Add(relative);
            selectedLayer.Builds.Add(new PresetBuildPoolRow(relative,
                new RelayCommand(() => RemoveLayerBuild(relative))));
            OnManifestEdited();
        }
    }

    void RemoveLayerBuild(string? relative)
    {
        if (selectedLayer == null || !IsEditable || relative == null)
            return;
        selectedLayer.Model.Builds.Remove(relative);
        if (selectedLayer.Builds.FirstOrDefault(row => row.RelativePath == relative) is { } row)
            selectedLayer.Builds.Remove(row);
        OnManifestEdited();
    }

    /// <summary>Импорт .bsbuild прямо в выбранный узел постройки.</summary>
    async Task ImportBuildAsync()
    {
        string? relative = await PickBuildAsync();
        if (relative == null || selectedNode == null)
            return;
        selectedNode.SelectedBuild = relative;
    }

    /// <summary>Выбирает .bsbuild и кладёт его в builds/ пресета, возвращая относительный путь.</summary>
    async Task<string?> PickBuildAsync()
    {        string? source = await dialogs.PickBuildFileAsync(CancellationToken.None);
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            return null;
        string? relative = CopyBuildIntoPreset(source, out string? error);
        if (relative == null)
            StatusText = "Постройка не добавлена: " + error;
        return relative;
    }

    string? CopyBuildIntoPreset(string source, out string? error)
    {
        error = null;
        string name = Path.GetFileName(source);
        if (!name.EndsWith(".bsbuild", StringComparison.OrdinalIgnoreCase))
            name += ".bsbuild";
        if (!PresetPaths.TryResolveInside(Path.Combine(rootSafe, "builds"), name, out string target, out error))
            return null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
            string relative = Path.GetRelativePath(rootSafe, target).Replace('\\', '/');
            RebuildFiles(relative);
            return relative;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return null;
        }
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
        string name = SanitizeId(NewScriptName, "скрипт");
        string relative = "scripts/" + name + ".cubic";
        if (File.Exists(Path.Combine(root, relative)))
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
        string? source = await dialogs.PickCubicFileAsync(CancellationToken.None);
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            return;
        string text;
        try
        {
            text = File.ReadAllText(source);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ScriptStatus = "Файл не прочитан: " + exception.Message;
            return;
        }

        string name = Path.GetFileName(source);
        if (!name.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
            name += ".cubic";
        string relative = "scripts/" + name;
        if (!services.PresetService.WriteScript(root, relative, text, out IReadOnlyList<PresetDiagnostic> written))
        {
            LoadDiagnostics(written);
            return;
        }

        RebuildFiles(relative);
        await CheckAsync();
    }

    void RebuildFiles(string? selectRelative = null)
    {
        string? selected = selectRelative ?? selectedFile?.RelativePath;
        scriptFiles.Clear();
        if (manifest != null && Directory.Exists(root))
        {
            foreach (string file in PresetPaths.EnumerateFiles(root))
            {
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Equals(PresetJson.FileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                bool isCubic = relative.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase);
                bool isBuild = relative.EndsWith(".bsbuild", StringComparison.OrdinalIgnoreCase);
                if (!isCubic && !isBuild)
                    continue;
                scriptFiles.Add(new PresetFileItem(relative, UsedByNodes(relative)));
            }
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
        if (entry != null)
            all.AddRange(entry.Diagnostics);

        try
        {
            if (manifest.Runtime == PresetRuntime.Terrain)
            {
                all.AddRange(PresetValidator.Validate(manifest, root));
                if (manifest.Terrain != null)
                {
                    GenerationRequest request = manifest.Terrain.ToRequest(
                        new ChunkSpan(0, 0, 0, 0, 0, 0), manifest.Terrain.Seed, manifest.Terrain.SunLevel);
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
        private set => SetProperty(ref draftStatus, value);
    }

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
            ScheduleDraftSave();
        else
            IsDirty = true;
        ((AsyncRelayCommand)SaveCommand).NotifyCanExecuteChanged();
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
            PresetEntry draft = services.PresetWorkspace.SaveDraft(manifest);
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
        if (manifest == null || !IsEditable)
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
        string id = SanitizeId(Id, "preset");
        string name = string.IsNullOrWhiteSpace(Name) ? "Свой пресет" : Name.Trim();
        bool overwrite = false;
        string target = Path.Combine(services.PresetPaths.UserRoot, id);
        if (Directory.Exists(target))
        {
            overwrite = await dialogs.ConfirmAsync(
                "Сохранить пресет",
                "Пресет «" + id + "» уже существует. Перезаписать его (старый уйдёт в .trash)?",
                CancellationToken.None, "Перезаписать", danger: true);
            if (!overwrite)
                return;
        }

        PresetEntry? promoted = services.PresetWorkspace.PromoteDraft(manifest, id, name, overwrite,
            out IReadOnlyList<PresetDiagnostic> promote);
        LoadDiagnostics(promote);
        if (promoted == null)
        {
            StatusText = "Черновик не сохранён как пресет.";
            return;
        }

        StatusText = "Черновик сохранён как пресет: " + id;
        DraftStatus = "";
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
        services.PresetService.ClearDraft();
        DraftStatus = "";
        entry = null;
        manifest = null;
        root = "";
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
            isReadOnly = false;
            ClearAll();
            return;
        }

        PresetLoadResult loaded;
        try
        {
            loaded = IsDraft && services.PresetService.LoadDraft() is { } draft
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
        if (manifest != null)
            NormalizeManifest(manifest);
        isReadOnly = loaded.ReadOnly || entry?.IsBroken == true || entry?.Source == PresetSource.BuiltIn
                     || manifest == null;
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
            GlobalBuildPool.Add(new PresetBuildPoolRow(build,
                new RelayCommand(() => RemoveGlobalBuild(build))));

        RebuildLayers();
        RebuildFiles();
        var messages = new List<PresetDiagnostic>();
        if (entry != null)
            messages.AddRange(entry.Diagnostics);
        messages.AddRange(loaded.Diagnostics);
        LoadDiagnostics(messages);

        NotifyHeader();
        CheckAsync();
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
            if (layer.Nodes is null)
                layer.Nodes = new List<PresetNode>();
            foreach (PresetNode node in layer.Nodes)
            {
                if (node.Parameters is null)
                    node.Parameters = new Dictionary<string, object?>();
            }
        }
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
                     nameof(OverwriteExisting), nameof(SelectedBackupOption), nameof(IsDirty),
                     nameof(DraftStatus), nameof(CanEditScript)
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
