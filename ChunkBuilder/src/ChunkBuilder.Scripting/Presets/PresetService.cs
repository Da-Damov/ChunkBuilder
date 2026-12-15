using System.IO.Compression;
using System.Text;

namespace ChunkBuilder.Scripting;

/// <summary>Result of writing preset.json.</summary>
public sealed class PresetSaveResult
{
    public string FolderPath { get; init; } = "";
    public string ManifestPath { get; init; } = "";
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
    public bool Ok => Diagnostics.All(d => d.Severity != PresetSeverity.Error);
}

/// <summary>What to do when an imported preset id already exists in the user root.</summary>
public enum PresetImportConflict
{
    /// <summary>Change nothing and return <see cref="PresetImportResult.ConflictId"/> to the caller.</summary>
    Ask,
    Skip,
    Overwrite,
    Rename
}

/// <summary>Result of importing a preset folder/archive into the user root.</summary>
public sealed class PresetImportResult
{
    public PresetEntry? Entry { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();

    /// <summary>Set when the id already exists and the caller has to choose a conflict policy.</summary>
    public string? ConflictId { get; init; }

    public bool Ok => Entry != null && Diagnostics.All(d => d.Severity != PresetSeverity.Error);
}

/// <summary>Result of exporting a preset folder to .zip.</summary>
public sealed class PresetExportResult
{
    public string OutPath { get; init; } = "";
    public int Files { get; init; }
    public long Bytes { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
    public bool Ok => Diagnostics.All(d => d.Severity != PresetSeverity.Error);
}

/// <summary>
/// Editing operations on preset folders (preset-format.md §2, §11): load, save, duplicate,
/// delete into .trash, draft and .cubic read/write. Built-in presets are never written:
/// saving and script edits go to the user root (or the draft folder).
/// </summary>
public sealed class PresetService
{
    readonly PresetPaths paths;

    public PresetService(PresetPaths paths)
    {
        this.paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public PresetPaths Paths => paths;

    public string DraftFolder => paths.DraftDir;

    public PresetSource SourceOf(string folder)
    {
        string full = Path.GetFullPath(folder);
        return PresetPaths.IsInside(paths.UserRoot, full) || PresetPaths.IsInside(paths.DraftDir, full)
            ? PresetSource.User
            : PresetSource.BuiltIn;
    }

    public PresetLoadResult Load(string folder) => PresetCatalog.LoadFolder(folder, SourceOf(folder));

    // ---------------------------------------------------------------- save

    /// <summary>Writes preset.json under the user root (folder name defaults to the preset id).</summary>
    public PresetSaveResult Save(PresetManifest manifest, string? folderName = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        string name = folderName ?? manifest.Id;
        var messages = new List<PresetDiagnostic>();
        string folder = "";
        string? nameError = IsPlainFolderName(name)
            ? null
            : "Имя папки пресета не должно содержать разделителей: " + name;
        if (nameError == null
            && !PresetPaths.TryResolveInside(paths.UserRoot, name, out folder, out string pathError))
        {
            nameError = pathError;
        }

        if (nameError != null)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                nameError, paths.UserRoot));
            return new PresetSaveResult { Diagnostics = messages };
        }

        Directory.CreateDirectory(folder);
        if (manifest.SchemaVersion <= 0)
            manifest.SchemaVersion = PresetManifest.CurrentSchemaVersion;
        string manifestPath = Path.Combine(folder, PresetJson.FileName);
        PresetJson.Save(manifestPath, manifest);
        PresetSchemas.WriteTo(folder);
        PresetLoadResult reloaded = PresetLoader.Load(folder, PresetSource.User);
        return new PresetSaveResult
        {
            FolderPath = folder,
            ManifestPath = manifestPath,
            Diagnostics = reloaded.Diagnostics
        };
    }

    static bool IsPlainFolderName(string name)
        => !string.IsNullOrWhiteSpace(name)
           && name is not "." and not ".."
           && !name.Contains('/', StringComparison.Ordinal)
           && !name.Contains('\\', StringComparison.Ordinal);

