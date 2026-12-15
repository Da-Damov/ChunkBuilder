using System.Globalization;
using System.Text;
using ChunkBuilder.Models;

namespace ChunkBuilder.Services;

/// <summary>
/// Общее текстовое представление Core-планов и результатов для UI. Формат файлов и
/// координатная математика остаются в Core; здесь только вывод уже готовых DTO.
/// </summary>
public static class PlanPreviewFormatter
{
    public static string Format(OperationPlanDto dto, IEnumerable<string>? warnings = null)
    {
        string bounds = dto.Blocks is null
            ? "—"
            : $"X {dto.Blocks.MinX}..{dto.Blocks.MaxX}, Y {dto.Blocks.MinY}..{dto.Blocks.MaxY}, Z {dto.Blocks.MinZ}..{dto.Blocks.MaxZ}";
        string hud = dto.Hud is null
            ? "—"
            : $"({dto.Hud.From.X}, {dto.Hud.From.Y}, {dto.Hud.From.Z}) .. ({dto.Hud.To.X}, {dto.Hud.To.Y}, {dto.Hud.To.Z})";

        return new[]
        {
            $"Операция: {dto.Type}; мир: {dto.WorldName}",
            $"Описание: {dto.Description}",
            $"Чанков: {dto.ChunkCount}; HUD: {hud}",
            $"Границы в блоках: {bounds}",
            $"Создать: {dto.Create.Length}, перезаписать: {dto.Overwrite.Length}, удалить: {dto.Delete.Length}, пропустить: {dto.Skip.Length}",
            FormatList("Предупреждения", warnings?.ToArray() ?? dto.Warnings),
            FormatList("Ошибки", dto.Errors)
        }.Aggregate((a, b) => a + "\n" + b);
    }

    public static string FormatList(string title, IReadOnlyList<string> items) =>
        items.Count == 0 ? title + ": —" : title + ":\n• " + string.Join("\n• ", items);

    /// <summary>Текстовый план освещения (relight) для карточки «Миры».</summary>
    public static string FormatRelight(RelightPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Освещение: sun=" + plan.Sun.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Чанков в диапазоне: " + plan.Planned.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("К обработке: " + plan.Processed.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine(plan.Limited
            ? $"Лимит: limited=true, limit={plan.Limit}, planned={plan.Planned}, processed={plan.Processed}"
            : $"Лимит: limited=false, planned={plan.Planned}, processed={plan.Processed}");
        sb.AppendLine("Перезаписать: " + plan.Overwrite.Count.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Пропустить: " + plan.Skip.Count.ToString(CultureInfo.InvariantCulture));
        AppendList(sb, "Предупреждения", plan.Warnings);
        AppendList(sb, "Ошибки", plan.Errors);
        return sb.ToString().TrimEnd();
    }

    private static void AppendList(StringBuilder sb, string title, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
            return;
        sb.AppendLine(title + ":");
        foreach (string item in items)
            sb.AppendLine("• " + item);
    }

    public static OperationReportUi ToReport(OperationResult result, IEnumerable<string> files) =>
        new(result.OperationType.Length == 0 ? "Операция" : result.OperationType,
            result.Status,
            result.Status,
            files.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct().ToList(),
            result.Warnings,
            result.Errors.Concat(result.NotWritten).Distinct().ToList(),
            result.BackupPath,
            result.OpId);
}
