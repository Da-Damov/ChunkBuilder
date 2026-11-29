namespace ChunkBuilder;

/// <summary>
/// Plain solid-chunk fill. Every chunk in the span is replaced by a single run of
/// CreatePayload(block.Id, data). No per-block logic and no array of 32768 blocks.
/// </summary>
public sealed class FillPlan
{
    public ChunkSpan Span { get; init; }
    public List<string> Create { get; } = new();
    public List<string> Overwrite { get; } = new();
    public long Count => Span.Count;
}

public static class FillOperation
{
    // Advisory sets from the world-files skill. Warned, never refused.
    static readonly ushort[] Underwater = { 39, 42, 65, 154, 161 };
    static readonly ushort[] DoubleBlock = { 49, 50, 87, 148, 204, 205, 206, 232, 244 };
    static readonly ushort[] Music = { 238, 239, 240, 241 };
    static readonly ushort[] Gravity = { 9, 153 };

    public static void Validate(string worldRoot, ChunkSpan span, BlockEntry block, List<string> errors, List<string> warnings)
    {
        if (block.Id == 0)
            errors.Add("Блок с id 0 использовать нельзя: игра регенерирует чанк.");

        if (span.Count > ChunkSpan.MaxChunks)
            errors.Add("Слишком большая область: " + span.Count + " чанков, максимум " + ChunkSpan.MaxChunks + ".");

        if (!File.Exists(Path.Combine(worldRoot, "seed.txt")))
            warnings.Add("В папке мира нет seed.txt: похоже, это не папка мира.");

        if (block.Id >= 251)
            warnings.Add("Блок " + block.Id + " лежит в опасном диапазоне id ≥ 251.");

        if (Array.IndexOf(Underwater, block.Id) >= 0)
            warnings.Add("Advisory UNDERWATER: блоку нужна вода вокруг или сверху (id " + block.Id + ").");
        if (Array.IndexOf(DoubleBlock, block.Id) >= 0)
            warnings.Add("Advisory DOUBLE: блок занимает два блока по высоте (id " + block.Id + ").");
        if (Array.IndexOf(Music, block.Id) >= 0)
            warnings.Add("Advisory MUSIC: сильный лаг при массовом размещении (id " + block.Id + ").");
        if (Array.IndexOf(Gravity, block.Id) >= 0)
            warnings.Add("Advisory GRAVITY: сыпучий блок, статичен до block update (id " + block.Id + ").");
    }

    /// <summary>Read-only plan. Never writes.</summary>
    public static FillPlan BuildPlan(string worldRoot, ChunkSpan span)
    {
        var plan = new FillPlan { Span = span };
        foreach ((int cx, int cy, int cz) in span.Enumerate())
        {
            string relative = ChunkFiles.RegionName(cx, cy, cz) + "/" + ChunkFiles.ChunkName(cx, cy, cz);
            string full = ChunkFiles.ChunkPath(worldRoot, cx, cy, cz);
            if (File.Exists(full))
                plan.Overwrite.Add(relative);
            else
                plan.Create.Add(relative);
        }

        return plan;
    }

    /// <summary>Executable plan for OperationRunner: solid payload per chunk, no per-block logic.</summary>
    public static OperationPlan BuildOperation(string worldRoot, ChunkSpan span, BlockEntry block, byte data)
    {
        FillPlan preview = BuildPlan(worldRoot, span);
        byte[] payload = ChunkFiles.CreatePayload(block.Id, data);
        var plan = new OperationPlan
        {
            Type = OperationType.Fill,
            WorldPath = worldRoot,
            Description = "Заполнение блоком " + block.Id + ", data " + data,
            ChunkCount = (int)Math.Min(int.MaxValue, span.Count),
            Span = span
        };

        foreach (string relative in preview.Create)
            plan.Files.Add(new OperationFile(relative, PlanAction.Create, () => payload));
        foreach (string relative in preview.Overwrite)
            plan.Files.Add(new OperationFile(relative, PlanAction.Overwrite, () => payload));

        return plan;
    }
}
