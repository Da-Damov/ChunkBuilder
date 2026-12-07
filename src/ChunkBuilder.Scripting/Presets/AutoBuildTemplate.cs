using System.Globalization;
using System.Text;

namespace ChunkBuilder.Scripting;

/// <summary>
/// Versioned source template of the wrapper module generated for a <c>build</c> node
/// (preset-format.md §7). The user never edits this code: the editor shows placement
/// fields and regenerates the wrapper on every save. The generated module is a regular
/// cubic script registered as <c>_preset/auto/&lt;layer.id&gt;.&lt;node.id&gt;</c>.
/// </summary>
public static class AutoBuildTemplateV1
{
    public const string Version = "v1";

    public const string Header = "# Сгенерировано редактором пресета";

    /// <summary>Name of the generated generator (also the module's only @generator).</summary>
    public const string GeneratorName = "place";

    /// <summary>Module path of the wrapper of one build node.</summary>
    public static string ModulePath(PresetLayer layer, PresetNode node)
        => "_preset/auto/" + layer.Id + "." + node.Id;

    public static string Render(PresetLayer layer, PresetNode node)
    {
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(node);
        BuildPlacement placement = node.Placement ?? new BuildPlacement();
        int[] offset = placement.Offset is { Length: 3 } ? placement.Offset : new[] { 16, 0, 16 };
        string build = Escape(node.Build ?? "");

        var text = new StringBuilder();
        text.AppendLine(Header);
        text.Append("@генератор(\"").Append(GeneratorName).Append("\", слой=\"")
            .Append(Escape(layer.Name)).Append("\", радиус=").Append(Int(placement.Radius)).AppendLine(")");
        text.Append("функция ").Append(GeneratorName).AppendLine("(чанк):");

        if (placement.Mode == BuildPlacementMode.Random)
        {
            text.Append("    если чанк.случайно(0, 99) >= ").Append(Int(placement.ChancePercent)).AppendLine(":");
            text.AppendLine("        вернуть");
        }

        text.Append("    x = ").AppendLine(Int(offset[0]));
        text.Append("    z = ").AppendLine(Int(offset[2]));
        text.Append("    y = ").AppendLine(Int(offset[1]));
        if (placement.Anchor == BuildAnchor.Surface)
        {
            text.AppendLine("    h = чанк.высота(x, z)");
            text.AppendLine("    если h >= 32:");
            text.AppendLine("        вернуть");
            text.AppendLine("    y = y + h");
        }

        text.Append("    если y < ").Append(Int(placement.MinY))
            .Append(" или y > ").Append(Int(placement.MaxY)).AppendLine(":");
        text.AppendLine("        вернуть");
        text.Append("    дом = постройка(\"").Append(build).AppendLine("\")");
        text.AppendLine("    чанк.вставить(дом, x, y, z)");
        text.AppendLine("    для сундук в дом.сундуки:");
        text.AppendLine("        параметр поз = сундук[\"позиция\"]");
        text.AppendLine("        чанк.сундук(x + поз[0], y + поз[1], z + поз[2], сундук[\"содержимое\"])");
        text.AppendLine("    для табличка в дом.таблички:");
        text.AppendLine("        параметр поз = табличка[\"позиция\"]");
        text.Append("        чанк.табличка(x + поз[0], y + поз[1], z + поз[2], табличка[\"текст\"])");
        return text.ToString();
    }

    static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Escapes a value for a double-quoted cubic string literal.</summary>
    public static string Escape(string? value) => (value ?? "")
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal)
        .Replace("\r", "", StringComparison.Ordinal);
}
