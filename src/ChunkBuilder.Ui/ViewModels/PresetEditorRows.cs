using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Слой пресета в редакторе: имя, включение, порядок узлов и пул построек.
/// Модель пресета остаётся единственным источником данных; строка только показывает и меняет её.
/// </summary>
public sealed class PresetLayerItem : ObservableObject
{
    readonly PresetEditorViewModel editor;

    public PresetLayerItem(PresetEditorViewModel editor, PresetLayer model)
    {
        this.editor = editor;
        Model = model ?? throw new ArgumentNullException(nameof(model));
        RemoveCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = this;
            editor.RemoveLayerCommand.Execute(null);
        });
        DuplicateCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = this;
            editor.DuplicateLayerCommand.Execute(null);
        });
        MoveUpCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = this;
            editor.MoveLayerUpCommand.Execute(null);
        });
        MoveDownCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = this;
            editor.MoveLayerDownCommand.Execute(null);
        });
        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        AddScriptCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = this;
            editor.AddScriptNodeCommand.Execute(null);
        });
        AddBuildCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = this;
            editor.AddLayerBuildCommand.Execute(null);
        });
        Reload();
    }

    public ICommand RemoveCommand { get; }
    public ICommand DuplicateCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public ICommand ToggleExpandCommand { get; }
    public ICommand AddScriptCommand { get; }
    public ICommand AddBuildCommand { get; }

    public PresetLayer Model { get; }
    public PresetEditorViewModel Editor => editor;

    public ObservableCollection<PresetNodeItem> Nodes { get; } = new();
    public ObservableCollection<PresetBuildPoolRow> Builds { get; } = new();

    public string Name
    {
        get => Model.Name;
        set
        {
            if (string.Equals(Model.Name, value, StringComparison.Ordinal))
                return;
            if (!editor.EnsureWritable())
                return;
            Model.Name = value ?? "";
            OnPropertyChanged();
            editor.OnManifestEdited();
        }
    }

    public bool Enabled
    {
        get => Model.Enabled;
        set
        {
            if (Model.Enabled == value)
                return;
            if (!editor.EnsureWritable())
                return;
            Model.Enabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NodeCountText));
            editor.OnManifestEdited();
        }
    }

    bool isExpanded;

    /// <summary>Аккордеон: слой раскрыт по «Настроить» или двойному клику.</summary>
    public bool IsExpanded
    {
        get => isExpanded;
        set => SetProperty(ref isExpanded, value);
    }

    public bool IsEditable => editor.IsEditable;
    public bool IsTerrainLayer => editor.IsTerrain;
    public bool CanEditStructure => editor.IsScripts;
    public bool CanAddNodes => editor.IsEditable && editor.IsScripts;

    public string Id => Model.Id;
    public bool HasNodes => Nodes.Count > 0;
    public bool HasBuilds => Builds.Count > 0;
    public string NodeCountText => "Узлов: "
        + Nodes.Count(node => !node.IsBuild).ToString(CultureInfo.InvariantCulture)
        + (Enabled ? "" : " · выключен");

    public void Reload()
    {
        var expanded = new HashSet<string>(
            Nodes.Where(node => node.IsExpanded).Select(node => node.Model.Id), StringComparer.Ordinal);
        Nodes.Clear();
        foreach (PresetNode node in Model.Nodes)
        {
            var item = new PresetNodeItem(editor, this, node);
            item.IsExpanded = expanded.Contains(node.Id);
            Nodes.Add(item);
        }

        Builds.Clear();
        foreach (string build in Model.Builds)
            Builds.Add(CreateBuildRow(build));
        OnPropertyChanged(nameof(HasNodes));
        OnPropertyChanged(nameof(HasBuilds));
        OnPropertyChanged(nameof(NodeCountText));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Enabled));
    }

    public PresetBuildPoolRow CreateBuildRow(string relative)
    {
        string captured = relative;
        return new PresetBuildPoolRow(captured,
            new RelayCommand(() =>
            {
                editor.SelectedLayer = this;
                editor.RemoveLayerBuildCommand.Execute(captured);
            }),
            isEnabled: !Model.DisabledBuilds.Contains(captured, StringComparer.Ordinal),
            setEnabled: value =>
            {
                if (!editor.EnsureWritable())
                    return false;
                if (value)
                    Model.DisabledBuilds.Remove(captured);
                else if (!Model.DisabledBuilds.Contains(captured, StringComparer.Ordinal))
                    Model.DisabledBuilds.Add(captured);
                editor.OnManifestEdited();
                return true;
            },
            preview: editor.CreateBuildPreview(() => captured));
    }

    public void NotifyNodesChanged()
    {
        OnPropertyChanged(nameof(HasNodes));
        OnPropertyChanged(nameof(NodeCountText));
    }

    public void NotifyBuildsChanged()
    {
        OnPropertyChanged(nameof(HasBuilds));
    }
}

