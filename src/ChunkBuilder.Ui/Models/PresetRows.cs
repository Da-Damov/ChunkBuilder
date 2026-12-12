using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Threading;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;
using ChunkBuilder.Views.Controls;

namespace ChunkBuilder.Models;

/// <summary>Строка виртуализованного списка пресетов в браузере раздела «Генерация».</summary>
public sealed class PresetListItem : ObservableObject
{
    private bool favorite;
    private bool recent;

    public PresetListItem(PresetEntry entry, bool favorite, bool recent)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        this.favorite = favorite;
        this.recent = recent;
    }

    public PresetEntry Entry { get; }

    public string Id => Entry.Id;
    public string Name => Entry.NameOrFolder;
    public string Description => Entry.Description;
    public string FolderPath => Entry.FolderPath;
    public bool IsBroken => Entry.IsBroken;
    public bool IsShadowed => !string.IsNullOrEmpty(Entry.ShadowedBy);
    public bool IsTerrain => Entry.Runtime == PresetRuntime.Terrain;
    public string RuntimeText => IsTerrain ? "Рельеф" : "Скрипты";
    public string SourceText => Entry.Source == PresetSource.BuiltIn ? "встроенный" : "пользовательский";
    public string TagsText => string.Join(" · ", Entry.Tags);
    public string IconText => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
    public IReadOnlyList<PresetDiagnostic> Diagnostics => Entry.Diagnostics;
    public bool HasTags => Entry.Tags.Count > 0;

    public string Summary
    {
        get
        {
            string text = RuntimeText + " · " + SourceText;
            if (IsShadowed)
                text += " · скрыт";
            if (IsBroken)
                text += " · ошибка";
            return text;
        }
    }

    public string ErrorText => Entry.Diagnostics
        .FirstOrDefault(d => d.Severity == PresetSeverity.Error)?.Message
        ?? (IsBroken ? "Пресет не читается." : "");

    public bool HasError => ErrorText.Length > 0;

    public bool IsFavorite
    {
        get => favorite;
        set => SetProperty(ref favorite, value);
    }

    public bool IsRecent
    {
        get => recent;
        set => SetProperty(ref recent, value);
    }
}

/// <summary>Чип-фильтр тега: выбранные теги сужают список.</summary>
public sealed class PresetTagChip : ObservableObject
{
    private bool selected;

    public PresetTagChip(string tag) => Tag = tag;

    public string Tag { get; }

    public bool IsSelected
    {
        get => selected;
        set => SetProperty(ref selected, value);
    }

    /// <summary>Переключение чипа задаётся строкой списка, чтобы XAML не искал команду родителя.</summary>
    public System.Windows.Input.ICommand? ToggleCommand { get; set; }
}

/// <summary>Строка панели диагностики пресета (каталог и компиляция).</summary>
public sealed class PresetDiagnosticRow
{
    public PresetDiagnosticRow(PresetDiagnostic diagnostic, ICommand? openCommand = null)
    {
        Code = diagnostic.Code;
        Message = diagnostic.Message;
        IsError = diagnostic.Severity == PresetSeverity.Error;
        SeverityText = IsError ? "ошибка" : "предупреждение";
        string file = string.IsNullOrWhiteSpace(diagnostic.Path)
            ? "—"
            : System.IO.Path.GetFileName(diagnostic.Path);
        Location = diagnostic.Line > 0
            ? file + ":" + diagnostic.Line.ToString(CultureInfo.InvariantCulture)
              + ":" + diagnostic.Column.ToString(CultureInfo.InvariantCulture)
            : file;
        Path = diagnostic.Path;
        Line = diagnostic.Line;
        OpenCommand = openCommand;
    }

    public string Code { get; }
    public string Message { get; }
    public string SeverityText { get; }
    public bool IsError { get; }
    public string Location { get; }
    public string Path { get; }
    public int Line { get; }
    public ICommand? OpenCommand { get; }
    public bool HasOpenCommand => OpenCommand != null;
}

