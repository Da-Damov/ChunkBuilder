using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChunkBuilder;

public sealed class SignJsonEntry
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>signs.json for .bsbuild v2: world coordinates X,Y,Z.</summary>
public static class SignJson
{
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static byte[] Serialize(IReadOnlyList<SignEntry> signs)
    {
        var list = signs.Select(s => new SignJsonEntry { X = s.X, Y = s.Y, Z = s.Z, Text = s.Text }).ToList();
        return JsonSerializer.SerializeToUtf8Bytes(list, Options);
    }

    public static List<SignEntry>? TryDeserialize(byte[] bytes, out string? error)
    {
        error = null;
        try
        {
            List<SignJsonEntry>? list = JsonSerializer.Deserialize<List<SignJsonEntry>>(bytes, ReadOptions);
            if (list == null)
            {
                error = "signs.json пуст.";
                return null;
            }

            return list.Select(e => new SignEntry(e.X, e.Y, e.Z, e.Text ?? "")).ToList();
        }
        catch (JsonException ex)
        {
            error = "signs.json повреждён: " + ex.Message;
            return null;
        }
    }
}
