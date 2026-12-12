using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Threading;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.Services;

namespace ChunkBuilder.ViewModels;

/// <summary>Входные данные превью: что считать, для какого пресета и диапазона.</summary>
public sealed record PreviewRequest(string PresetRoot, PresetManifest Manifest, ChunkSpan Span,
    int Seed, int DefaultLight);

/// <summary>
/// Превью 2D/3D с настраиваемой областью 2/4/8/16/32 чанка и шагом рендера: debounce, отмена
/// прошлого расчёта, легенда блоков, сохранение размера, вида и шага в UiPreferences. Расчёт
/// выполняет Core/Scripting, ViewModel только готовит аргументы и отображает Heightmap.
/// </summary>
public sealed class ScriptPreviewViewModel : ViewModelBase
{
    readonly Func<PreviewRequest?> requestProvider;
    readonly UiPreferencesService preferences;

    CancellationTokenSource? previewCts;
    int previewVersion;
    bool autoPreview = true;
    bool isPreviewBusy;
    int previewDelayMs = 350;
    int lastExplicitStep = 1;
    Heightmap? previewMap;
    string previewStatus = "Превью не рассчитано.";
    string elapsedText = "";

    public ScriptPreviewViewModel(Func<PreviewRequest?> requestProvider, UiPreferencesService preferences)
    {
        this.requestProvider = requestProvider ?? throw new ArgumentNullException(nameof(requestProvider));
        this.preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        lastExplicitStep = preferences.PreviewStep > 0 ? preferences.PreviewStep : 1;

        SizeOptions = UiPreferencesService.PreviewChunkSizes
            .Select(size => new PreviewSizeOption(size,
                size.ToString(CultureInfo.InvariantCulture) + "×" + size.ToString(CultureInfo.InvariantCulture)))
            .ToList();
        foreach (PreviewSizeOption option in SizeOptions)
        {
            PreviewSizeOption captured = option;
            option.SelectCommand = new RelayCommand(() =>
            {
                if (PreviewChunkSize == captured.Chunks)
                {
                    // Повторный клик не должен снимать отметку с выбранной ячейки.
                    captured.NotifySelected();
                    return;
                }
                PreviewChunkSize = captured.Chunks;
            });
        }
        SyncSizeOptions();

        RefreshPreviewCommand = new RelayCommand(() => _ = RunNowAsync());
        Show2DCommand = new RelayCommand(() =>
        {
            if (!Preview3D)
                OnPropertyChanged(nameof(Preview3D));
            else
                Preview3D = false;
        });
        Show3DCommand = new RelayCommand(() =>
        {
            if (Preview3D)
                OnPropertyChanged(nameof(Preview3D));
            else
                Preview3D = true;
        });
        CancelCommand = new RelayCommand(Cancel);
    }

    public IReadOnlyList<PreviewSizeOption> SizeOptions { get; }

    void SyncSizeOptions()
    {
        foreach (PreviewSizeOption option in SizeOptions)
            option.IsSelected = option.Chunks == preferences.PreviewChunkSize;
    }

    public int PreviewChunkSize
    {
        get => preferences.PreviewChunkSize;
        set
        {
            int next = UiPreferencesService.NormalizePreviewSize(value);
            if (preferences.PreviewChunkSize == next)
                return;
            preferences.UpdatePreview(next, preferences.Preview3D, preferences.PreviewStep);
            SyncSizeOptions();
            OnPropertyChanged();
            OnPropertyChanged(nameof(AreaText));
            OnPropertyChanged(nameof(AreaWarning));
            OnPropertyChanged(nameof(HasAreaWarning));
            SchedulePreview();
        }
    }

