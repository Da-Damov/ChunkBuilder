namespace ChunkBuilder.Models;

/// <summary>
/// Хранение политики конфликта в настройках Core: skip / replace / ask.
/// «ask» — решение UI: перед операцией пользователь выбирает replace или skip;
/// Core принимает только skip/replace, поэтому для планов ask подменяется безопасным skip.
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

    /// <summary>Пользователь просил спрашивать при каждом конфликте.</summary>
    public static bool IsAsk(string? value) =>
        string.Equals(value?.Trim(), Ask, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Политика для Core-плана: ask заменяется на безопасный skip, чтобы до вопроса
    /// ничего не перезаписывалось. Неизвестные значения сводятся к fallback.
    /// </summary>
    public static string ToPlanPolicy(string? stored, string fallback)
    {
        if (IsAsk(stored))
            return Skip;
        return BsBuildConflictOptions.IsValid(stored)
            ? stored!.Trim().ToLowerInvariant()
            : fallback;
    }
}
