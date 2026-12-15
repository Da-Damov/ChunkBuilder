namespace ChunkBuilder.Models;

public sealed record JournalRow(string Time, string Operation, string Range, string Status)
{
    public string StatusText => Status switch
    {
        "ok" or "dry-run" => "успех",
        "partial" => "частично",
        "cancelled" => "отмена",
        _ => "ошибка"
    };
}