    public bool Preview3D
    {
        get => preferences.Preview3D;
        set
        {
            if (preferences.Preview3D == value)
                return;
            preferences.UpdatePreview(preferences.PreviewChunkSize, value, preferences.PreviewStep);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Шаг рендера превью: 0 — «Авто» (карта ≤256×256 точек), иначе 1..1024. Значение
    /// хранится в UiPreferences и передаётся в расчёт как есть.
    /// </summary>
    public int PreviewStep
    {
        get => preferences.PreviewStep;
        set
        {
            int next = UiPreferencesService.NormalizePreviewStep(value);
            if (next > 0)
                lastExplicitStep = next;
            if (preferences.PreviewStep == next)
                return;
            preferences.UpdatePreview(preferences.PreviewChunkSize, preferences.Preview3D, next);
            OnPropertyChanged();
            OnPropertyChanged(nameof(AutoStep));
            OnPropertyChanged(nameof(PreviewStepValue));
            OnPropertyChanged(nameof(StepText));
            OnPropertyChanged(nameof(AreaText));
            SchedulePreview();
        }
    }

    /// <summary>«Авто»: шаг подбирается так, чтобы сторона карты была ≤ 256 точек.</summary>
    public bool AutoStep
    {
        get => preferences.PreviewStep == 0;
        set
        {
            int next = value ? 0 : lastExplicitStep;
            if ((preferences.PreviewStep == 0) == value)
            {
                // Повторный клик не должен снимать отметку с выбранного варианта.
                OnPropertyChanged(nameof(AutoStep));
                return;
            }
            PreviewStep = next;
        }
    }

    /// <summary>Поле явного шага: при «Авто» показывает последнее введённое значение.</summary>
    public decimal PreviewStepValue
    {
        get => preferences.PreviewStep == 0 ? lastExplicitStep : preferences.PreviewStep;
        set
        {
            int next = (int)decimal.Round(value);
            if (preferences.PreviewStep == 0 && next == lastExplicitStep)
            {
                OnPropertyChanged(nameof(PreviewStepValue));
                return;
            }
            PreviewStep = next;
        }
    }

    public decimal StepMinimum => 1;
    public decimal StepMaximum => UiPreferencesService.MaxPreviewStep;

    public string StepText => preferences.PreviewStep == 0
        ? "Шаг рендера: Авто"
        : "Шаг рендера: " + preferences.PreviewStep.ToString(CultureInfo.InvariantCulture);

    public bool AutoPreview
    {
        get => autoPreview;
        set => SetProperty(ref autoPreview, value);
    }

    public Heightmap? PreviewMap
    {
        get => previewMap;
        private set => SetProperty(ref previewMap, value);
    }

    public bool IsPreviewBusy
    {
        get => isPreviewBusy;
        private set => SetProperty(ref isPreviewBusy, value);
    }

    public string PreviewStatus
    {
        get => previewStatus;
        private set => SetProperty(ref previewStatus, value);
    }

    public string ElapsedText
    {
        get => elapsedText;
        private set => SetProperty(ref elapsedText, value);
    }

    public ObservableCollection<PresetLegendRow> Legend { get; } = new();
    public bool HasLegend => Legend.Count > 0;

    /// <summary>Задержка авто-пересчёта; тесты выставляют 1 мс.</summary>
    public int PreviewDelayMs
    {
        get => previewDelayMs;
        set => previewDelayMs = Math.Max(1, value);
    }

    /// <summary>
    /// Область превью: N×N чанков по X/Z вокруг центра диапазона. Если диапазон больше области,
    /// показывается его центральная часть; если меньше — область расширяется вокруг него,
    /// чтобы выбор 2/4/8/16/32 всегда менял превью. Y всегда из диапазона.
    /// </summary>
    public static ChunkSpan AreaSpan(ChunkSpan span, int size)
    {
        int side = Math.Max(1, size);
        (int cx0, int cx1) = Around(span.Cx0, span.Cx1, side);
        (int cz0, int cz1) = Around(span.Cz0, span.Cz1, side);
        return new ChunkSpan(cx0, span.Cy0, cz0, cx1, span.Cy1, cz1);
    }

    static (int Start, int End) Around(int min, int max, int size)
    {
        int count = max - min + 1;
        if (count >= size)
        {
            int start = min + (count - size) / 2;
            return (start, start + size - 1);
        }

        int center = min + (count - 1) / 2;
        int first = center - (size - 1) / 2;
        return (first, first + size - 1);
    }

    public string AreaText
    {
        get
        {
            PreviewRequest? request = requestProvider();
            if (request == null)
                return "Область: выберите пресет и диапазон.";
            ChunkSpan area = AreaSpan(request.Span, PreviewChunkSize);
            int step = ScriptPreview.EffectiveStep(area, preferences.PreviewStep);
            int sizeX = area.Cx1 - area.Cx0 + 1;
            int sizeZ = area.Cz1 - area.Cz0 + 1;
            ChunkSpan range = request.Span;
            bool expanded = area.Cx0 < range.Cx0 || area.Cx1 > range.Cx1
                            || area.Cz0 < range.Cz0 || area.Cz1 > range.Cz1;
            return "Область: " + sizeX.ToString(CultureInfo.InvariantCulture)
                + "×" + sizeZ.ToString(CultureInfo.InvariantCulture)
                + " чанков (" + (sizeX * ChunkFiles.Size).ToString(CultureInfo.InvariantCulture) + "×"
                + (sizeZ * ChunkFiles.Size).ToString(CultureInfo.InvariantCulture) + " блоков), шаг " + step.ToString(CultureInfo.InvariantCulture)
                + ", Y " + area.OriginY.ToString(CultureInfo.InvariantCulture) + ".."
                + area.LastY.ToString(CultureInfo.InvariantCulture)
                + ", чанков к обработке: " + area.Count.ToString(CultureInfo.InvariantCulture)
                + (expanded ? " (диапазон меньше области: показано вокруг него)" : "");
        }
    }

    /// <summary>Диапазон или пресет сменились: обновить подписи области.</summary>
    public void RefreshArea()
    {
        OnPropertyChanged(nameof(AreaText));
        OnPropertyChanged(nameof(AreaWarning));
        OnPropertyChanged(nameof(HasAreaWarning));
    }

    public string AreaWarning
    {
        get
        {
            PreviewRequest? request = requestProvider();
            if (request == null)
                return "";
            if (request.Manifest.Runtime == PresetRuntime.Terrain)
                return "";
            if (PreviewChunkSize >= 16)
                return "16×16 чанков для скриптового пресета считается заметно долго. Превью потоковое и отменяемое, запуск не блокируется.";
            if (PreviewChunkSize >= 8)
                return "8×8 и больше для скриптового пресета может считаться долго: превью можно отменить.";
            return "";
        }
    }

    public bool HasAreaWarning => AreaWarning.Length > 0;

    public ICommand RefreshPreviewCommand { get; }
    public ICommand Show2DCommand { get; }
    public ICommand Show3DCommand { get; }
    public ICommand CancelCommand { get; }

    /// <summary>Любое изменение пресета/диапазона/размера перезапускает расчёт с задержкой.</summary>
    public void SchedulePreview()
    {
        if (!AutoPreview)
            return;
        _ = RunAsync(immediate: false);
    }

    /// <summary>Кнопка «Обновить»: считать сразу, без задержки.</summary>
    public Task RunNowAsync() => RunAsync(immediate: true);

    public void Cancel()
    {
        previewCts?.Cancel();
        previewCts?.Dispose();
        previewCts = null;
        previewVersion++;
        IsPreviewBusy = false;
    }

    async Task RunAsync(bool immediate)
    {
        Cancel();
        var cts = new CancellationTokenSource();
        previewCts = cts;
        int version = ++previewVersion;
        try
        {
            if (!immediate)
                await Task.Delay(PreviewDelayMs, cts.Token);

            PreviewRequest? request = requestProvider();
            if (request == null)
            {
                SetOnUi(version, null, "Превью: выберите пресет и мир.");
                return;
            }

            ChunkSpan area = AreaSpan(request.Span, PreviewChunkSize);
            IsPreviewBusy = true;
            var watch = Stopwatch.StartNew();
            Heightmap map = await Task.Run(() => PresetPreview.Run(new PresetPreviewOptions
            {
                PresetRoot = request.PresetRoot,
                Manifest = request.Manifest,
                Span = area,
                Seed = request.Seed,
                DefaultLight = request.DefaultLight,
                Step = preferences.PreviewStep,
                CancellationToken = cts.Token
            }), cts.Token);
            watch.Stop();

            if (cts.Token.IsCancellationRequested || version != previewVersion)
                return;

            string water = map.WaterLevel == int.MinValue
                ? "нет"
                : map.WaterLevel.ToString(CultureInfo.InvariantCulture);
            SetOnUi(version, map,
                "Превью: " + map.Width.ToString(CultureInfo.InvariantCulture) + "×"
                + map.Depth.ToString(CultureInfo.InvariantCulture) + ", шаг "
                + map.Step.ToString(CultureInfo.InvariantCulture) + ", высоты "
                + map.MinY.ToString(CultureInfo.InvariantCulture) + ".."
                + map.MaxY.ToString(CultureInfo.InvariantCulture) + ", вода " + water + ".");
            ElapsedText = "Расчёт: " + watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " мс";
            BuildLegend(map);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                          or InvalidOperationException or ArgumentException
                                          or NullReferenceException or FormatException)
        {
            SetOnUi(version, null, "Превью недоступно: " + exception.Message);
        }
        finally
        {
            if (version == previewVersion)
                IsPreviewBusy = false;
        }
    }

    void SetOnUi(int version, Heightmap? map, string status)
    {
        void Apply()
        {
            if (version != previewVersion)
                return;
            PreviewMap = map;
            PreviewStatus = status;
            if (map == null)
            {
                Legend.Clear();
                OnPropertyChanged(nameof(HasLegend));
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }

    void BuildLegend(Heightmap map)
    {
        Legend.Clear();
        if (map.TopBlockId.Length == 0)
        {
            OnPropertyChanged(nameof(HasLegend));
            return;
        }

        var counts = new Dictionary<ushort, int>();
        foreach (ushort id in map.TopBlockId)
        {
            if (id == 1) // воздух в легенду не нужен
                continue;
            counts[id] = counts.TryGetValue(id, out int count) ? count + 1 : 1;
        }

        foreach (KeyValuePair<ushort, int> pair in counts
                     .OrderByDescending(pair => pair.Value)
                     .ThenBy(pair => pair.Key)
                     .Take(8))
            Legend.Add(new PresetLegendRow(pair.Key, pair.Value));
        OnPropertyChanged(nameof(HasLegend));
    }
}