/// <summary>Один узел слоя: script с параметрами или build с размещением.</summary>
public sealed class PresetNodeItem : ObservableObject
{
    readonly PresetEditorViewModel editor;
    readonly PresetLayerItem layer;
    readonly BuildPlacement placementFallback = new();

    public PresetNodeItem(PresetEditorViewModel editor, PresetLayerItem layer, PresetNode model)
    {
        this.editor = editor;
        this.layer = layer;
        Model = model ?? throw new ArgumentNullException(nameof(model));
        RemoveCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = layer;
            editor.SelectedNode = this;
            editor.RemoveNodeCommand.Execute(null);
        });
        DuplicateCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = layer;
            editor.SelectedNode = this;
            editor.DuplicateNodeCommand.Execute(null);
        });
        MoveUpCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = layer;
            editor.SelectedNode = this;
            editor.MoveNodeUpCommand.Execute(null);
        });
        MoveDownCommand = new RelayCommand(() =>
        {
            editor.SelectedLayer = layer;
            editor.SelectedNode = this;
            editor.MoveNodeDownCommand.Execute(null);
        });
        SetRandomCommand = new RelayCommand(() =>
        {
            if (Placement.Mode == BuildPlacementMode.Random)
                OnPropertyChanged(nameof(IsRandomPlacement));
            else
                PlacementMode = BuildPlacementMode.Random;
        });
        SetFixedCommand = new RelayCommand(() =>
        {
            if (Placement.Mode == BuildPlacementMode.Fixed)
                OnPropertyChanged(nameof(IsFixedPlacement));
            else
                PlacementMode = BuildPlacementMode.Fixed;
        });
        SetSurfaceAnchorCommand = new RelayCommand(() =>
        {
            if (Placement.Anchor == BuildAnchor.Surface)
                OnPropertyChanged(nameof(Anchor));
            else
                Anchor = BuildAnchor.Surface;
        });
        SetOriginAnchorCommand = new RelayCommand(() =>
        {
            if (Placement.Anchor == BuildAnchor.Origin)
                OnPropertyChanged(nameof(Anchor));
            else
                Anchor = BuildAnchor.Origin;
        });
        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        TogglePreviewCommand = new RelayCommand(() =>
        {
            IsPreviewExpanded = !IsPreviewExpanded;
            if (IsPreviewExpanded)
                _ = Preview?.RunNowAsync();
        });
        ImportBuildCommand = new AsyncRelayCommand(() => editor.ImportBuildIntoNodeAsync(this),
            () => IsBuild);
        ImportScriptCommand = new AsyncRelayCommand(() => editor.ImportScriptIntoNodeAsync(this),
            () => IsScript);
        RebuildParameters();
    }

    public ICommand RemoveCommand { get; }
    public ICommand DuplicateCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public ICommand SetRandomCommand { get; }
    public ICommand SetFixedCommand { get; }
    public ICommand SetSurfaceAnchorCommand { get; }
    public ICommand SetOriginAnchorCommand { get; }
    public ICommand ToggleExpandCommand { get; }
    public ICommand TogglePreviewCommand { get; }
    public ICommand ImportBuildCommand { get; }
    public ICommand ImportScriptCommand { get; }

    public PresetNode Model { get; }
    public PresetLayerItem Layer => layer;
    public PresetEditorViewModel Editor => editor;

    public bool IsScript => Model.Kind == PresetNodeKind.Script;
    public bool IsBuild => Model.Kind == PresetNodeKind.Build;
    public bool IsTerrain => Model.Kind == PresetNodeKind.Terrain;
    public string KindText => IsScript ? "скрипт" : IsBuild ? "постройка" : "встроенный генератор";
    public bool CanEditStructure => editor.IsScripts;
    public bool CanRemove => editor.IsEditable && !IsTerrain;

    public bool Enabled
    {
        get => Model.Enabled;
        set
        {
            if (Model.Enabled == value)
                return;
            if (!editor.EnsureWritable())
                return;
            Model.Enabled = value;
            OnPropertyChanged();
            layer.NotifyNodesChanged();
            editor.OnManifestEdited();
        }
    }

    bool isExpanded;

    /// <summary>Аккордеон: форма настроек узла раскрыта.</summary>
    public bool IsExpanded
    {
        get => isExpanded;
        set => SetProperty(ref isExpanded, value);
    }

    bool isPreviewExpanded;

    /// <summary>Предпросмотр .bsbuild раскрыт по кнопке/двойному клику.</summary>
    public bool IsPreviewExpanded
    {
        get => isPreviewExpanded;
        set => SetProperty(ref isPreviewExpanded, value);
    }

    PresetBuildPreviewViewModel? buildPreview;

    /// <summary>Предпросмотр постройки: только для узлов-построек.</summary>
    public PresetBuildPreviewViewModel? Preview => IsBuild
        ? buildPreview ??= editor.CreateBuildPreview(() => Model.Build)
        : null;

    public string Name
    {
        get => Model.Name;
        set
        {
            if (string.Equals(Model.Name, value, StringComparison.Ordinal))
                return;
            if (!editor.EnsureWritable())
                return;
            Model.Name = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
            editor.OnManifestEdited();
        }
    }

    public string Id
    {
        get => Model.Id;
        set
        {
            if (string.Equals(Model.Id, value, StringComparison.Ordinal))
                return;
            if (!editor.EnsureWritable())
                return;
            Model.Id = value ?? "";
            editor.NotifyIdChanged("узла");
            OnPropertyChanged();
            editor.OnManifestEdited();
        }
    }

    public string Summary => IsScript
        ? (Model.Script ?? "—") + (string.IsNullOrWhiteSpace(Model.Generator) ? "" : "::" + Model.Generator)
        : IsTerrain
            ? "Параметры встроенного генератора"
            : (Model.Build ?? "—") + " · " + PlacementSummary;

    public IReadOnlyList<string> ScriptOptions => editor.ScriptPaths;
    public IReadOnlyList<string> BuildOptions => editor.BuildPaths;

    /// <summary>Список файлов пресета изменился: обновить ComboBox-ы узла.</summary>
    public void NotifyFileOptions()
    {
        OnPropertyChanged(nameof(ScriptOptions));
        OnPropertyChanged(nameof(BuildOptions));
    }

    public string? SelectedScript
    {
        get => Model.Script;
        set
        {
            if (string.Equals(Model.Script, value, StringComparison.Ordinal))
                return;
            if (!editor.EnsureWritable())
                return;
            Model.Script = value;
            Model.Generator = null;
            OnPropertyChanged();
            RefreshGenerators(selectFirst: true);
            RebuildParameters();
            OnPropertyChanged(nameof(Summary));
            editor.OnManifestEdited();
        }
    }

    public ObservableCollection<string> Generators { get; } = new();

    public string? SelectedGenerator
    {
        get => Model.Generator;
        set
        {
            if (string.Equals(Model.Generator, value, StringComparison.Ordinal))
                return;
            if (!editor.EnsureWritable())
                return;
            Model.Generator = value;
            OnPropertyChanged();
            RebuildParameters();
            OnPropertyChanged(nameof(Summary));
            editor.OnManifestEdited();
        }
    }

    public ObservableCollection<PresetParameterItem> Parameters { get; } = new();
    public bool HasParameters => Parameters.Count > 0;

    public string? SelectedBuild
    {
        get => Model.Build;
        set
        {
            if (string.Equals(Model.Build, value, StringComparison.Ordinal))
                return;
            if (!editor.EnsureWritable())
                return;
            Model.Build = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
            editor.OnManifestEdited();
            if (IsPreviewExpanded)
                _ = Preview?.RunNowAsync();
        }
    }

    // ---------------------------------------------------------------- placement

    /// <summary>
    /// Размещение есть только у узла-постройки. Геттер не создаёт объект в модели:
    /// привязки скрытых секций не должны добавлять placement скрипту или terrain-узлу.
    /// </summary>
    public BuildPlacement Placement => Model.Placement ?? placementFallback;

    BuildPlacement EnsurePlacement()
    {
        Model.Placement ??= new BuildPlacement();
        return Model.Placement;
    }

    public BuildPlacementMode PlacementMode
    {
        get => Placement.Mode;
        set
        {
            if (Placement.Mode == value)
                return;
            if (!editor.EnsureWritable())
                return;
            EnsurePlacement().Mode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsRandomPlacement));
            OnPropertyChanged(nameof(IsFixedPlacement));
            OnPropertyChanged(nameof(PlacementSummary));
            editor.OnManifestEdited();
        }
    }

    public bool IsRandomPlacement => Placement.Mode == BuildPlacementMode.Random;
    public bool IsFixedPlacement => !IsRandomPlacement;

    public int ChancePercent
    {
        get => Placement.ChancePercent;
        set
        {
            int next = Math.Clamp(value, 0, 100);
            if (Placement.ChancePercent == next)
                return;
            if (!editor.EnsureWritable())
                return;
            EnsurePlacement().ChancePercent = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlacementSummary));
            editor.OnManifestEdited();
        }
    }

    public BuildAnchor Anchor
    {
        get => Placement.Anchor;
        set
        {
            if (Placement.Anchor == value)
                return;
            if (!editor.EnsureWritable())
                return;
            EnsurePlacement().Anchor = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlacementSummary));
            editor.OnManifestEdited();
        }
    }

    public int OffsetX
    {
        get => OffsetAt(0);
        set => SetOffset(0, value);
    }

    public int OffsetY
    {
        get => OffsetAt(1);
        set => SetOffset(1, value);
    }

    public int OffsetZ
    {
        get => OffsetAt(2);
        set => SetOffset(2, value);
    }

    public int MinY
    {
        get => Placement.MinY;
        set
        {
            if (Placement.MinY == value) return;

            if (!editor.EnsureWritable()) return;
            EnsurePlacement().MinY = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlacementSummary));
            editor.OnManifestEdited();
        }
    }

    public int MaxY
    {
        get => Placement.MaxY;
        set
        {
            if (Placement.MaxY == value) return;

            if (!editor.EnsureWritable()) return;
            EnsurePlacement().MaxY = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlacementSummary));
            editor.OnManifestEdited();
        }
    }

    public int Radius
    {
        get => Placement.Radius;
        set
        {
            int next = Math.Clamp(value, 0, 8);
            if (Placement.Radius == next) return;
            if (!editor.EnsureWritable())
                return;
            EnsurePlacement().Radius = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlacementSummary));
            editor.OnManifestEdited();
        }
    }

    public string PlacementSummary => Placement.Mode == BuildPlacementMode.Random
        ? "случайно " + Placement.ChancePercent.ToString(CultureInfo.InvariantCulture) + "% · "
          + (Placement.Anchor == BuildAnchor.Surface ? "поверхность" : "от начала чанка")
        : "фиксировано · " + (Placement.Anchor == BuildAnchor.Surface ? "поверхность" : "от начала чанка");

    int OffsetAt(int index)
    {
        int[]? offset = Model.Placement?.Offset;
        if (offset != null && index < offset.Length)
            return offset[index];
        return index == 1 ? 0 : 16;
    }

    void SetOffset(int index, int value)
    {
        if (OffsetAt(index) == value)
            return;
        if (!editor.EnsureWritable())
            return;
        BuildPlacement placement = EnsurePlacement();
        int[] offset = placement.Offset ??= new[] { 16, 0, 16 };
        if (offset.Length != 3)
        {
            offset = new[] { 16, 0, 16 };
            placement.Offset = offset;
        }
        offset[index] = value;
        OnPropertyChanged(index switch { 0 => nameof(OffsetX), 1 => nameof(OffsetY), _ => nameof(OffsetZ) });
        OnPropertyChanged(nameof(PlacementSummary));
        editor.OnManifestEdited();
    }

    // ---------------------------------------------------------------- parameters

    /// <summary>Список генераторов выбранного файла; при одном генераторе он выбирается сам.</summary>
    public void RefreshGenerators(bool selectFirst)
    {
        Generators.Clear();
        foreach (GeneratorDescriptor descriptor in editor.DescriptorsForScript(Model.Script))
            Generators.Add(descriptor.Name);
        OnPropertyChanged(nameof(HasGenerators));

        if (selectFirst && Generators.Count == 1 && string.IsNullOrWhiteSpace(Model.Generator))
        {
            Model.Generator = Generators[0];
            OnPropertyChanged(nameof(SelectedGenerator));
        }
    }

    public bool HasGenerators => Generators.Count > 0;

    public void RebuildParameters()
    {
        Parameters.Clear();
        GeneratorDescriptor? descriptor = editor.FindGeneratorDescriptor(Model.Script, Model.Generator);
        if (descriptor is not null)
        {
            foreach (ParameterDescriptor parameter in descriptor.Parameters)
            {
                object? value = Model.Parameters.TryGetValue(parameter.Name, out object? overridden)
                    ? overridden
                    : parameter.Default;
                Parameters.Add(new PresetParameterItem(Model, parameter.Name, parameter.Type,
                    parameter.Default, value, Changed, editor));
            }
        }
        else
        {
            foreach (KeyValuePair<string, object?> pair in Model.Parameters
                         .OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                Parameters.Add(new PresetParameterItem(Model, pair.Key, GuessType(pair.Value),
                    null, pair.Value, Changed, editor));
            }
        }

        OnPropertyChanged(nameof(HasParameters));
        RefreshGenerators(selectFirst: false);
    }

    void Changed() => editor.OnManifestEdited();

    static string GuessType(object? value) => value switch
    {
        bool => "булево",
        long or int or double or float or decimal => "число",
        string => "строка",
        IReadOnlyList<object?> => "список",
        IReadOnlyDictionary<string, object?> => "словарь",
        _ => "ничто"
    };
}

