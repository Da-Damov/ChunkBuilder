namespace ChunkBuilder.Models;

/// <summary>
/// Пункт выпадающего списка вкладки «Создать». Данные должен предоставлять Core
/// (WorldTemplatesService.ListTemplates); UI не выдумывает шаблоны. «Свой» — служебный
/// пункт без шаблона, поэтому помечен отдельным признаком, а не сравнивается по строке.
/// </summary>
public sealed record WorldTemplateOption(string Name, string Description, bool IsCustom = false);
