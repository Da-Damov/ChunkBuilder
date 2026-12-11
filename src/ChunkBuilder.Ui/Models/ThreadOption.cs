using System.Globalization;
using ChunkBuilder;

namespace ChunkBuilder.Models;

/// <summary>Вариант числа потоков генерации: 0 = «Все» (все доступные ядра), иначе фиксированное число.</summary>
public sealed record ThreadOption(string Label, int Value)
{
    /// <summary>
    /// Список «Все», 1, 2, … CPU. Верхняя граница — общая с Core: на Android не больше 4,
    /// на десктопе число доступных ядер.
    /// </summary>
    public static IReadOnlyList<ThreadOption> GenerationOptions()
    {
        var options = new List<ThreadOption> { new("Все", 0) };
        for (int i = 1; i <= GenerateOperation.MaxThreads; i++)
            options.Add(new ThreadOption(i.ToString(CultureInfo.InvariantCulture), i));
        return options;
    }
}