/// <summary>Параметр узла: форма по типу дескриптора; сложные значения редактируются JSON-ом.</summary>
public sealed class PresetParameterItem : ObservableObject
{
    readonly PresetNode node;
    readonly PresetEditorViewModel editor;
    readonly Action changed;
    readonly string type;
    object? current;

    decimal? numberValue;
    bool boolValue;
    string textValue = "";
    string jsonText = "";
    string jsonStatus = "";

    public PresetParameterItem(PresetNode node, string name, string type, object? defaultValue,
        object? currentValue, Action changed, PresetEditorViewModel editor)
    {
        this.node = node;
        this.changed = changed;
        this.type = type ?? "";
        this.editor = editor;
        Name = name;
        DefaultValue = defaultValue;
        current = currentValue;

        if (IsNumber)
            numberValue = ToDecimal(currentValue);
        else if (IsBool)
            boolValue = currentValue is true;
        else if (IsString)
            textValue = currentValue as string ?? "";
        else
            jsonText = ToJson(currentValue);
    }

    public string Name { get; }
    public object? DefaultValue { get; }

    public string TypeLabel => type switch
    {
        "число" or "number" => "число",
        "строка" or "string" => "строка",
        "булево" or "bool" => "логический",
        "список" or "list" => "список",
        "словарь" or "dict" => "словарь",
        "ничто" => "ничто",
        _ => type
    };

