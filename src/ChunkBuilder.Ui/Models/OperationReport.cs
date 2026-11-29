using System.Globalization;

namespace ChunkBuilder.Models;

/// <summary>UI-отчёт по завершённой операции. Данные приходят из Core, форматирование — здесь.</summary>
public sealed record OperationReportUi(
    string Title,
    string Status,
    string Description,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors,
    string BackupPath,
    string OperationId)
{
    public bool Success => Status is "ok" or "dry-run" or "partial";

    public string BackupText => string.IsNullOrWhiteSpace(BackupPath)
        ? "Путь бэкапа: —"
        : "Путь бэкапа: " + BackupPath;

    public string StatusText => Status switch
    {
        "ok" => "успех",
        "dry-run" => "предпросмотр",
        "partial" => "частично",
        "cancelled" => "отмена",
        _ => "ошибка"
    };

    public string Summary => string.Format(
        CultureInfo.GetCultureInfo("ru-RU"),
        "{0}: {1}. Файлов: {2}.",
        Title,
        StatusText,
        Files.Count);
}
