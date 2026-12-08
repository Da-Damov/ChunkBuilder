namespace ChunkBuilder.Scripting;

/// <summary>
/// Scans the preset roots, merges them by id (the user root wins over the built-in one)
/// and keeps broken folders as entries with diagnostics instead of throwing
/// (preset-format.md §11). The cache lives until <see cref="Refresh"/>.
/// </summary>
public sealed class PresetCatalog
{
    readonly List<PresetRoot> roots;
    readonly List<PresetEntry> entries = new();
    readonly List<PresetDiagnostic> diagnostics = new();
    readonly Dictionary<string, PresetLoadResult> cache = new(StringComparer.Ordinal);

    public PresetCatalog(IEnumerable<string> roots)
        : this(AsRoots(roots))
    {
    }

    public PresetCatalog(IEnumerable<PresetRoot> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        this.roots = roots.ToList();
        Refresh();
    }

    /// <summary>First root is the built-in one, the rest are user roots (last wins on duplicates).</summary>
    static IEnumerable<PresetRoot> AsRoots(IEnumerable<string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        int index = 0;
        foreach (string root in roots)
        {
            yield return new PresetRoot(root, index == 0 ? PresetSource.BuiltIn : PresetSource.User);
            index++;
        }
    }

    public IReadOnlyList<PresetRoot> Roots => roots;

    public IReadOnlyList<PresetEntry> Entries => entries;

    public IReadOnlyList<PresetDiagnostic> Diagnostics => diagnostics;

    /// <summary>Re-reads every root. Called on section entry, after save/import/delete and by "Обновить".</summary>
    public void Refresh()
    {
        entries.Clear();
        diagnostics.Clear();
        cache.Clear();

        var loaded = new List<(PresetRoot Root, PresetLoadResult Result)>();
        foreach (PresetRoot root in roots)
        {
            if (string.IsNullOrWhiteSpace(root.Path) || !Directory.Exists(root.Path))
                continue;
            ScanRoot(root, loaded);
        }

        foreach (IGrouping<string, (PresetRoot Root, PresetLoadResult Result)> group in loaded
                     .GroupBy(item => item.Result.Entry.Id, StringComparer.Ordinal))
        {
            List<(PresetRoot Root, PresetLoadResult Result)> ordered = group
                .OrderByDescending(item => item.Root.Source == PresetSource.User)
                .ThenBy(item => item.Result.Entry.FolderPath, StringComparer.Ordinal)
                .ToList();

            (PresetRoot Root, PresetLoadResult Result) winner = ordered[0];
            entries.Add(winner.Result.Entry);
            foreach ((PresetRoot Root, PresetLoadResult Result) other in ordered.Skip(1))
            {
                var duplicate = new PresetDiagnostic(PresetDiagnosticCodes.IdDuplicate,
                    PresetSeverity.Warning,
                    "id «" + winner.Result.Entry.Id + "» уже занят: " + winner.Result.Entry.FolderPath
                    + ". Этот пресет скрыт.", other.Result.Entry.FolderPath);
                diagnostics.Add(duplicate);

                var shadowed = new PresetEntry
                {
                    Id = other.Result.Entry.Id,
                    Name = other.Result.Entry.Name,
                    Description = other.Result.Entry.Description,
                    Tags = other.Result.Entry.Tags,
                    Runtime = other.Result.Entry.Runtime,
                    Source = other.Result.Entry.Source,
                    FolderPath = other.Result.Entry.FolderPath,
                    SchemaVersion = other.Result.Entry.SchemaVersion,
                    ShadowedBy = winner.Result.Entry.FolderPath,
                    IsBroken = other.Result.Entry.IsBroken,
                    Diagnostics = other.Result.Entry.Diagnostics.Append(duplicate).ToList()
                };
                entries.Add(shadowed);
            }
        }

        entries.Sort((a, b) =>
        {
            int byId = string.CompareOrdinal(a.Id, b.Id);
            return byId != 0 ? byId : string.CompareOrdinal(a.FolderPath, b.FolderPath);
        });
    }

