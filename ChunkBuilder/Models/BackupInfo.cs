using System.Globalization;

namespace ChunkBuilder.Models;

/// <summary>Сведения о снимке мира для списка бэкапов.</summary>
public sealed record BackupInfo(
    string Path,
    string WorldName,
    DateTimeOffset CreatedAt,
    string Range,
    long SizeBytes,
    string OperationId)
{
    public string CreatedAtText => CreatedAt.ToString("dd.MM.yyyy HH:mm", CultureInfo.GetCultureInfo("ru-RU"));
}