    public string DefaultText => DefaultValue is null ? "" : FormatLiteral(DefaultValue);

    public bool IsNumber => type is "число" or "number";
    public bool IsBool => type is "булево" or "bool";
    public bool IsString => type is "строка" or "string";
    public bool IsComplex => !IsNumber && !IsBool && !IsString;
    public bool IsEditable => editor.IsEditable;

    public decimal? NumberValue
    {
        get => numberValue;
        set
        {
            if (numberValue == value || value is null)
                return;
            if (!editor.EnsureWritable())
                return;
            if (!SetProperty(ref numberValue, value))
                return;
            decimal number = value.Value;
            object literal = current switch
            {
                long => number == decimal.Truncate(number) ? (long)number : (double)number,
                int => number == decimal.Truncate(number) ? (int)number : (double)number,
                double => (double)number,
                _ => number == decimal.Truncate(number) ? (long)number : (double)number
            };
            SetValue(literal);
        }
    }

    public bool BoolValue
    {
        get => boolValue;
        set
        {
            if (boolValue == value)
                return;
            if (editor.EnsureWritable() && SetProperty(ref boolValue, value))
                SetValue(value);
        }
    }

    public string TextValue
    {
        get => textValue;
        set
        {
            string next = value ?? "";
            if (string.Equals(textValue, next, StringComparison.Ordinal))
                return;
            if (editor.EnsureWritable() && SetProperty(ref textValue, next))
                SetValue(next);
        }
    }

