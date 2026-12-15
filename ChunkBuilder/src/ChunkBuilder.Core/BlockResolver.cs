using System.Globalization;

namespace ChunkBuilder;

/// <summary>
/// Resolves a block from free text (label, English name, field/type, numeric id or a
/// "Label (Name: X) (Type: Y) (ID: N)" title). Ported from MainForm.ResolveBlock with the
/// WinForms selection check removed.
/// </summary>
public static class BlockResolver
{
    public static BlockEntry? ResolveBlock(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0)
            return null;

        BlockEntry? byText = null;
        int textMatches = 0;
        BlockEntry? byName = null;
        int nameMatches = 0;
        foreach (BlockEntry entry in BlockCatalog.All)
        {
            if (string.Equals(entry.ToString(), text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Field, text, StringComparison.OrdinalIgnoreCase))
            {
                byText = entry;
                textMatches++;
            }

            if (string.Equals(entry.Name, text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Label, text, StringComparison.OrdinalIgnoreCase))
            {
                byName = entry;
                nameMatches++;
            }
        }

        if (textMatches == 1)
            return byText;
        if (nameMatches == 1)
            return byName;

        if (ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id))
            return FindId(id);

        string? idText = ValueAfter(text, "ID:");
        if (idText != null
            && ushort.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort taggedId)
            && FindId(taggedId) is BlockEntry byTaggedId)
            return byTaggedId;

        if (ValueAfter(text, "Type:") is string typeText && FindField(typeText) is BlockEntry byType)
            return byType;

        if (ValueAfter(text, "Name:") is string nameText && FindName(nameText) is BlockEntry byEnglish)
            return byEnglish;

        return null;
    }

    public static string? ValueAfter(string text, string marker)
    {
        int index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return null;

        string rest = text.Substring(index + marker.Length).Trim();
        int end = rest.IndexOf(')');
        if (end >= 0)
            rest = rest.Substring(0, end);
        rest = rest.Trim();
        return rest.Length == 0 ? null : rest;
    }

    public static BlockEntry? FindName(string name)
    {
        BlockEntry? found = null;
        foreach (BlockEntry entry in BlockCatalog.All)
        {
            if (!string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
                continue;
            if (found != null)
                return null;
            found = entry;
        }

        return found;
    }

    public static BlockEntry? FindField(string field)
    {
        BlockEntry? found = null;
        foreach (BlockEntry entry in BlockCatalog.All)
        {
            if (!string.Equals(entry.Field, field, StringComparison.OrdinalIgnoreCase))
                continue;
            if (found != null)
                return null;
            found = entry;
        }

        return found;
    }

    public static BlockEntry? FindId(ushort id)
    {
        foreach (BlockEntry entry in BlockCatalog.All)
        {
            if (entry.Id == id)
                return entry;
        }

        return null;
    }

    public static string CleanPath(string path) => path.Trim().Trim('"');
}
