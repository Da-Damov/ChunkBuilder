using System.Globalization;

namespace ChunkBuilder.Models;

/// <summary>Строка таблицы бэкапов: Coupled с Core BackupInfo, но с готовым текстом для UI.</summary>
public sealed record BackupRow(
    string OpId,
    string WorldName,
    DateTime CreatedUtc,
    string Range,
    long SizeBytes,
    string OperationType,
    string Status,
    string BackupPath)
{
    public string CreatedAtText => CreatedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.GetCultureInfo("ru-RU"));

    public string StatusText => Status switch
    {
        "ok" => "успех",
        "partial" => "частично",
        "cancelled" => "отмена",
        _ => "ошибка"
    };
}
