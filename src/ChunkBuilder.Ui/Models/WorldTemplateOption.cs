namespace ChunkBuilder.Models;

/// <summary>
/// Пункт выпадающего списка вкладки «Создать». Шаблоны приходят из Core
/// (WorldTemplatesService.ListTemplates); UI не выдумывает их значения. «Свой» — служебный
/// пункт без шаблона, поэтому помечен отдельным признаком, а не сравнивается по строке.
/// </summary>
public sealed record WorldTemplateOption(
    string Name, string Description, bool IsCustom = false, TemplateInfo? Core = null);