    void ScanRoot(PresetRoot root, List<(PresetRoot Root, PresetLoadResult Result)> loaded)
    {
        string rootPath;
        try
        {
            rootPath = Path.GetFullPath(root.Path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Некорректный корень пресетов: " + exception.Message, root.Path));
            return;
        }

        List<string> folders;
        try
        {
            folders = Directory.EnumerateDirectories(rootPath)
                .OrderBy(folder => folder, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Error,
                "Не удалось прочитать корень пресетов: " + exception.Message, rootPath));
            return;
        }

        foreach (string folder in folders)
        {
            string name = Path.GetFileName(folder);
            if (name.StartsWith('.'))
                continue; // .trash, .draft, .backups are service folders

            if (!IsSafeFolder(rootPath, folder))
                continue;

            string manifestPath = Path.Combine(folder, PresetJson.FileName);
            if (!File.Exists(manifestPath))
            {
                diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.ManifestMissing, PresetSeverity.Error,
                    "В папке нет preset.json.", folder));
                continue;
            }

            PresetLoadResult result = LoadFolder(folder, root.Source);
            loaded.Add((root, result));
        }
    }

    bool IsSafeFolder(string rootPath, string folder)
    {
        var info = new DirectoryInfo(folder);
        if (info.LinkTarget == null)
            return true;
        FileSystemInfo? target = info.ResolveLinkTarget(returnFinalTarget: true);
        if (target == null)
            return true;
        string real = Path.GetFullPath(target.FullName);
        if (PresetPaths.IsInside(rootPath, real))
            return true;

        diagnostics.Add(new PresetDiagnostic(PresetDiagnosticCodes.PathInvalid, PresetSeverity.Warning,
            "Симлинк-папка пропущена: выводит за пределы корня пресетов.", folder));
        return false;
    }

    /// <summary>Entries are immutable, so a broken file after the scan needs a new catalog (Refresh).</summary>
    public PresetLoadResult Load(PresetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (cache.TryGetValue(entry.FolderPath, out PresetLoadResult? cached))
            return cached;
        PresetLoadResult result = LoadFolder(entry.FolderPath, entry.Source);
        cache[entry.FolderPath] = result;
        return result;
    }

    /// <summary>Reads one preset folder: JSON, validation and the light catalog entry.</summary>
    public static PresetLoadResult LoadFolder(string folder, PresetSource source)
    {
        folder = Path.GetFullPath(folder);
        string manifestPath = Path.Combine(folder, PresetJson.FileName);
        PresetJson.TryReadManifest(manifestPath, out PresetManifest? manifest,
            out IReadOnlyList<PresetDiagnostic> jsonDiagnostics);
        var messages = new List<PresetDiagnostic>(jsonDiagnostics);

        bool readOnly = false;
        if (manifest != null)
        {
            readOnly = manifest.SchemaVersion > PresetValidator.SupportedSchemaVersion;
            messages.AddRange(PresetValidator.Validate(manifest, folder));
        }

        string folderName = Path.GetFileName(folder);
        var entry = new PresetEntry
        {
            Id = string.IsNullOrWhiteSpace(manifest?.Id) ? folderName : manifest!.Id,
            Name = string.IsNullOrWhiteSpace(manifest?.Name) ? folderName : manifest!.Name,
            Description = manifest?.Description ?? "",
            Tags = manifest?.Tags ?? new List<string>(),
            Runtime = manifest?.Runtime ?? PresetRuntime.Scripts,
            Source = source,
            FolderPath = folder,
            SchemaVersion = manifest?.SchemaVersion ?? 0,
            // A newer schema is read-only, not damaged: the editor still opens it with a banner.
            IsBroken = manifest == null || messages.Any(d => d.Severity == PresetSeverity.Error
                && d.Code != PresetDiagnosticCodes.SchemaUnsupported),
            Diagnostics = messages
        };

        return new PresetLoadResult
        {
            Entry = entry,
            Manifest = manifest,
            Diagnostics = messages,
            ReadOnly = readOnly
        };
    }
}
