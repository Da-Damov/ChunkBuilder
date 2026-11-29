namespace ChunkBuilder.Models;

/// <summary>Пункт списка шаблонов из прототипа.</summary>
public sealed record WorldTemplateOption(string Id, string Name)
{
    public override string ToString() => Name;
}
