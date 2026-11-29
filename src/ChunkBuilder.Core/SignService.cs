namespace ChunkBuilder;

public sealed record SignInfo(int WorldX, int WorldY, int WorldZ, string Text);

/// <summary>
/// UI/Core contract: list signs in world coordinates. Optional span filter is by chunk (>>5).
/// </summary>
public static class SignService
{
    public static List<SignInfo> ListSigns(string worldRoot, ChunkSpan? filter = null)
    {
        string path = SignFile.SignPath(worldRoot);
        if (!File.Exists(path))
            return new List<SignInfo>();

        SignReadResult read = SignFile.ReadFile(path);
        IEnumerable<SignEntry> entries = read.Signs;
        if (filter.HasValue)
        {
            ChunkSpan span = filter.Value;
            entries = entries.Where(e => SignFile.IsInsideSpan(e, span));
        }

        return entries
            .OrderBy(e => e.X).ThenBy(e => e.Y).ThenBy(e => e.Z).ThenBy(e => e.Text, StringComparer.Ordinal)
            .Select(e => new SignInfo(e.X, e.Y, e.Z, e.Text))
            .ToList();
    }
}
