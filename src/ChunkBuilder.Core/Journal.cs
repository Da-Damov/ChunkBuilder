using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder;

/// <summary>One line in data/journal.jsonl.</summary>
public sealed record JournalRecord(
    string OpId,
    DateTime TimeUtc,
    string Type,
    string World,
    List<string> Files,
    string? BackupPath,
    string Status);

/// <summary>Append-only operation journal. Line per operation, UTF-8, one JSON object each.</summary>
public static class Journal
{
    static readonly object Sync = new();

    static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static void Append(DataPaths paths, JournalRecord record)
    {
        if (paths is null)
            throw new ArgumentNullException(nameof(paths));

        paths.EnsureCreated();
        string line = JsonSerializer.Serialize(record, WriteOptions);
        lock (Sync)
        {
            using var stream = new FileStream(paths.JournalFile, FileMode.Append, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.WriteLine(line);
            writer.Flush();
            stream.Flush(true);
        }
    }

    public static List<JournalRecord> ReadAll(DataPaths paths)
    {
        var records = new List<JournalRecord>();
        if (!File.Exists(paths.JournalFile))
            return records;

        foreach (string line in File.ReadAllLines(paths.JournalFile))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                JournalRecord? record = JsonSerializer.Deserialize<JournalRecord>(line, ReadOptions);
                if (record != null)
                    records.Add(record);
            }
            catch (JsonException)
            {
                // A torn line from a hard kill: skip it, keep the rest.
            }
        }

        return records;
    }
}
