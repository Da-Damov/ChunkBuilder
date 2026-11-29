namespace ChunkBuilder.Models;

/// <summary>
/// Пункт выпадающего списка старого экрана создания мира. Единственная запись —
/// «Свой»: шаблоны должны прийти из Core WorldTemplatesService.ListTemplates(),
/// которого в текущем контракте нет. UI не выдумывает данные шаблонов.
/// </summary>
public sealed record WorldTemplateOption(string Name, string Description);
