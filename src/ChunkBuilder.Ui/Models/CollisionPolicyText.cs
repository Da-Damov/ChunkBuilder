namespace ChunkBuilder.Models;

/// <summary>
/// Хранение политики конфликта в настройках Core: skip / replace / ask.
/// «ask» — решение UI: перед операцией пользователь выбирает replace или skip;
/// сам стратегический резолв (ask → безопасный fallback) выполняет Core через
/// BsBuildConflictOptions.ResolveAsk — Core является источником истины.
/// </summary>
public static class CollisionPolicyText
{
    public const string Skip = "skip";
    public const string Replace = "replace";
    public const string Ask = "ask";

    public static CollisionPolicy Parse(string? value) =>
        string.Equals(value, Skip, StringComparison.OrdinalIgnoreCase) ? CollisionPolicy.Skip
        : string.Equals(value, Ask, StringComparison.OrdinalIgnoreCase) ? CollisionPolicy.Ask
        : CollisionPolicy.Overwrite;

    public static string Format(CollisionPolicy policy) => policy switch
    {
        CollisionPolicy.Skip => Skip,
        CollisionPolicy.Ask => Ask,
        _ => Replace
    };
}
