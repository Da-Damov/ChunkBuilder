using ChunkBuilder.Models;
using ChunkBuilder.Scripting;

namespace ChunkBuilder.Services;

/// <summary>
/// Тонкая UI-обвязка над <see cref="PresetService"/>: здесь остаётся только диалог разрешения
/// конфликта id и отображение черновика. Копирование, распаковка, экспорт и перенос папок
/// выполняются в ChunkBuilder.Scripting (<see cref="PresetService"/>).
/// </summary>
public sealed class PresetWorkspace
{
    readonly PresetPaths paths;
    readonly PresetService presets;

    public PresetWorkspace(PresetPaths paths, PresetService presets)
    {
        this.paths = paths ?? throw new ArgumentNullException(nameof(paths));
        this.presets = presets ?? throw new ArgumentNullException(nameof(presets));
    }

    public PresetPaths Paths => paths;

    // ---------------------------------------------------------------- import

    /// <summary>Импорт папки; конфликт id решает пользователь (пропустить/перезаписать/переименовать).</summary>
    public async Task<PresetImportResult> ImportFolderAsync(string sourceFolder,
        Func<string, Task<PresetConflictChoice>> askConflict)
    {
        ArgumentNullException.ThrowIfNull(askConflict);
        PresetImportResult result = presets.ImportFolder(sourceFolder);
        if (result.ConflictId == null)
            return result;
        PresetConflictChoice choice = await askConflict(result.ConflictId);
        return presets.ImportFolder(sourceFolder, Map(choice));
    }

    /// <summary>Импорт .zip-архива пресета (SAF-поток); конфликт id решает пользователь.</summary>
    public async Task<PresetImportResult> ImportArchiveAsync(Stream archive,
        Func<string, Task<PresetConflictChoice>> askConflict)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(askConflict);

        // Повтор после выбора конфликта требует перечитать архив: SAF-поток не всегда seekable.
        MemoryStream? buffered = null;
        try
        {
            Stream input = archive;
            if (!archive.CanSeek)
            {
                buffered = new MemoryStream();
                await archive.CopyToAsync(buffered);
                buffered.Position = 0;
                input = buffered;
            }

            PresetImportResult result = presets.ImportArchive(input);
            if (result.ConflictId == null)
                return result;
            PresetConflictChoice choice = await askConflict(result.ConflictId);
            input.Position = 0;
            return presets.ImportArchive(input, Map(choice));
        }
        finally
        {
            buffered?.Dispose();
        }
    }

    static PresetImportConflict Map(PresetConflictChoice choice) => choice switch
    {
        PresetConflictChoice.Skip => PresetImportConflict.Skip,
        PresetConflictChoice.Overwrite => PresetImportConflict.Overwrite,
        _ => PresetImportConflict.Rename
    };

    public string FreeId(string id) => presets.FreeId(id);

    // ---------------------------------------------------------------- draft

    /// <summary>Сохраняет черновик: id = manifest.id (или «draft»); возвращает запись папки.</summary>
    public PresetEntry SaveDraft(PresetManifest manifest)
        => SaveDraft(manifest, string.IsNullOrWhiteSpace(manifest.Id) ? "draft" : manifest.Id);

    /// <summary>Сохраняет черновик в <c>.draft/&lt;id&gt;/</c> и возвращает запись папки.</summary>
    public PresetEntry SaveDraft(PresetManifest manifest, string id)
    {
        PresetSaveResult result = presets.SaveDraft(manifest, id);
        PresetLoadResult? savedLoad = presets.LoadDraft(id);
        if (savedLoad is { } savedResult && savedResult.Entry is { } savedEntry)
            return savedEntry;
        return new PresetEntry
        {
            Id = id,
            Name = manifest.Name,
            Description = manifest.Description,
            Tags = manifest.Tags,
            Runtime = manifest.Runtime,
            Source = PresetSource.User,
            FolderPath = result.FolderPath,
            SchemaVersion = manifest.SchemaVersion
        };
    }

    /// <summary>«Сохранить как…»: черновик переносится в пользовательский корень под новым id.</summary>
    public PresetEntry? PromoteDraft(PresetManifest manifest, string newId, string newName,
        bool overwrite, out IReadOnlyList<PresetDiagnostic> diagnostics)
        => presets.PromoteDraft(manifest, newId, newName, overwrite, out diagnostics);

    /// <summary>«Сохранить как…» с указанием папки черновика: Promote переносит именно <c>.draft/&lt;draftId&gt;</c>.</summary>
    public PresetEntry? PromoteDraft(PresetManifest manifest, string draftId, string newId, string newName,
        bool overwrite, out IReadOnlyList<PresetDiagnostic> diagnostics)
        => presets.PromoteDraft(manifest, draftId, newId, newName, overwrite, out diagnostics);
}
