using System.Globalization;

namespace ChunkBuilder.Models;

/// <summary>
/// Заглушка каталога блоков: 559 записей ( id 0..558 ), как в старой программе.
/// Реальные имена будут подставлены Core; UI работает и с этими данными.
/// </summary>
public static class BlockCatalogUi
{
    public const int Count = 559;
    public const ushort AirId = 1;
    public const ushort ChestId = 72;
    public const ushort SpawnerId = 79;

    // Названия из выпадающего списка прототипа MyDesign.html.
    private static readonly Dictionary<ushort, (string Name, string Label)> Known = new()
    {
        [0] = ("Unknown", "Неизвестно"),
        [1] = ("Air", "Воздух"),
        [3] = ("Sod", "Трава"),
        [4] = ("Cobble", "Булыжник"),
        [5] = ("Planks", "Доски дуба"),
        [6] = ("Leaves", "Листва дуба"),
        [7] = ("Dirt", "Земля"),
        [8] = ("Rock", "Камень"),
        [9] = ("Sand", "Песок"),
        [10] = ("Water", "Вода"),
        [11] = ("Snow", "Снежный блок"),
        [13] = ("CoalOre", "Угол. руда"),
        [14] = ("IronOre", "Жел. руда"),
        [15] = ("GoldOre", "Зол. руда"),
        [16] = ("DiamondOre", "Алмаз. руда"),
        [17] = ("Bedrock", "Бедрок"),
        [18] = ("Obsidian", "Обсидиан"),
        [20] = ("Glass", "Стекло"),
        [21] = ("Sandstone", "Песчаник"),
        [22] = ("Lava", "Лава"),
        [29] = ("Torch", "Факел"),
        [72] = ("Safebox", "Сундук дуба"),
        [73] = ("Bookshelf", "Книжный шкаф"),
        [74] = ("Pumpkin", "Тыква"),
        [79] = ("AntiqueSpawner", "Спавнер"),
        [150] = ("Sign", "Табличка")
    };

    public static readonly BlockEntry[] All = Build();

    public static BlockEntry? Find(ushort id) =>
        id < All.Length ? All[id] : null;

    public static IReadOnlyList<BlockEntry> Search(string? query)
    {
        string q = (query ?? string.Empty).Trim();
        if (q.Length == 0) return All;

        return All
            .Where(e => e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || e.Label.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || e.Field.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || e.Id.ToString(CultureInfo.InvariantCulture).Equals(q, StringComparison.Ordinal))
            .OrderBy(e => e.Id)
            .ToList();
    }

    private static BlockEntry[] Build()
    {
        var result = new BlockEntry[Count];
        for (int id = 0; id < Count; id++)
        {
            var known = Known.TryGetValue((ushort)id, out var k);
            string name = known ? k.Name : "Block_" + id.ToString("D3", CultureInfo.InvariantCulture);
            string label = known ? k.Label : "Блок #" + id.ToString(CultureInfo.InvariantCulture);
            string field = known && id is 72 ? "Container" : known && id is 79 ? "Spawner" : "None";
            result[id] = new BlockEntry((ushort)id, name, field, label);
        }
        return result;
    }
}
