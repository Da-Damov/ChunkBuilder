using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using ChunkBuilder.Models;

namespace ChunkBuilder.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    string worldPath = "", worldStatus = "", fromText = "", toText = "", previewText = "";
    string blockText = "", blockHint = "", dataLabel = "Data", logText = "", generateText = "Сгенерировать";
    bool isAir, busy;
    decimal dataValue;
    AirLight? selectedLight;

    public MainViewModel()
    {
        Blocks = BlockCatalog.All
            .OrderBy(e => e.Label, StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true))
            .ThenBy(e => e.Id)
            .ToList();
        Lights = AirLights.All.ToList();
        selectedLight = Lights[1];
        RefreshStatus();
    }

    public IReadOnlyList<BlockEntry> Blocks { get; }
    public IReadOnlyList<AirLight> Lights { get; }

    public string WorldPath { get => worldPath; set { Set(ref worldPath, value); RefreshStatus(); } }
    public string WorldStatus { get => worldStatus; private set => Set(ref worldStatus, value); }
    public string FromText { get => fromText; set { Set(ref fromText, value); RefreshStatus(); } }
    public string ToText { get => toText; set { Set(ref toText, value); RefreshStatus(); } }
    public string PreviewText { get => previewText; private set => Set(ref previewText, value); }
    public string BlockText { get => blockText; set { Set(ref blockText, value); RefreshStatus(); } }
    public string BlockHint { get => blockHint; private set => Set(ref blockHint, value); }
    public string DataLabel { get => dataLabel; private set => Set(ref dataLabel, value); }
    public string LogText { get => logText; private set => Set(ref logText, value); }
    public string GenerateText { get => generateText; private set => Set(ref generateText, value); }
    public bool IsAir { get => isAir; private set => Set(ref isAir, value); }
    public bool IsBusy { get => busy; private set => Set(ref busy, value); }
    public decimal DataValue { get => dataValue; set => Set(ref dataValue, value); }
    public AirLight? SelectedLight { get => selectedLight; set { Set(ref selectedLight, value); RefreshStatus(); } }

    public void SetWorld(string path) => WorldPath = path.Trim().Trim('"');

    public void Log(string line) => LogText += line + Environment.NewLine;

    void RefreshStatus()
    {
        string world = worldPath.Trim();
        if (world.Length == 0)
            WorldStatus = "Перетащите папку мира в окно или выберите ее кнопкой.";
        else if (!Directory.Exists(world))
            WorldStatus = "Папка не найдена.";
        else if (File.Exists(Path.Combine(world, "seed.txt")))
            WorldStatus = "seed.txt найден.";
        else
            WorldStatus = "seed.txt не найден. Игра хранит мир в папке, где лежит этот файл.";
        PreviewText = DescribeSelection();
        BlockEntry? block = ResolveBlock();
        bool air = block?.Id == 1;
        IsAir = air;
        DataLabel = air ? "Освещение" : "Data";
        BlockHint = block?.Id == 0
            ? "Unknown игра не считает правкой и может сгенерировать чанк заново. Для пустого чанка выберите Air."
            : air
                ? "В файл попадет id 1. Байт data будет равен выбранному освещению."
                : block == null ? "" : "В файл попадет id " + block.Value.Id + ".";
    }

    string DescribeSelection()
    {
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string fromError))
            return string.IsNullOrWhiteSpace(fromText)
                ? "Введите точку От так же, как ее показывает счетчик FPS. Пример: (120, -30, 64)."
                : fromError;
        HudPoint to = from;
        if (!string.IsNullOrWhiteSpace(toText) && !HudPoint.TryParse(toText, out to, out _))
            return "В точке До нужны три числа в том же порядке: (X, Y, Z).";
        ChunkSpan span = ChunkSpan.Between(from, to);
        string file = ChunkFiles.RegionName(from.ChunkX, from.ChunkY, from.ChunkZ)
                      + "/" + ChunkFiles.ChunkName(from.ChunkX, from.ChunkY, from.ChunkZ);
        var text = new StringBuilder();
        if (span.Count == 1)
            text.Append("Один чанк ").Append(from.ChunkX).Append('_').Append(from.ChunkY).Append('_')
                .Append(from.ChunkZ).Append(", файл ").AppendLine(file);
        else
            text.Append(span.Count).Append(" ").Append(ChunkWord(span.Count)).Append(", от ")
                .Append(span.Cx0).Append('_').Append(span.Cy0).Append('_').Append(span.Cz0)
                .Append(" до ").Append(span.Cx1).Append('_').Append(span.Cy1).Append('_').Append(span.Cz1)
                .AppendLine();
        text.Append("Блоки мира: X ").Append(span.OriginX).Append("..").Append(span.LastX)
            .Append(", высота ").Append(span.OriginY).Append("..").Append(span.LastY)
            .Append(", Z ").Append(span.OriginZ).Append("..").Append(span.LastZ).AppendLine();
        text.Append("На счетчике: (").Append(span.OriginX).Append(", ").Append(span.OriginZ).Append(", ").Append(span.OriginY)
            .Append(") .. (").Append(span.LastX).Append(", ").Append(span.LastZ).Append(", ").Append(span.LastY).Append(')');
        return text.ToString();
    }

    // Возвращает текст подтверждения или null (ошибка уже залогирована).
    public string? Prepare()
    {
        string world = worldPath.Trim();
        if (world.Length == 0 || !Directory.Exists(world))
        { Log("Выберите существующую папку мира."); return null; }
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string error))
        { Log(error); return null; }
        HudPoint to = from;
        if (!string.IsNullOrWhiteSpace(toText) && !HudPoint.TryParse(toText, out to, out error))
        { Log(error); return null; }
        BlockEntry? block = ResolveBlock();
        if (block == null)
        { Log("Выберите блок из списка."); return null; }
        if (!TryGetData(block.Value, out byte data, out string dataText, out string dataError))
        { Log(dataError); return null; }
        ChunkSpan span = ChunkSpan.Between(from, to);
        if (span.Count <= 0 || span.Count > ChunkSpan.MaxChunks)
        {
            Log("Слишком большой диапазон: " + span.Count + " " + ChunkWord(span.Count)
                + ". За один раз можно записать не больше " + ChunkSpan.MaxChunks + " чанков.");
            return null;
        }
        var confirm = new StringBuilder();
        if (!File.Exists(Path.Combine(world, "seed.txt")))
            confirm.AppendLine("ВНИМАНИЕ: в папке нет seed.txt. Игра хранит мир в папке, где лежит seed.txt.")
                   .AppendLine();
        confirm.Append("Записать ").Append(span.Count).Append(" ").Append(ChunkWord(span.Count))
            .Append(" блоком ").Append(block.Value).Append(", ").Append(dataText)
            .AppendLine("?\n\nКаждый чанк будет целиком заполнен этим блоком. Существующие файлы этих чанков будут заменены.");
        return confirm.ToString();
    }

    public async Task ExecuteAsync()
    {
        if (IsBusy || Prepare() == null) return;
        string world = worldPath.Trim();
        HudPoint.TryParse(fromText, out HudPoint from, out _);
        HudPoint to = from;
        if (!string.IsNullOrWhiteSpace(toText)) HudPoint.TryParse(toText, out to, out _);
        BlockEntry block = ResolveBlock()!.Value;
        TryGetData(block, out byte data, out string dataText, out _);
        var coords = ChunkSpan.Between(from, to).Enumerate().ToArray();
        IsBusy = true;
        GenerateText = "Запись...";
        Log("Запись " + coords.Length + " " + ChunkWord(coords.Length) + ", блок " + block + ", " + dataText + ".");
        string files = await Task.Run(() =>
        {
            var list = new StringBuilder();
            foreach ((int cx, int cy, int cz) in coords)
                list.AppendLine(Path.GetRelativePath(world, ChunkFiles.WriteFilled(world, cx, cy, cz, block.Id, data)));
            return list.ToString();
        });
        LogText += files;
        Log("Готово. Записано файлов: " + coords.Length + ".");
        IsBusy = false;
        GenerateText = "Сгенерировать";
    }

    bool TryGetData(BlockEntry block, out byte data, out string text, out string error)
    {
        if (block.Id == 1)
        {
            if (selectedLight is AirLight light)
            { data = (byte)light.Data; text = "освещение " + light; error = ""; return true; }
            data = 0; text = ""; error = "Выберите режим освещения."; return false;
        }
        data = (byte)dataValue;
        text = "data " + data;
        error = "";
        return true;
    }

    BlockEntry? ResolveBlock()
    {
        string text = blockText.Trim();
        if (text.Length == 0) return null;
        BlockEntry? byText = null; int textMatches = 0;
        BlockEntry? byName = null; int nameMatches = 0;
        foreach (BlockEntry entry in BlockCatalog.All)
        {
            if (string.Equals(entry.ToString(), text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Field, text, StringComparison.OrdinalIgnoreCase))
            { byText = entry; textMatches++; }
            if (string.Equals(entry.Name, text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Label, text, StringComparison.OrdinalIgnoreCase))
            { byName = entry; nameMatches++; }
        }
        if (textMatches == 1) return byText;
        if (nameMatches == 1) return byName;
        if (ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id))
            return BlockCatalog.All.FirstOrDefault(e => e.Id == id) is { Id: not 0 } f ? f : null;
        return null;
    }

    static string ChunkWord(long count)
    {
        long n100 = Math.Abs(count) % 100, n10 = Math.Abs(count) % 10;
        if (n100 is >= 11 and <= 14) return "чанков";
        if (n10 == 1) return "чанк";
        if (n10 is >= 2 and <= 4) return "чанка";
        return "чанков";
    }
}