using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using ChunkBuilder.Models;
using ChunkBuilder.Services;
using CommunityToolkit.Mvvm.Input;

namespace ChunkBuilder.ViewModels;

/// <summary>
/// Состояние главного экрана: путь мира, диапазон чанков, блок и превью.
/// Никакой работы с файлами мира здесь нет — только подготовка строк и DTO.
/// </summary>
public sealed class WorldPickerViewModel : ViewModelBase
{
    private readonly IWorldService worldService;
    private string worldPath = string.Empty;
    private string worldStatus = "Папка мира не выбрана. Автопоиск отключён — укажите путь вручную.";
    private string blockQuery = string.Empty;
    private BlockEntry selectedBlock;
    private decimal dataValue;
    private AirLight selectedLight;
    private int fromX, fromY, fromZ, toX, toY, toZ;
    private bool toIsEmpty = true;
    private string previewText = string.Empty;
    private OperationKind selectedOperation = OperationKind.Fill;
    private string exportFileName = "chunks.bsbuild";
    private bool includeData = true;
    private string targetWorldPath = string.Empty;

    /// <summary>Блоки из выпадающего списка прототипа (в порядке макета).</summary>
    private static readonly ushort[] DesignBlockIds =
    {
        1, 8, 4, 3, 7, 5, 6, 20, 9, 21, 14, 15, 16, 13, 17, 10, 22, 72, 150, 29, 73, 18, 11, 74
    };

    public WorldPickerViewModel(IWorldService worldService)
    {
        this.worldService = worldService;

        Blocks = BlockCatalogUi.All
            .OrderBy(b => b.Label, StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true))
            .ThenBy(b => b.Id)
            .ToList();
        DesignBlocks = DesignBlockIds.Select(id => Blocks.First(b => b.Id == id)).ToList();
        Lights = AirLights.All.ToList();
        selectedBlock = DesignBlocks.First(b => b.Id == 8); // Камень — как в макете.
        selectedLight = Lights.First();

        ApplyPresetCommand = new RelayCommand<string>(ApplyPreset);
        RunOperationCommand = new RelayCommand<OperationKind>(kind => OperationRequested?.Invoke(kind));
        SelectOperationCommand = new RelayCommand<OperationKind?>(kind =>
        {
            if (kind is OperationKind value) SelectedOperation = value;
        });
        StartOperationCommand = new RelayCommand<OperationKind?>(kind =>
            OperationStartRequested?.Invoke(kind ?? SelectedOperation));
        EditContainerCommand = new RelayCommand<ContainerEntry?>(entry =>
        {
            if (entry is not null) ContainerEditRequested?.Invoke(entry);
        });
        OpenWorldPickerCommand = new RelayCommand(() => WorldPickerRequested?.Invoke());
        SelectLightModeCommand = new RelayCommand<AirLightMode?>(mode =>
        {
            if (mode is not AirLightMode value) return;
            int data = value switch
            {
                AirLightMode.Keep => 0,
                AirLightMode.Recalculate => 1,
                _ => 2
            };
            SelectedLight = Lights.First(l => l.Data == data);
        });
        PickTargetWorldCommand = new RelayCommand(() => TargetWorldPickRequested?.Invoke());

        Containers.Add(new ContainerEntry
        {
            Kind = "chest", Position = "(12, 64, -3)", Summary = "3 предмета",
            Items = new List<ChestItem>
            {
                new() { BlockName = "planks", Count = 64, Data = 0 },
                new() { BlockName = "iron", Count = 12, Data = 0 },
                new() { BlockName = "torch", Count = 32, Data = 0 }
            }
        });
        Containers.Add(new ContainerEntry
        {
            Kind = "chest", Position = "(45, 65, 10)", Summary = "2 предмета",
            Items = new List<ChestItem>
            {
                new() { BlockName = "diamond", Count = 3, Data = 0 },
                new() { BlockName = "bread", Count = 18, Data = 0 }
            }
        });
        Containers.Add(new ContainerEntry
        {
            Kind = "sign", Position = "(13, 66, -2)", Summary = "4 строки",
            Lines = new List<string> { "Добро пожаловать", "в лесной мир", "не вырезать!", "— лесничий" }
        });
        Containers.Add(new ContainerEntry
        {
            Kind = "sign", Position = "(48, 66, 12)", Summary = "4 строки",
            Lines = new List<string> { "Склад", "слева — руда", "справа — доски", string.Empty }
        });