/// <summary>Вариант области превью: 1/2/4/8/16 чанков по стороне.</summary>
public sealed class PreviewSizeOption : ObservableObject
{
    private bool isSelected;

    public PreviewSizeOption(int chunks, string label) { Chunks = chunks; Label = label; }

    public int Chunks { get; }
    public string Label { get; }

    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    /// <summary>Принудительно обновить привязку после клика по уже выбранной ячейке.</summary>
    public void NotifySelected() => OnPropertyChanged(nameof(IsSelected));

    public System.Windows.Input.ICommand? SelectCommand { get; set; }

    public override string ToString() => Label;
}

/// <summary>Строка легенды превью: верхний блок области и его цвет.</summary>
public sealed class PresetLegendRow
{
    public PresetLegendRow(ushort blockId, int count)
    {
        BlockId = blockId;
        Count = count;
        BlockEntry? entry = BlockResolver.FindId(blockId);
        Label = entry is { } found ? found.Label : "ID " + blockId.ToString(CultureInfo.InvariantCulture);
        Color = HeightmapPreview.BlockColor(blockId);
        Brush = new SolidColorBrush(Color);
        CountText = count.ToString(CultureInfo.InvariantCulture);
    }

    public ushort BlockId { get; }
    public int Count { get; }
    public string Label { get; }
    public string CountText { get; }
    public Color Color { get; }
    public IBrush Brush { get; }
}

/// <summary>Файл пресета в дереве редактора скриптов/построек.</summary>
public sealed class PresetFileItem
{
    public PresetFileItem(string relativePath, bool usedByNodes)
    {
        RelativePath = relativePath.Replace('\\', '/');
        UsedByNodes = usedByNodes;
        FileName = Path.GetFileName(RelativePath);
        IsScript = RelativePath.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase);
        IsBuild = RelativePath.EndsWith(".bsbuild", StringComparison.OrdinalIgnoreCase);
        KindText = IsScript ? "скрипт" : IsBuild ? "постройка" : "файл";
    }

    public string RelativePath { get; }
    public string FileName { get; }
    public bool IsScript { get; }
    public bool IsBuild { get; }
    public bool UsedByNodes { get; }
    public string KindText { get; }
    public string UsedText => UsedByNodes ? "используется узлами" : "";
}

/// <summary>
/// Элемент пула построек слоя или глобального пула: включение, удаление и предпросмотр.
/// Настройки размещения есть только у узла-постройки и живут в строке узла.
/// </summary>
public sealed class PresetBuildPoolRow : ObservableObject
{
    private bool isEnabled;
    private bool isPreviewExpanded;

    public PresetBuildPoolRow(string relativePath, ICommand? removeCommand = null,
        bool isEnabled = true, Func<bool, bool>? setEnabled = null,
        PresetBuildPreviewViewModel? preview = null)
    {
        RelativePath = relativePath;
        RemoveCommand = removeCommand;
        SetEnabled = setEnabled;
        this.isEnabled = isEnabled;
        Preview = preview;
        TogglePreviewCommand = new RelayCommand(() =>
        {
            IsPreviewExpanded = !IsPreviewExpanded;
            if (IsPreviewExpanded)
                _ = Preview?.RunNowAsync();
        });
    }

    public string RelativePath { get; }
    public string FileName => Path.GetFileName(RelativePath);
    public ICommand? RemoveCommand { get; }
    public ICommand TogglePreviewCommand { get; }

    /// <summary>Чекбокс локальной постройки меняет layer.disabledBuilds; у общего пула его нет.</summary>
    public bool CanToggleEnabled => SetEnabled != null;

    Func<bool, bool>? SetEnabled { get; }

    public bool IsEnabled
    {
        get => isEnabled;
        set
        {
            if (isEnabled == value)
                return;
            if (SetEnabled is { } apply && !apply(value))
                return;
            SetProperty(ref isEnabled, value);
        }
    }

    public bool IsPreviewExpanded
    {
        get => isPreviewExpanded;
        set => SetProperty(ref isPreviewExpanded, value);
    }