    public string JsonText
    {
        get => jsonText;
        set => SetProperty(ref jsonText, value ?? "");
    }

    public string JsonStatus
    {
        get => jsonStatus;
        private set => SetProperty(ref jsonStatus, value);
    }

    public ICommand ApplyJsonCommand => new RelayCommand(ApplyJson);

    void ApplyJson()
    {
        try
        {
            object? parsed = JsonSerializer.Deserialize<object?>(jsonText, PresetJson.ReadOptions);
            if (!editor.EnsureWritable())
                return;
            JsonStatus = "Значение принято.";
            SetValue(parsed);
        }
        catch (JsonException exception)
        {
            JsonStatus = "Ошибка JSON: " + exception.Message;
        }
    }

    void SetValue(object? value)
    {
        current = value;
        node.Parameters[Name] = value;
        changed();
    }

    static decimal? ToDecimal(object? value) => value switch
    {
        long number => number,
        int number => number,
        double number => (decimal)number,
        float number => (decimal)number,
        decimal number => number,
        _ => null
    };

    static string ToJson(object? value)
        => value is null ? "null" : JsonSerializer.Serialize(value, PresetJson.WriteOptions);

    static string FormatLiteral(object? value) => value switch
    {
        null => "ничто",
        bool flag => flag ? "истина" : "ложь",
        string text => "\"" + text + "\"",
        IReadOnlyDictionary<string, object?> dictionary =>
            "{" + string.Join(", ", dictionary.Select(pair => pair.Key + ": " + FormatLiteral(pair.Value))) + "}",
        IReadOnlyList<object?> list => "[" + string.Join(", ", list.Select(FormatLiteral)) + "]",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };
}