        Refresh();
    }

    public event Action<OperationKind>? OperationRequested;
    public event Action<OperationKind>? OperationStartRequested;
    public event Action<ContainerEntry>? ContainerEditRequested;
    public event Action? WorldPickerRequested;
    public event Action? TargetWorldPickRequested;

    public IReadOnlyList<BlockEntry> Blocks { get; }
    public IReadOnlyList<BlockEntry> DesignBlocks { get; }
    public IReadOnlyList<AirLight> Lights { get; }
    public ObservableCollection<RecentWorld> QuickWorlds { get; } = new();

    public ObservableCollection<ContainerEntry> Containers { get; } = new();

    public ICommand ApplyPresetCommand { get; }
    public ICommand RunOperationCommand { get; }
    public ICommand SelectOperationCommand { get; }
    public ICommand StartOperationCommand { get; }
    public ICommand EditContainerCommand { get; }
    public ICommand OpenWorldPickerCommand { get; }
    public ICommand SelectLightModeCommand { get; }
    public ICommand PickTargetWorldCommand { get; }

    public string WorldPath
    {
        get => worldPath;
        set
        {
            if (SetProperty(ref worldPath, value.Trim().Trim('"')))
            {
                OnPropertyChanged(nameof(HasWorld));
                Refresh();
            }
        }
    }

    public string WorldStatus
    {
        get => worldStatus;
        private set => SetProperty(ref worldStatus, value);
    }

    public bool HasWorld => worldPath.Length > 0;

    public string ChunkCountText => "чанков: " + CurrentSpan.Count;

    public string PreviewText
    {
        get => previewText;
        private set => SetProperty(ref previewText, value);
    }

    public string BlockQuery
    {
        get => blockQuery;
        set
        {
            if (SetProperty(ref blockQuery, value))
                OnPropertyChanged(nameof(FilteredBlocks));
        }
    }

    public IReadOnlyList<BlockEntry> FilteredBlocks =>
        string.IsNullOrWhiteSpace(blockQuery)
            ? Blocks
            : Blocks.Where(b => b.Name.Contains(blockQuery, StringComparison.OrdinalIgnoreCase)
                             || b.Label.Contains(blockQuery, StringComparison.OrdinalIgnoreCase)
                             || b.Field.Contains(blockQuery, StringComparison.OrdinalIgnoreCase)
                             || b.Id.ToString(CultureInfo.InvariantCulture).Equals(blockQuery.Trim(), StringComparison.Ordinal))
                    .Take(80)
                    .ToList();

    public BlockEntry SelectedBlock
    {
        get => selectedBlock;
        set
        {
            if (SetProperty(ref selectedBlock, value))
                Refresh();
        }
    }

    public decimal DataValue
    {
        get => dataValue;
        set
        {
            if (SetProperty(ref dataValue, Math.Clamp(value, 0, 255)))
                Refresh();
        }
    }

    public AirLight SelectedLight
    {
        get => selectedLight;
        set
        {
            if (SetProperty(ref selectedLight, value))
                Refresh();
        }
    }

    public bool IsAir => selectedBlock.Id == BlockCatalogUi.AirId;
    public string DataLabel => IsAir ? "Освещение" : "Data";
    public string DataHint => IsAir
        ? "Для Air вместо байта data записывается выбранный уровень освещения."
        : "Байт data блока, 0..255. Для сундука — 128, для спавнера — mob_id.";

    public int FromX { get => fromX; set => SetCoord(ref fromX, value); }
    public int FromY { get => fromY; set => SetCoord(ref fromY, value); }
    public int FromZ { get => fromZ; set => SetCoord(ref fromZ, value); }
    public int ToX { get => toX; set => SetCoord(ref toX, value); }
    public int ToY { get => toY; set => SetCoord(ref toY, value); }
    public int ToZ { get => toZ; set => SetCoord(ref toZ, value); }

    // Текстовые представления для полей макета: пустое «До» = один чанк.
    public string FromXText { get => IntText(fromX); set => SetFromText(value, v => FromX = v); }
    public string FromYText { get => IntText(fromY); set => SetFromText(value, v => FromY = v); }
    public string FromZText { get => IntText(fromZ); set => SetFromText(value, v => FromZ = v); }
    public string ToXText { get => toIsEmpty ? string.Empty : IntText(toX); set => SetToText(value, v => toX = v); }
    public string ToYText { get => toIsEmpty ? string.Empty : IntText(toY); set => SetToText(value, v => toY = v); }
    public string ToZText { get => toIsEmpty ? string.Empty : IntText(toZ); set => SetToText(value, v => toZ = v); }

    public bool ToIsEmpty
    {
        get => toIsEmpty;
        set
        {
            if (SetProperty(ref toIsEmpty, value))
            {
                Refresh();
                OnPropertyChanged(nameof(ToXText));
                OnPropertyChanged(nameof(ToYText));
                OnPropertyChanged(nameof(ToZText));
            }
        }
    }

    public byte EffectiveData => IsAir ? (byte)selectedLight.Data : (byte)dataValue;

    public OperationKind SelectedOperation
    {
        get => selectedOperation;
        set
        {
            if (SetProperty(ref selectedOperation, value))
            {
                OnPropertyChanged(nameof(IsFillOrCut));
                OnPropertyChanged(nameof(HasContainers));
            }
        }
    }

    /// <summary>Заполнение и вырезание запускаются одной кнопкой в карточке.</summary>
    public bool IsFillOrCut => selectedOperation is OperationKind.Fill or OperationKind.Cut;

    /// <summary>Контейнеры показываются для операций над существующими чанками.</summary>
    public bool HasContainers => selectedOperation is OperationKind.Cut or OperationKind.Export or OperationKind.Copy;

    public string ExportFileName
    {
        get => exportFileName;
        set => SetProperty(ref exportFileName, value);
    }

    public bool IncludeData
    {
        get => includeData;
        set => SetProperty(ref includeData, value);
    }

    public string TargetWorldPath
    {
        get => targetWorldPath;
        set => SetProperty(ref targetWorldPath, value);
    }

    public AirLightMode LightMode => selectedLight.Data switch
    {
        0 => AirLightMode.Keep,
        1 => AirLightMode.Recalculate,
        _ => AirLightMode.Night
    };

    public ChunkSpan CurrentSpan => ChunkSpan.Between(
        new HudPoint(fromX, fromY, fromZ),
        ToIsEmpty ? new HudPoint(fromX, fromY, fromZ) : new HudPoint(toX, toY, toZ));

    public void SetWorld(string path) => WorldPath = path;

    private void SetCoord(ref int field, int value)
    {
        if (SetProperty(ref field, value))
            Refresh();
    }

    private static string IntText(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void SetFromText(string? value, Action<int> assign)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            assign(parsed);
    }

    private void SetToText(string? value, Action<int> assign)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            ToIsEmpty = true;
            return;
        }
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            return;

        assign(parsed);
        if (toIsEmpty)
        {
            toIsEmpty = false;
            OnPropertyChanged(nameof(ToIsEmpty));
        }
        Refresh();
    }

    private void ApplyPreset(string? preset)
    {
        switch (preset)
        {
            case "chest":
                SelectedBlock = Blocks.First(b => b.Id == BlockCatalogUi.ChestId);
                DataValue = 128;
                break;
            case "spawner":
                SelectedBlock = Blocks.First(b => b.Id == BlockCatalogUi.SpawnerId);
                DataValue = 0;
                break;
            case "air":
                SelectedBlock = Blocks.First(b => b.Id == BlockCatalogUi.AirId);
                break;
        }
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsAir));
        OnPropertyChanged(nameof(DataLabel));
        OnPropertyChanged(nameof(DataHint));
        OnPropertyChanged(nameof(EffectiveData));
        OnPropertyChanged(nameof(LightMode));
        OnPropertyChanged(nameof(CurrentSpan));
        OnPropertyChanged(nameof(ChunkCountText));

        WorldStatus = worldPath.Length == 0
            ? "Папка мира не выбрана. Автопоиск отключён — укажите путь вручную."
            : $"Мир: {worldPath}. seed.txt и содержимое папки проверит Core.";

        var span = CurrentSpan;
        var text = new System.Text.StringBuilder();
        text.Append("Чанков: ").Append(span.Count).AppendLine();
        text.Append("Границы в чанках: (").Append(span.Cx0).Append(", ").Append(span.Cy0).Append(", ").Append(span.Cz0)
            .Append(") – (").Append(span.Cx1).Append(", ").Append(span.Cy1).Append(", ").Append(span.Cz1).Append(")").AppendLine();
        text.Append("Границы в блоках: X ").Append(span.OriginX).Append("..").Append(span.LastX)
            .Append(", Y ").Append(span.OriginY).Append("..").Append(span.LastY)
            .Append(", Z ").Append(span.OriginZ).Append("..").Append(span.LastZ).AppendLine();
        text.Append("HUD-порядок: (").Append(fromX).Append(", ").Append(fromY).Append(", ").Append(fromZ).Append(")");
        if (!toIsEmpty)
            text.Append(" .. (").Append(toX).Append(", ").Append(toY).Append(", ").Append(toZ).Append(')');
        PreviewText = text.ToString();
    }
}