    /// <summary>Предпросмотр 2D/3D по верхним блокам архива.</summary>
    public PresetBuildPreviewViewModel? Preview { get; }
    public bool HasPreview => Preview != null;
}

/// <summary>
/// Предпросмотр одного .bsbuild: 2D/3D карта верхних блоков архива. Читает архив сервис
/// ChunkBuilder.Core, сюда попадает только готовая карта; ничего не пишется на диск.
/// </summary>
public sealed class PresetBuildPreviewViewModel : ObservableObject
{
    readonly Func<string?> pathProvider;
    readonly UiPreferencesService preferences;

    CancellationTokenSource? previewCts;
    int previewVersion;
    Heightmap? map;
    bool isBusy;
    bool is3D;
    string status = "Предпросмотр не рассчитан.";

    public PresetBuildPreviewViewModel(Func<string?> pathProvider, UiPreferencesService preferences)
    {
        this.pathProvider = pathProvider ?? throw new ArgumentNullException(nameof(pathProvider));
        this.preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        is3D = preferences.Preview3D;

        RefreshCommand = new RelayCommand(() => _ = RunNowAsync());
        Show2DCommand = new RelayCommand(() =>
        {
            if (!Is3D)
                OnPropertyChanged(nameof(Is3D));
            else
                Is3D = false;
        });
        Show3DCommand = new RelayCommand(() =>
        {
            if (Is3D)
                OnPropertyChanged(nameof(Is3D));
            else
                Is3D = true;
        });
    }

    public Heightmap? Map
    {
        get => map;
        private set => SetProperty(ref map, value);
    }

    public bool Is3D
    {
        get => is3D;
        set => SetProperty(ref is3D, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set => SetProperty(ref isBusy, value);
    }

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public ICommand RefreshCommand { get; }
    public ICommand Show2DCommand { get; }
    public ICommand Show3DCommand { get; }

    public void Cancel()
    {
        previewCts?.Cancel();
        previewCts?.Dispose();
        previewCts = null;
        previewVersion++;
        IsBusy = false;
    }

    public async Task RunNowAsync()
    {
        Cancel();
        var cts = new CancellationTokenSource();
        previewCts = cts;
        int version = ++previewVersion;
        try
        {
            string? path = pathProvider();
            if (string.IsNullOrWhiteSpace(path))
            {
                SetOnUi(version, null, "Файл постройки не выбран.");
                return;
            }

            IsBusy = true;
            var watch = Stopwatch.StartNew();
            Heightmap result = await Task.Run(() => BsBuildPreview.Run(new BsBuildPreviewOptions
            {
                BuildPath = path,
                Step = 0,
                CancellationToken = cts.Token
            }), cts.Token);
            watch.Stop();

            if (cts.Token.IsCancellationRequested || version != previewVersion)
                return;

            SetOnUi(version, result,
                "Предпросмотр: " + result.Width.ToString(CultureInfo.InvariantCulture) + "×"
                + result.Depth.ToString(CultureInfo.InvariantCulture) + ", шаг "
                + result.Step.ToString(CultureInfo.InvariantCulture) + ", высоты "
                + result.MinY.ToString(CultureInfo.InvariantCulture) + ".."
                + result.MaxY.ToString(CultureInfo.InvariantCulture)
                + ", " + watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " мс.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            SetOnUi(version, null, "Предпросмотр недоступен: " + exception.Message);
        }
        finally
        {
            if (version == previewVersion)
                IsBusy = false;
        }
    }

    void SetOnUi(int version, Heightmap? value, string text)
    {
        void Apply()
        {
            if (version != previewVersion)
                return;
            Map = value;
            Status = text;
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }
}

/// <summary>Тег пресета с кнопкой удаления в редакторе.</summary>
public sealed class PresetTagRow
{
    public PresetTagRow(string tag, ICommand removeCommand)
    {
        Tag = tag;
        RemoveCommand = removeCommand;
    }

    public string Tag { get; }
    public ICommand RemoveCommand { get; }
}

/// <summary>Пункт выбора политики бэкапа при запуске пресета.</summary>
public sealed record PresetBackupOption(string Label, PresetBackupMode Mode);
