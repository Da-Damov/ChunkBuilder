using System.IO.Compression;
using ChunkBuilder.Models;
using ChunkBuilder.Scripting;

namespace ChunkBuilder.Services;

/// <summary>Result of importing a preset folder/archive into the user root.</summary>
public sealed class PresetImportResult
{
    public PresetEntry? Entry { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
    public bool Ok => Entry != null && Diagnostics.All(d => d.Severity != PresetSeverity.Error);
}

/// <summary>
/// Файловая обвязка UI вокруг <see cref="PresetService"/>: импорт папки/архива в пользовательский
/// корень и перенос черновика. Формат preset.json и содержимое пресета не разбираются здесь:
/// чтение, проверка и запись идут через сервисы ChunkBuilder.Scripting.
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

    /// <summary>
    /// Импортирует папку пресета в пользовательский корень. Конфликт по id решает вызывающий
    /// (пропустить/перезаписать/переименовать); перезапись уводит старую папку в .trash.
    /// </summary>
    public async Task<PresetImportResult> ImportFolderAsync(string sourceFolder,
        Func<string, Task<PresetConflictChoice>> askConflict)
    {
        ArgumentNullException.ThrowIfNull(askConflict);
        var messages = new List<PresetDiagnostic>();
        if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.ManifestMissing, PresetSeverity.Error,
                "Папка пресета не найдена: " + sourceFolder));
            return new PresetImportResult { Diagnostics = messages };
        }

        PresetLoadResult source = PresetCatalog.LoadFolder(sourceFolder, PresetSource.User);
        messages.AddRange(source.Diagnostics);
        if (source.Manifest == null)
            return new PresetImportResult { Diagnostics = messages };

        string id = source.Manifest.Id ?? "";
        if (!PresetValidator.IdPattern.IsMatch(id))
        {
            id = SuggestId(Path.GetFileName(sourceFolder));
            source.Manifest.Id = id;
        }

        string name = string.IsNullOrWhiteSpace(source.Manifest.Name)
            ? Path.GetFileName(sourceFolder)
            : source.Manifest.Name;

        string target = Path.Combine(paths.UserRoot, id);
        if (Directory.Exists(target))
        {
            PresetConflictChoice choice = await askConflict(id);
            if (choice == PresetConflictChoice.Skip)
                return new PresetImportResult { Diagnostics = messages };
            if (choice == PresetConflictChoice.Overwrite)
            {
                var existing = PresetCatalog.LoadFolder(target, PresetSource.User).Entry;
                if (!presets.Delete(existing, out string error))
                {
                    messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                        "Не удалось убрать старый пресет: " + error, target));
                    return new PresetImportResult { Diagnostics = messages };
                }
            }
            else
            {
                id = FreeId(id);
            }
        }

        PresetEntry? imported = presets.Duplicate(source.Entry, id, name, out IReadOnlyList<PresetDiagnostic> copy);
        messages.AddRange(copy);
        return new PresetImportResult { Entry = imported, Diagnostics = messages };
    }

    /// <summary>Распаковывает .zip пресета в промежуточную папку и импортирует её.</summary>
    public async Task<PresetImportResult> ImportArchiveAsync(Stream archive,
        Func<string, Task<PresetConflictChoice>> askConflict)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var messages = new List<PresetDiagnostic>();
        string staging = WorldWorkspace.CreatePresetImportRoot("Archive");
        try
        {
            using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.EndsWith('/'))
                        continue;
                    if (!PresetPaths.TryResolveInside(staging, name, out string target, out string error))
                    {
                        messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid,
                            PresetSeverity.Warning, "Запись архива пропущена: " + error, name));
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using Stream input = entry.Open();
                    AtomicFile.WriteFrom(target, input);
                }
            }

            string? presetFolder = FindPresetFolder(staging);
            if (presetFolder == null)
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.ManifestMissing, PresetSeverity.Error,
                    "В архиве нет папки с preset.json.", staging));
                return new PresetImportResult { Diagnostics = messages };
            }

            PresetImportResult imported = await ImportFolderAsync(presetFolder, askConflict);
            return new PresetImportResult
            {
                Entry = imported.Entry,
                Diagnostics = messages.Concat(imported.Diagnostics).ToList()
            };
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException
                                          or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.JsonInvalid, PresetSeverity.Error,
                "Архив не читается: " + exception.Message));
            return new PresetImportResult { Diagnostics = messages };
        }
    }

    /// <summary>Корень архива или единственная вложенная папка с preset.json.</summary>
    static string? FindPresetFolder(string root)
    {
        if (File.Exists(Path.Combine(root, PresetJson.FileName)))
            return root;
        string? found = null;
        foreach (string folder in Directory.EnumerateDirectories(root))
        {
            if (!File.Exists(Path.Combine(folder, PresetJson.FileName)))
                continue;
            if (found != null)
                return null; // несколько пресетов в архиве: не угадываем
            found = folder;
        }

        return found;
    }

    /// <summary>Свободный id: surface-copy, surface-copy-2, ...</summary>
    public string FreeId(string id)
    {
        string baseId = !string.IsNullOrEmpty(id) && PresetValidator.IdPattern.IsMatch(id) ? id : "preset";
        string candidate = baseId + "-copy";
        for (int i = 2; Directory.Exists(Path.Combine(paths.UserRoot, candidate)); i++)
            candidate = baseId + "-copy-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return candidate;
    }

    static string SuggestId(string folderName)
    {
        string text = (folderName ?? "").Trim().ToLowerInvariant();
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
        string result = builder.ToString().Trim('-', '.', '_');
        if (result.Length == 0 || !char.IsAsciiLetterOrDigit(result[0]))
            result = "preset-" + result;
        return result.Length > 64 ? result[..64] : result;
    }

    // ---------------------------------------------------------------- draft

    /// <summary>Сохраняет черновик и возвращает его как запись каталога (без индексации в списке).</summary>
    public PresetEntry SaveDraft(PresetManifest manifest)
    {
        presets.SaveDraft(manifest);
        return new PresetEntry
        {
            Id = manifest.Id,
            Name = manifest.Name,
            Description = manifest.Description,
            Tags = manifest.Tags,
            Runtime = manifest.Runtime,
            Source = PresetSource.User,
            FolderPath = paths.DraftDir,
            SchemaVersion = manifest.SchemaVersion
        };
    }

    /// <summary>Переносит черновик в пользовательский корень под новым id (атомарно на уровне папки).</summary>
    public PresetEntry? PromoteDraft(PresetManifest manifest, string newId, string newName,
        bool overwrite, out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var messages = new List<PresetDiagnostic>();
        string id = newId ?? "";
        if (!PresetValidator.IdPattern.IsMatch(id))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.IdInvalid, PresetSeverity.Error,
                "id должен соответствовать ^[a-z0-9][a-z0-9._-]{0,63}$: «" + newId + "»."));
            diagnostics = messages;
            return null;
        }

        string target = Path.Combine(paths.UserRoot, id);
        if (Directory.Exists(target))
        {
            if (!overwrite)
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.IdDuplicate, PresetSeverity.Error,
                    "Пресет с таким id уже есть: " + newId, target));
                diagnostics = messages;
                return null;
            }

            var existing = PresetCatalog.LoadFolder(target, PresetSource.User).Entry;
            if (!presets.Delete(existing, out string error))
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                    "Не удалось убрать старый пресет: " + error, target));
                diagnostics = messages;
                return null;
            }
        }

        manifest.Id = id;
        if (!string.IsNullOrWhiteSpace(newName))
            manifest.Name = newName;
        presets.SaveDraft(manifest);

        // Черновик и пользовательские пресеты лежат на одном томе (data-root): перенос папки
        // атомарен, ассеты не копируются и не теряются.
        try
        {
            Directory.Move(paths.DraftDir, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                "Черновик не перенесён: " + exception.Message, target));
            diagnostics = messages;
            return null;
        }

        PresetLoadResult promoted = PresetCatalog.LoadFolder(target, PresetSource.User);
        messages.AddRange(promoted.Diagnostics);
        diagnostics = messages;
        return promoted.Entry;
    }
}
