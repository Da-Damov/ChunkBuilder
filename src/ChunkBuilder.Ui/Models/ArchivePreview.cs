using System.Globalization;

namespace ChunkBuilder.Models;

/// <summary>
/// UI-only projection of a validated .bsbuild manifest. The archive itself and the operation
/// plan stay in Core; this record only carries already-read values for the preview card.
/// </summary>
public sealed record ArchivePreview(
    string FileName,
    int FormatVersion,
    string OriginText,
    string SizeText,
    string CountsText,
    int CheckedFiles,
    long Bytes,
    IReadOnlyList<ArchiveFilePreviewRow> FormatRows,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors,
    string PlanText,
    string FullSha256Text = "")
{
    public bool Ok => Errors.Count == 0;

    public bool HasFullSha256 => FullSha256Text.Length > 0;

    public string VersionText => "v" + FormatVersion.ToString(CultureInfo.InvariantCulture);

    public string Sha256Text => "SHA256: проверен для "
        + CheckedFiles.ToString(CultureInfo.InvariantCulture) + " файлов";

    public string FilesText => "Файлов: " + CheckedFiles.ToString(CultureInfo.InvariantCulture)
        + " · " + Bytes.ToString(CultureInfo.InvariantCulture) + " байт";

    public string Summary => FileName + " · " + VersionText + " · " + OriginText + " · " + SizeText;
}

/// <summary>One manifest entry whose format differs from the default bs-code-5.</summary>
public sealed record ArchiveFilePreviewRow(string Path, string Format, string Sha256)
{
    public string Sha256Short => Sha256.Length <= 16 ? Sha256 : Sha256[..16] + "…";
}
