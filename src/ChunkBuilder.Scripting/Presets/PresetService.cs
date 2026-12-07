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
        string manifestPath = Path.Combine(folder, PresetJson.FileName);
        PresetJson.Save(manifestPath, manifest);
        messages.AddRange(PresetValidator.Validate(manifest, folder));
        return new PresetSaveResult
        {
            FolderPath = folder,
            ManifestPath = manifestPath,
            Diagnostics = messages
        };
    }

    static bool IsPlainFolderName(string name)
        => !string.IsNullOrWhiteSpace(name)
           && name is not "." and not ".."
           && !name.Contains('/', StringComparison.Ordinal)
           && !name.Contains('\\', StringComparison.Ordinal);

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

        PresetLoadResult copied = Load(target);
        if (copied.Manifest == null)
        {
            messages.AddRange(copied.Diagnostics);
            diagnostics = messages;
            return null;
        }

        copied.Manifest.Id = newId;
        if (!string.IsNullOrWhiteSpace(newName))
            copied.Manifest.Name = newName;
        PresetJson.Save(Path.Combine(target, PresetJson.FileName), copied.Manifest);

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
        string folder;
        try
        {
            folder = Path.GetFullPath(presetFolder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Некорректный путь пресета: " + exception.Message));
            diagnostics = messages;
            return false;
        }

        if (!PresetPaths.IsInside(paths.UserRoot, folder) && !PresetPaths.IsInside(paths.DraftDir, folder))
        {
            messages.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Встроенный пресет только для чтения: " + presetFolder));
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

    // ---------------------------------------------------------------- draft

    /// <summary>Unsaved editor state lives in &lt;data-root&gt;/.draft.</summary>
    public PresetSaveResult SaveDraft(PresetManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        Directory.CreateDirectory(paths.DraftDir);
        string manifestPath = Path.Combine(paths.DraftDir, PresetJson.FileName);
        PresetJson.Save(manifestPath, manifest);
        return new PresetSaveResult
        {
            FolderPath = paths.DraftDir,
            ManifestPath = manifestPath,
            Diagnostics = PresetValidator.Validate(manifest, paths.DraftDir)
        };
    }

    public PresetLoadResult? LoadDraft()
    {
        string manifestPath = Path.Combine(paths.DraftDir, PresetJson.FileName);
        return File.Exists(manifestPath) ? PresetCatalog.LoadFolder(paths.DraftDir, PresetSource.User) : null;
    }

    public void ClearDraft()
    {
        if (Directory.Exists(paths.DraftDir))
            Directory.Delete(paths.DraftDir, recursive: true);
    }
}
