using System.Globalization;

namespace ChunkBuilder;

/// <summary>
/// A ready pair (id, data) with a hint and warnings. DataMeaning is 'fixed', 'mob' or 'light':
/// presets are separate entries, not one combined block. Mob ids are entered by the user —
/// the catalog of mobs is unknown and is not invented here.
/// </summary>
public sealed record BlockPreset(string Key, ushort Id, int Data, string DataMeaning, string Hint, IReadOnlyList<string> Warnings);

/// <summary>A set of block ids that should warn before a mass fill.</summary>
public sealed record BlockAdvisory(string Name, IReadOnlyList<ushort> Ids, string Hint, string Warning)
{
    public bool Contains(ushort id)
    {
        foreach (ushort value in Ids)
        {
            if (value == id)
                return true;
        }
        return false;
    }

    public string? WarningFor(ushort id)
        => Contains(id) ? string.Format(CultureInfo.InvariantCulture, Warning, id) : null;
}

public static class BlockPresets
{
    public static readonly IReadOnlyList<BlockPreset> All = new[]
    {
        new BlockPreset(
            "chest", 72, 128, "fixed",
            "Сундук (id 72, data 128): нужен отдельный файл .chest в папке региона.",
            new[] { "Сундук без файла .chest будет пустым: создайте или скопируйте .chest." }),
        new BlockPreset(
            "spawner", 79, 0, "mob",
            "Древний спавнер (id 79): data — id моба 0..255, список мобов неизвестен, введите id вручную.",
            new[] { "Список мобов неизвестен: id моба (data 0..255) вводится вручную." }),
        new BlockPreset(
            "air", 1, 1, "light",
            "Воздух (id 1): data — режим освещения AirLights, по умолчанию SUN (1).",
            new[] { "Для Air используйте data из набора AirLights (0..12)." }),
        new BlockPreset(
            "sign", 150, 0, "fixed",
            "Табличка (id 150, data 0): текст хранится отдельно в файле Sign.",
            new[] { "Нужна запись в файле Sign, иначе текст не появится." })
    };

    public static BlockPreset? Find(string key)
        => All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<string> WarningsFor(ushort id, byte data)
    {
        var result = new List<string>();
        foreach (BlockPreset preset in All)
        {
            if (preset.Id != id)
                continue;
            if (preset.DataMeaning == "mob" && data > 255)
                continue;
            if (preset.DataMeaning == "light" && data > 12)
                continue;
            result.AddRange(preset.Warnings);
        }

        return result;
    }
}

/// <summary>Advisory sets are data: they warn, never refuse an operation.</summary>
public static class BlockAdvisories
{
    public static readonly IReadOnlyList<BlockAdvisory> All = new[]
    {
        new BlockAdvisory("UNDERWATER", new ushort[] { 39, 42, 65, 154, 161 },
            "Этим блокам нужна вода вокруг или сверху.",
            "Advisory UNDERWATER: блоку нужна вода вокруг или сверху (id {0})."),
        new BlockAdvisory("DOUBLE", new ushort[] { 49, 50, 87, 148, 204, 205, 206, 232, 244 },
            "Эти блоки занимают два блока по высоте.",
            "Advisory DOUBLE: блок занимает два блока по высоте (id {0})."),
        new BlockAdvisory("MUSIC", new ushort[] { 238, 239, 240, 241 },
            "Массовая установка музыкальных блоков вызывает сильный лаг.",
            "Advisory MUSIC: сильный лаг при массовом размещении (id {0})."),
        new BlockAdvisory("GRAVITY", new ushort[] { 9, 153 },
            "Сыпучие блоки статичны до block update.",
            "Advisory GRAVITY: сыпучий блок, статичен до block update (id {0}).")
    };

    public static List<string> WarningsFor(ushort id)
    {
        var warnings = new List<string>();
        foreach (BlockAdvisory advisory in All)
        {
            string? warning = advisory.WarningFor(id);
            if (warning != null)
                warnings.Add(warning);
        }

        return warnings;
    }
}
