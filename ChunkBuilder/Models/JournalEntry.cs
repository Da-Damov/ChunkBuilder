namespace ChunkBuilder.Models;

/// <summary>Строка журнала операций на экране бэкапов.</summary>
public sealed record JournalEntry(string Time, string Operation, string Range, string Status);
