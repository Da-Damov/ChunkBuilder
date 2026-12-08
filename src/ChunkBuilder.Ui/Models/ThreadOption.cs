namespace ChunkBuilder.Models;

/// <summary>Вариант числа потоков генерации: 0 = «Авто», иначе фиксированное число.</summary>
public sealed record ThreadOption(string Label, int Value);