    static void TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left for the user to clean up; the error is already reported.
        }
    }

    // ---------------------------------------------------------------- duplicate / delete

    /// <summary>Copies a preset (built-in included) into the user root under a new id.</summary>
    public PresetEntry? Duplicate(PresetEntry source, string newId, string newName,
        out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(source);
        var messages = new List<PresetDiagnostic>();
        if (!PresetValidator.IdPattern.IsMatch(newId ?? ""))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.IdInvalid, PresetSeverity.Error,
                "Новый id не по шаблону: «" + newId + "»."));
            diagnostics = messages;
            return null;
        }

        if (!PresetPaths.TryResolveInside(paths.UserRoot, newId, out string target, out string error))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error, error));
            diagnostics = messages;
            return null;
        }

        if (Directory.Exists(target))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.IdDuplicate, PresetSeverity.Error,
                "Пресет с таким id уже есть в пользовательском корне: " + newId, target));
            diagnostics = messages;
            return null;
        }

        string sourceFolder = Path.GetFullPath(source.FolderPath);
        try
        {
            foreach (string file in PresetPaths.EnumerateFiles(sourceFolder))
            {
                string relative = Path.GetRelativePath(sourceFolder, file);
                if (!PresetPaths.TryResolveInside(sourceFolder, relative, out string full, out error))
                {
                    messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Warning,
                        "Файл пропущен при копировании: " + error, file));
                    continue;
                }

                string destination = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(full, destination, overwrite: false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                "Копирование пресета не удалось: " + exception.Message, target));
            TryDeleteFolder(target);
            diagnostics = messages;
            return null;
        }

        PresetLoadResult copied = Load(target);
        if (copied.Manifest == null)
        {
            messages.AddRange(copied.Diagnostics);
            diagnostics = messages;
            return null;
        }

        copied.Manifest.Id = newId ?? "";
        if (!string.IsNullOrWhiteSpace(newName))
            copied.Manifest.Name = newName;
        PresetJson.Save(Path.Combine(target, PresetJson.FileName), copied.Manifest);
        PresetSchemas.WriteTo(target);

        diagnostics = messages;
        return Load(target).Entry;
    }

    /// <summary>Moves a user preset folder into .trash; built-in presets are refused.</summary>
    public bool Delete(PresetEntry entry, out string error)
    {
        ArgumentNullException.ThrowIfNull(entry);
        error = "";
        string full;
        try
        {
            full = Path.GetFullPath(entry.FolderPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Некорректный путь пресета: " + exception.Message;
            return false;
        }

        if (!PresetPaths.IsInside(paths.UserRoot, full))
        {
            error = "Встроенный или чужой пресет нельзя удалить: " + entry.FolderPath;
            return false;
        }

        if (!Directory.Exists(full))
        {
            error = "Папка пресета не найдена: " + entry.FolderPath;
            return false;
        }

        Directory.CreateDirectory(paths.TrashDir);
        string name = Path.GetFileName(full);
        string target = Path.Combine(paths.TrashDir, name);
        int suffix = 1;
        while (Directory.Exists(target) || File.Exists(target))
            target = Path.Combine(paths.TrashDir, name + "." + suffix++);
        Directory.Move(full, target);
        return true;
    }

    // ---------------------------------------------------------------- scripts

    public string? ReadScript(string presetFolder, string relativePath,
        out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        var messages = new List<PresetDiagnostic>();
        if (!PresetPaths.TryResolveInside(presetFolder, relativePath, out string full, out string error))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error, error));
            diagnostics = messages;
            return null;
        }

        if (!File.Exists(full))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FileMissing, PresetSeverity.Error,
                "Скрипт не найден: " + relativePath, full));
            diagnostics = messages;
            return null;
        }

        try
        {
            string text = File.ReadAllText(full, Encoding.UTF8);
            diagnostics = messages;
            return text;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                "Не удалось прочитать скрипт: " + exception.Message, full));
            diagnostics = messages;
            return null;
        }
    }

    /// <summary>Writes one .cubic module. Only the user root and the draft folder are writable.</summary>
    public bool WriteScript(string presetFolder, string relativePath, string text,
        out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        var messages = new List<PresetDiagnostic>();
        if (!TryGetWritableFolder(presetFolder, messages, out string folder))
        {
            diagnostics = messages;
            return false;
        }

        if (!PresetPaths.TryResolveInside(folder, relativePath, out string full, out string error))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error, error));
            diagnostics = messages;
            return false;
        }

        if (!full.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                "Модуль должен быть .cubic: " + relativePath, full));
            diagnostics = messages;
            return false;
        }

        AtomicFile.WriteAllBytes(full, new UTF8Encoding(false).GetBytes(text ?? ""));
        diagnostics = messages;
        return true;
    }

    /// <summary>Only the user root and the draft folder are writable; built-in presets are read-only.</summary>
    bool TryGetWritableFolder(string presetFolder, List<PresetDiagnostic> messages, out string folder)
    {
        folder = "";
        try
        {
            folder = Path.GetFullPath(presetFolder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Некорректный путь пресета: " + exception.Message));
            return false;
        }

        if (!PresetPaths.IsInside(paths.UserRoot, folder) && !PresetPaths.IsInside(paths.DraftDir, folder))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Встроенный пресет только для чтения: " + presetFolder));
            return false;
        }

        return true;
    }

    /// <summary>Relative .cubic/.bsbuild files of a preset folder in ordinal order.</summary>
    public IReadOnlyList<string> ListFiles(string presetFolder)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(presetFolder))
            return result;

        string root;
        try
        {
            root = Path.GetFullPath(presetFolder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return result;
        }

        if (!Directory.Exists(root))
            return result;
        foreach (string file in PresetPaths.EnumerateFiles(root))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".bsbuild", StringComparison.OrdinalIgnoreCase))
                result.Add(relative);
        }

        return result;
    }

    public bool Exists(string presetFolder, string relativePath)
        => PresetPaths.TryResolveInside(presetFolder, relativePath, out string full, out _)
           && File.Exists(full);

    public bool UserPresetExists(string id)
        => PresetPaths.TryResolveInside(paths.UserRoot, id, out string full, out _)
           && Directory.Exists(full);

    /// <summary>Copies an external .bsbuild into builds/ of a writable preset.</summary>
    public bool ImportBuild(string presetFolder, string sourceFile, out string? relativePath,
        out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        relativePath = null;
        var messages = new List<PresetDiagnostic>();
        if (!TryGetWritableFolder(presetFolder, messages, out string folder))
        {
            diagnostics = messages;
            return false;
        }

        if (string.IsNullOrWhiteSpace(sourceFile) || !File.Exists(sourceFile))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FileMissing, PresetSeverity.Error,
                "Файл постройки не найден: " + (sourceFile ?? "")));
            diagnostics = messages;
            return false;
        }

        string name = Path.GetFileName(sourceFile);
        if (!name.EndsWith(".bsbuild", StringComparison.OrdinalIgnoreCase))
            name += ".bsbuild";
        string relative = "builds/" + name;
        if (!PresetPaths.TryResolveInside(folder, relative, out string target, out string error))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error, error));
            diagnostics = messages;
            return false;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(sourceFile, target, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                "Постройка не скопирована: " + exception.Message, target));
            diagnostics = messages;
            return false;
        }

        relativePath = relative;
        diagnostics = messages;
        return true;
    }

    /// <summary>Reads an external .cubic and writes it into scripts/ of a writable preset.</summary>
    public bool ImportScript(string presetFolder, string sourceFile, out string? relativePath,
        out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        relativePath = null;
        var messages = new List<PresetDiagnostic>();
        if (string.IsNullOrWhiteSpace(sourceFile) || !File.Exists(sourceFile))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FileMissing, PresetSeverity.Error,
                "Файл скрипта не найден: " + (sourceFile ?? "")));
            diagnostics = messages;
            return false;
        }

        string text;
        try
        {
            text = File.ReadAllText(sourceFile, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                "Файл скрипта не прочитан: " + exception.Message, sourceFile));
            diagnostics = messages;
            return false;
        }

        string name = Path.GetFileName(sourceFile);
        if (!name.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
            name += ".cubic";
        string relative = "scripts/" + name;
        if (!WriteScript(presetFolder, relative, text, out diagnostics))
            return false;
        relativePath = relative;
        return true;
    }

    // ---------------------------------------------------------------- import / export

    /// <summary>Staging folder of archive imports (cleaned before and after every import).</summary>
    public string ImportStagingDir => Path.Combine(paths.DataRoot, ".import");

    /// <summary>Upper bound of an unpacked preset archive.</summary>
    public const long MaxArchiveBytes = 512L * 1024 * 1024;

    /// <summary>Upper bound of files inside one preset archive (protects against inode exhaustion).</summary>
    public const int MaxArchiveEntries = 10000;

    /// <summary>
    /// Imports a preset folder into the user root. All copying is done here; the conflict
    /// policy is the caller's decision (<see cref="PresetImportConflict.Ask"/> returns the id).
    /// </summary>
    public PresetImportResult ImportFolder(string sourceFolder,
        PresetImportConflict conflict = PresetImportConflict.Ask)
    {
        var messages = new List<PresetDiagnostic>();
        if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.ManifestMissing, PresetSeverity.Error,
                "Папка пресета не найдена: " + sourceFolder));
            return new PresetImportResult { Diagnostics = messages };
        }

        string sourceFull = Path.GetFullPath(sourceFolder);
        PresetLoadResult source = PresetCatalog.LoadFolder(sourceFull, PresetSource.User);
        messages.AddRange(source.Diagnostics);
        if (source.Manifest == null)
            return new PresetImportResult { Diagnostics = messages };

        string id = source.Manifest.Id ?? "";
        if (!PresetValidator.IdPattern.IsMatch(id))
            id = SuggestId(Path.GetFileName(sourceFull));
        string name = string.IsNullOrWhiteSpace(source.Manifest.Name)
            ? Path.GetFileName(sourceFull)
            : source.Manifest.Name;

        if (!PresetPaths.TryResolveInside(paths.UserRoot, id, out string target, out string error))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error, error,
                paths.UserRoot));
            return new PresetImportResult { Diagnostics = messages };
        }

        if (string.Equals(sourceFull, target, StringComparison.Ordinal)
            || PresetPaths.IsInside(target, sourceFull))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Источник импорта совпадает с целью или лежит внутри неё: " + sourceFolder, target));
            return new PresetImportResult { Diagnostics = messages };
        }

        if (Directory.Exists(target))
        {
            switch (conflict)
            {
                case PresetImportConflict.Ask:
                    return new PresetImportResult { ConflictId = id, Diagnostics = messages };
                case PresetImportConflict.Skip:
                    return new PresetImportResult { Diagnostics = messages };
                case PresetImportConflict.Overwrite:
                {
                    PresetEntry existing = PresetCatalog.LoadFolder(target, PresetSource.User).Entry;
                    if (!Delete(existing, out error))
                    {
                        messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                            "Не удалось убрать старый пресет: " + error, target));
                        return new PresetImportResult { Diagnostics = messages };
                    }

                    break;
                }

                default:
                    id = FreeId(id);
                    if (!PresetPaths.TryResolveInside(paths.UserRoot, id, out target, out error))
                    {
                        messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                            error, paths.UserRoot));
                        return new PresetImportResult { Diagnostics = messages };
                    }

                    break;
            }
        }

        PresetEntry? imported = Duplicate(source.Entry, id, name, out IReadOnlyList<PresetDiagnostic> copied);
        messages.AddRange(copied);
        return new PresetImportResult { Entry = imported, Diagnostics = messages };
    }

    /// <summary>Unpacks a preset .zip into a staging folder and imports the preset inside it.</summary>
    public PresetImportResult ImportArchive(Stream archive,
        PresetImportConflict conflict = PresetImportConflict.Ask)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var messages = new List<PresetDiagnostic>();
        string staging = ImportStagingDir;
        try
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);

            using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
            {
                long total = 0;
                int entries = 0;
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

                    if (++entries > MaxArchiveEntries)
                    {
                        messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                            "В архиве больше " + MaxArchiveEntries + " файлов.", staging));
                        return new PresetImportResult { Diagnostics = messages };
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using Stream input = entry.Open();
                    try
                    {
                        // Count the bytes actually decompressed, not the length declared in the zip header.
                        total += AtomicFile.WriteFrom(target, input, MaxArchiveBytes - total);
                    }
                    catch (InvalidDataException)
                    {
                        messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                            "Архив больше лимита " + MaxArchiveBytes + " байт.", staging));
                        return new PresetImportResult { Diagnostics = messages };
                    }
                }
            }

            string? presetFolder = FindPresetFolder(staging);
            if (presetFolder == null)
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.ManifestMissing, PresetSeverity.Error,
                    "В архиве нет папки с preset.json.", staging));
                return new PresetImportResult { Diagnostics = messages };
            }

            PresetImportResult imported = ImportFolder(presetFolder, conflict);
            return new PresetImportResult
            {
                Entry = imported.Entry,
                ConflictId = imported.ConflictId,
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
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Left for the next import / startup cleanup.
            }
        }
    }

    /// <summary>Root of the archive or the single nested folder that has preset.json.</summary>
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
                return null; // several presets: do not guess
            found = folder;
        }

        return found;
    }

    /// <summary>Exports a preset folder to a deterministic .zip (ordinal file order, fixed timestamps).</summary>
    public PresetExportResult Export(PresetEntry entry, string destinationArchive)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(destinationArchive))
        {
            return new PresetExportResult
            {
                Diagnostics = new[]
                {
                    new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                        "Не задан путь архива.")
                }
            };
        }

        string full = Path.GetFullPath(destinationArchive);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + AtomicFile.TempSuffix;
        try
        {
            PresetExportResult inner;
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                inner = Export(entry, stream);
            }

            if (!inner.Ok)
                return inner;
            File.Move(temp, full, overwrite: true);
            return new PresetExportResult
            {
                OutPath = full,
                Files = inner.Files,
                Bytes = inner.Bytes,
                Diagnostics = inner.Diagnostics
            };
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    /// <summary>Writes the preset zip into an open stream (the stream stays open).</summary>
    public PresetExportResult Export(PresetEntry entry, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(destination);
        var messages = new List<PresetDiagnostic>();
        string folder;
        try
        {
            folder = Path.GetFullPath(entry.FolderPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Некорректный путь пресета: " + exception.Message));
            return new PresetExportResult { Diagnostics = messages };
        }

        if (!Directory.Exists(folder))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.ManifestMissing, PresetSeverity.Error,
                "Папка пресета не найдена: " + entry.FolderPath, folder));
            return new PresetExportResult { Diagnostics = messages };
        }

        // 1980-01-01 is the minimum of the zip format and keeps exports byte-identical.
        var stamp = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        int files = 0;
        long bytes = 0;
        using (var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in PresetPaths.EnumerateFiles(folder))
            {
                string relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                if (!PresetPaths.TryResolveInside(folder, relative, out string full, out string error))
                {
                    messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid,
                        PresetSeverity.Warning, "Файл пропущен при экспорте: " + error, file));
                    continue;
                }

                byte[] content = File.ReadAllBytes(full);
                ZipArchiveEntry zipEntry = zip.CreateEntry(relative, CompressionLevel.Optimal);
                zipEntry.LastWriteTime = stamp;
                using Stream output = zipEntry.Open();
                output.Write(content, 0, content.Length);
                files++;
                bytes += content.Length;
            }
        }

        if (files == 0)
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.Empty, PresetSeverity.Error,
                "В пресете нет файлов для экспорта.", folder));
        return new PresetExportResult { Files = files, Bytes = bytes, Diagnostics = messages };
    }

    /// <summary>Free id in the user root: surface-copy, surface-copy-2, ... (files and folders alike).</summary>
    public string FreeId(string id)
    {
        string baseId = !string.IsNullOrEmpty(id) && PresetValidator.IdPattern.IsMatch(id) ? id : "preset";
        string candidate = baseId + "-copy";
        for (int i = 2; UserEntryExists(candidate); i++)
            candidate = baseId + "-copy-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return candidate;
    }

    /// <summary>A file or a folder in the user root already uses this name.</summary>
    bool UserEntryExists(string name)
    {
        if (!PresetPaths.TryResolveInside(paths.UserRoot, name, out string full, out _))
            return true;
        return Directory.Exists(full) || File.Exists(full);
    }

    static string SuggestId(string folderName)
    {
        string text = (folderName ?? "").Trim().ToLowerInvariant();
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
        string result = builder.ToString().Trim('-', '.', '_');
        if (result.Length == 0 || !char.IsAsciiLetterOrDigit(result[0]))
            result = "preset-" + result;
        return result.Length > 64 ? result[..64] : result;
    }

    // ---------------------------------------------------------------- names

    /// <summary>
    /// Case-insensitive preset name lookup across the built-in root, the user root and the
    /// drafts (preset-format.md §11). <paramref name="exceptId"/> skips the preset being renamed.
    /// </summary>
    public bool NameExists(string name, string? exceptId = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        string wanted = name.Trim();
        foreach (string root in new[] { paths.UserRoot, paths.BuiltInRoot })
        {
            foreach (string folder in EnumeratePresetFolders(root))
            {
                if (string.Equals(Path.GetFileName(folder), exceptId, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!PresetJson.TryReadManifest(Path.Combine(folder, PresetJson.FileName),
                        out PresetManifest? manifest, out _)
                    || manifest == null)
                {
                    continue;
                }

                if (string.Equals(manifest.Id, exceptId, StringComparison.OrdinalIgnoreCase))
                    continue;
                string candidate = string.IsNullOrWhiteSpace(manifest.Name)
                    ? Path.GetFileName(folder)
                    : manifest.Name;
                if (string.Equals(candidate.Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        foreach (PresetDraftInfo draft in ListDrafts())
        {
            if (string.Equals(draft.Id, exceptId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.Equals(draft.Name.Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>First free «Имя-0001»… name; the four-digit suffix grows past 9999 if needed.</summary>
    public string FreeName(string name)
    {
        string baseName = string.IsNullOrWhiteSpace(name) ? "Пресет" : name.Trim();
        for (int i = 1; ; i++)
        {
            string candidate = baseName + "-"
                + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
            if (!NameExists(candidate))
                return candidate;
        }
    }

    static IReadOnlyList<string> EnumeratePresetFolders(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return Array.Empty<string>();
        try
        {
            return Directory.EnumerateDirectories(root)
                .Where(folder => !Path.GetFileName(folder).StartsWith('.'))
                .Where(folder => File.Exists(Path.Combine(folder, PresetJson.FileName)))
                .OrderBy(folder => folder, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    // ---------------------------------------------------------------- drafts

    /// <summary>Draft folder of one id: &lt;data-root&gt;/.draft/&lt;id&gt;; empty when the id is not a plain name.</summary>
    public string DraftPath(string id)
    {
        if (!IsPlainFolderName(id))
            return "";
        return PresetPaths.TryResolveInside(paths.DraftDir, id, out string full, out _) ? full : "";
    }

    /// <summary>Free draft folder id: draft, draft-2, draft-3, ...</summary>
    public string FreeDraftId(string id)
    {
        string baseId = !string.IsNullOrWhiteSpace(id) && PresetValidator.IdPattern.IsMatch(id) ? id : "draft";
        for (int i = 1; ; i++)
        {
            string candidate = i == 1
                ? baseId
                : baseId + "-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string folder = DraftPath(candidate);
            if (folder.Length > 0 && !Directory.Exists(folder) && !File.Exists(folder))
                return candidate;
        }
    }

    /// <summary>
    /// Moves the legacy single &lt;data-root&gt;/.draft/preset.json (and its assets) into
    /// .draft/&lt;id&gt;/. Idempotent; a failure is a diagnostic, never an exception
    /// (preset-format.md §11).
    /// </summary>
    public IReadOnlyList<PresetDiagnostic> MigrateDraftFolders()
    {
        var messages = new List<PresetDiagnostic>();
        string legacy = Path.Combine(paths.DraftDir, PresetJson.FileName);
        if (!File.Exists(legacy))
            return messages;

        string id = "draft";
        if (PresetJson.TryReadManifest(legacy, out PresetManifest? manifest, out _)
            && manifest != null && PresetValidator.IdPattern.IsMatch(manifest.Id ?? ""))
        {
            id = manifest.Id ?? "draft";
            if (id.Length == 0)
                id = "draft";
        }

        string folder = DraftPath(id);
        if (folder.Length == 0)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.DraftMigration, PresetSeverity.Warning,
                "Старый одиночный черновик не перенесён: некорректный id «" + id + "».", legacy));
            return messages;
        }

        if (Directory.Exists(folder))
            folder = DraftPath(FreeDraftId(id));

        try
        {
            Directory.CreateDirectory(folder);
            File.Move(legacy, Path.Combine(folder, PresetJson.FileName), overwrite: true);

            // Assets of the old layout lived directly under .draft; other draft folders stay.
            foreach (string entry in Directory.EnumerateFileSystemEntries(paths.DraftDir).ToList())
            {
                if (string.Equals(Path.GetFullPath(entry), Path.GetFullPath(folder), StringComparison.Ordinal))
                    continue;
                if (Directory.Exists(entry) && File.Exists(Path.Combine(entry, PresetJson.FileName)))
                    continue;

                string name = Path.GetFileName(entry);
                string target = Path.Combine(folder, name);
                if (Directory.Exists(target) || File.Exists(target))
                {
                    messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.DraftMigration, PresetSeverity.Warning,
                        "Ассет старого черновика не перенесён (уже есть в папке): " + name, entry));
                    continue;
                }

                if (Directory.Exists(entry))
                    Directory.Move(entry, target);
                else
                    File.Move(entry, target);
            }

            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.DraftMigration, PresetSeverity.Warning,
                "Старый черновик перенесён в .draft/" + Path.GetFileName(folder) + "/.", folder));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.DraftMigration, PresetSeverity.Warning,
                "Старый черновик не перенесён: " + exception.Message, legacy));
        }

        return messages;
    }

    public IReadOnlyList<PresetDraftInfo> ListDrafts() => ListDrafts(out _);

    /// <summary>All draft folders, newest first. Legacy single-file drafts are migrated first.</summary>
    public IReadOnlyList<PresetDraftInfo> ListDrafts(out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        var messages = new List<PresetDiagnostic>();
        var result = new List<PresetDraftInfo>();
        if (!Directory.Exists(paths.DraftDir))
        {
            diagnostics = messages;
            return result;
        }

        messages.AddRange(MigrateDraftFolders());
        foreach (string folder in EnumeratePresetFolders(paths.DraftDir))
        {
            string manifestPath = Path.Combine(folder, PresetJson.FileName);
            PresetLoadResult load = PresetLoader.Load(folder, PresetSource.User);
            PresetManifest? manifest = load.Manifest;
            result.Add(new PresetDraftInfo
            {
                Id = string.IsNullOrWhiteSpace(manifest?.Id) ? Path.GetFileName(folder) : manifest!.Id,
                Name = string.IsNullOrWhiteSpace(manifest?.Name) ? Path.GetFileName(folder) : manifest!.Name,
                FolderPath = folder,
                LastWriteUtc = File.GetLastWriteTimeUtc(manifestPath),
                IsEmpty = manifest == null || manifest.IsLegacyV1 || !manifest.HasEnabledSteps,
                IsBroken = load.Entry.IsBroken,
                IsLegacyV1 = manifest?.IsLegacyV1 ?? false,
                Diagnostics = load.Diagnostics
            });
        }

        result.Sort((a, b) =>
        {
            int byTime = b.LastWriteUtc.CompareTo(a.LastWriteUtc);
            return byTime != 0 ? byTime : string.CompareOrdinal(a.Id, b.Id);
        });
        diagnostics = messages;
        return result;
    }

    /// <summary>Loads one draft folder; null when it does not exist.</summary>
    public PresetLoadResult? LoadDraft(string id)
    {
        string folder = DraftPath(id);
        if (folder.Length == 0 || !File.Exists(Path.Combine(folder, PresetJson.FileName)))
            return null;
        return PresetCatalog.LoadFolder(folder, PresetSource.User);
    }

    /// <summary>Most recently written draft; kept for the single-draft editor of the old UI.</summary>
    public PresetLoadResult? LoadDraft()
    {
        IReadOnlyList<PresetDraftInfo> drafts = ListDrafts();
        return drafts.Count == 0
            ? null
            : PresetCatalog.LoadFolder(drafts[0].FolderPath, PresetSource.User);
    }

    /// <summary>Writes preset.json into the draft folder, creating it on the first save.</summary>
    public PresetSaveResult SaveDraft(PresetManifest manifest, string id)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var messages = new List<PresetDiagnostic>();
        string folder = DraftPath(id);
        if (folder.Length == 0)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Некорректный id черновика: «" + id + "».", paths.DraftDir));
            return new PresetSaveResult { Diagnostics = messages };
        }

        Directory.CreateDirectory(folder);
        manifest.Id = id;
        if (manifest.SchemaVersion <= 0)
            manifest.SchemaVersion = PresetManifest.CurrentSchemaVersion;
        string manifestPath = Path.Combine(folder, PresetJson.FileName);
        PresetJson.Save(manifestPath, manifest);
        PresetSchemas.WriteTo(folder);
        PresetLoadResult reloaded = PresetLoader.Load(folder, PresetSource.User);
        return new PresetSaveResult
        {
            FolderPath = folder,
            ManifestPath = manifestPath,
            Diagnostics = reloaded.Diagnostics
        };
    }

    /// <summary>Draft id defaults to manifest.id (old single-draft editor).</summary>
    public PresetSaveResult SaveDraft(PresetManifest manifest)
        => SaveDraft(manifest, string.IsNullOrWhiteSpace(manifest.Id) ? "draft" : manifest.Id);

    /// <summary>Removes one draft folder.</summary>
    public void DeleteDraft(string id)
    {
        string folder = DraftPath(id);
        if (folder.Length > 0)
            TryDeleteFolder(folder);
    }

    /// <summary>
    /// Creates a draft folder from an existing preset (built-in or user): copies its assets and
    /// rewrites preset.json with the draft id/name. The source preset is never modified.
    /// </summary>
    public PresetEntry? ForkToDraft(PresetEntry source, string draftId, string? newName,
        out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(source);
        var messages = new List<PresetDiagnostic>();
        string target = DraftPath(draftId);
        if (target.Length == 0)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.IdInvalid, PresetSeverity.Error,
                "Некорректный id черновика: «" + draftId + "».", paths.DraftDir));
            diagnostics = messages;
            return null;
        }

        if (Directory.Exists(target) || File.Exists(target))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.IdDuplicate, PresetSeverity.Error,
                "Папка черновика уже существует: " + draftId, target));
            diagnostics = messages;
            return null;
        }

        string sourceFolder;
        try
        {
            sourceFolder = Path.GetFullPath(source.FolderPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Некорректный путь пресета: " + exception.Message, source.FolderPath));
            diagnostics = messages;
            return null;
        }

        try
        {
            if (source.IsLegacyV1)
            {
                PresetMigration.MigrateV1ToFolder(sourceFolder, target, messages);
            }
            else
            {
                Directory.CreateDirectory(target);
                foreach (string file in PresetPaths.EnumerateFiles(sourceFolder))
                {
                    string relative = Path.GetRelativePath(sourceFolder, file);
                    if (!PresetPaths.TryResolveInside(sourceFolder, relative, out string full, out string error))
                    {
                        messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid,
                            PresetSeverity.Warning, "Файл пропущен при копировании: " + error, file));
                        continue;
                    }

                    string destination = Path.Combine(target, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(full, destination, overwrite: false);
                }
            }

            PresetLoadResult copied = PresetLoader.Load(target, PresetSource.User);
            if (copied.Manifest == null)
            {
                messages.AddRange(copied.Diagnostics);
                TryDeleteFolder(target);
                diagnostics = messages;
                return null;
            }

            copied.Manifest.Id = draftId;
            if (!string.IsNullOrWhiteSpace(newName))
                copied.Manifest.Name = newName;
            PresetJson.Save(Path.Combine(target, PresetJson.FileName), copied.Manifest);
            PresetSchemas.WriteTo(target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                "Черновик не создан: " + exception.Message, target));
            TryDeleteFolder(target);
            diagnostics = messages;
            return null;
        }

        PresetLoadResult created = PresetCatalog.LoadFolder(target, PresetSource.User);
        messages.AddRange(created.Diagnostics);
        diagnostics = messages;
        return created.Entry;
    }

    /// <summary>
    /// Promote: moves .draft/&lt;id&gt; into &lt;UserRoot&gt;/&lt;newId&gt; (same volume, assets are not
    /// copied again), writes preset.json atomically and, with overwrite, sends the old user
    /// preset to .trash. The draft is gone after success (preset-format.md §11).
    /// </summary>
    public PresetEntry? PromoteDraft(string draftId, string newId, string newName,
        bool overwrite, out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        var messages = new List<PresetDiagnostic>();
        string id = newId ?? "";
        if (!PresetValidator.IdPattern.IsMatch(id))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.IdInvalid, PresetSeverity.Error,
                "id должен соответствовать ^[a-z0-9][a-z0-9._-]{0,63}$: «" + newId + "»."));
            diagnostics = messages;
            return null;
        }

        if (!PresetPaths.TryResolveInside(paths.UserRoot, id, out string target, out string error))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error, error,
                paths.UserRoot));
            diagnostics = messages;
            return null;
        }

        string draftFolder = DraftPath(draftId);
        if (draftFolder.Length == 0 || !File.Exists(Path.Combine(draftFolder, PresetJson.FileName)))
        {
            // The caller may pass the destination id as the draft id (old editor): fall back to
            // the newest draft rather than failing the save.
            IReadOnlyList<PresetDraftInfo> drafts = ListDrafts();
            draftFolder = drafts.Count > 0 ? drafts[0].FolderPath : "";
        }

        if (draftFolder.Length == 0)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.DraftMigration, PresetSeverity.Error,
                "Черновик не найден: " + draftId, paths.DraftDir));
            diagnostics = messages;
            return null;
        }

        PresetLoadResult draft = PresetLoader.Load(draftFolder, PresetSource.User);
        if (draft.Manifest == null)
        {
            messages.AddRange(draft.Diagnostics);
            diagnostics = messages;
            return null;
        }

        if (Directory.Exists(target))
        {
            if (!overwrite)
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.IdDuplicate, PresetSeverity.Error,
                    "Пресет с таким id уже есть: " + id, target));
                diagnostics = messages;
                return null;
            }

            PresetEntry existing = PresetLoader.Load(target, PresetSource.User).Entry;
            if (!Delete(existing, out error))
            {
                messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                    "Не удалось убрать старый пресет: " + error, target));
                diagnostics = messages;
                return null;
            }
        }

        draft.Manifest.Id = id;
        if (!string.IsNullOrWhiteSpace(newName))
            draft.Manifest.Name = newName;
        PresetJson.Save(Path.Combine(draftFolder, PresetJson.FileName), draft.Manifest);
        PresetSchemas.WriteTo(draftFolder);

        Directory.CreateDirectory(paths.UserRoot);
        try
        {
            Directory.Move(draftFolder, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.FieldInvalid, PresetSeverity.Error,
                "Черновик не перенесён: " + exception.Message, target));
            diagnostics = messages;
            return null;
        }

        PresetLoadResult promoted = PresetLoader.Load(target, PresetSource.User);
        messages.AddRange(promoted.Diagnostics);
        diagnostics = messages;
        return promoted.Entry;
    }

    /// <summary>Old editor signature: the manifest is written into the draft before the move.</summary>
    public PresetEntry? PromoteDraft(PresetManifest manifest, string newId, string newName,
        bool overwrite, out IReadOnlyList<PresetDiagnostic> diagnostics)
        => PromoteDraft(manifest, FindDraftId(manifest), newId, newName, overwrite, out diagnostics);

    public PresetEntry? PromoteDraft(PresetManifest manifest, string draftId, string newId, string newName,
        bool overwrite, out IReadOnlyList<PresetDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        string draftFolder = DraftPath(draftId);
        if (draftFolder.Length == 0 || !File.Exists(Path.Combine(draftFolder, PresetJson.FileName)))
        {
            IReadOnlyList<PresetDraftInfo> drafts = ListDrafts();
            draftFolder = drafts.Count > 0 ? drafts[0].FolderPath : "";
            draftId = draftFolder.Length > 0 ? Path.GetFileName(draftFolder) : draftId;
        }

        if (draftFolder.Length == 0)
        {
            diagnostics = new[]
            {
                new PresetDiagnostic(PresetDiagnosticCodes.DraftMigration, PresetSeverity.Error,
                    "Черновик не найден: " + draftId, paths.DraftDir)
            };
            return null;
        }

        manifest.Id = draftId;
        PresetJson.Save(Path.Combine(draftFolder, PresetJson.FileName), manifest);
        return PromoteDraft(draftId, newId, newName, overwrite, out diagnostics);
    }

    /// <summary>Draft id used by <see cref="PromoteDraft(PresetManifest, string, string, bool, out IReadOnlyList{PresetDiagnostic})"/>.</summary>
    string FindDraftId(PresetManifest manifest)
    {
        string id = manifest.Id ?? "";
        string folder = DraftPath(id);
        if (folder.Length > 0 && File.Exists(Path.Combine(folder, PresetJson.FileName)))
            return id;

        IReadOnlyList<PresetDraftInfo> drafts = ListDrafts();
        return drafts.Count > 0 ? Path.GetFileName(drafts[0].FolderPath) : id;
    }

    /// <summary>Removes every draft folder and the legacy single file.</summary>
    public void ClearDraft()
    {
        if (Directory.Exists(paths.DraftDir))
            Directory.Delete(paths.DraftDir, recursive: true);
    }
}
