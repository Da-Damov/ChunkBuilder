using System.Text.RegularExpressions;

namespace ChunkBuilder.Scripting;

/// <summary>
/// Structural validation of a preset v2 (preset-format.md §4, §5, §12): field ranges,
/// duplicate ids/paths, path containment and file existence. Script/generator checks that need
/// compilation belong to <see cref="PresetCompiler"/>.
/// </summary>
public static class PresetValidator
{
    public const int SupportedSchemaVersion = PresetManifest.CurrentSchemaVersion;
    public const int SupportedLayerSchemaVersion = PresetLayerFile.CurrentSchemaVersion;

    public static readonly Regex IdPattern =
        new("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);

    public static readonly Regex ColorPattern =
        new("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<PresetDiagnostic> Validate(PresetManifest manifest, string presetRoot)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        manifest.Normalize();
        presetRoot ??= "";
        var result = new List<PresetDiagnostic>();

        void Add(string code, string message, string path = "", int line = 0, int column = 0,
            PresetSeverity severity = PresetSeverity.Error)
            => result.Add(new PresetDiagnostic(code, severity, message, path, line, column));

        // ------------------------------------------------------------ schema and header
        if (manifest.IsLegacyV1)
        {
            Add(PresetDiagnosticCodes.V1Legacy,
                "Пресет в старом формате v1: запуск новым компилятором недоступен, только миграция в черновик.",
                presetRoot, severity: PresetSeverity.Warning);
            return Stable(result);
        }

        if (manifest.SchemaVersion > SupportedSchemaVersion)
        {
            Add(PresetDiagnosticCodes.SchemaUnsupported,
                "Версия схемы " + manifest.SchemaVersion + " новее поддерживаемой "
                + SupportedSchemaVersion + ": обновите приложение. Пресет только для чтения.", presetRoot);
            return Stable(result);
        }

        if (manifest.SchemaVersion != SupportedSchemaVersion)
            Add(PresetDiagnosticCodes.FieldInvalid,
                "schemaVersion должен быть " + SupportedSchemaVersion + ": " + manifest.SchemaVersion + ".");

        if (!IdPattern.IsMatch(manifest.Id ?? ""))
            Add(PresetDiagnosticCodes.IdInvalid,
                "id должен соответствовать ^[a-z0-9][a-z0-9._-]{0,63}$: «" + manifest.Id + "».");
        if (string.IsNullOrWhiteSpace(manifest.Name) || manifest.Name.Length > 80)
            Add(PresetDiagnosticCodes.FieldInvalid, "name должен быть 1..80 символов.");
        if ((manifest.Description ?? "").Length > 500)
            Add(PresetDiagnosticCodes.FieldInvalid, "description длиннее 500 символов.");
        if ((manifest.Author ?? "").Length > 80)
            Add(PresetDiagnosticCodes.FieldInvalid, "author длиннее 80 символов.");
        if (manifest.Tags.Count > 20)
            Add(PresetDiagnosticCodes.FieldInvalid, "tags: не больше 20 тегов.");
        foreach (string tag in manifest.Tags)
        {
            if (tag == null || tag.Length > 32)
                Add(PresetDiagnosticCodes.FieldInvalid, "tag должен быть не длиннее 32 символов.");
        }

        if (manifest.DefaultLight is < 0 or > 15)
            Add(PresetDiagnosticCodes.FieldInvalid, "defaultLight должен быть 0..15.");

        if (manifest.Run.Backup is not (PresetBackupMode.Touched or PresetBackupMode.None))
            Add(PresetDiagnosticCodes.FieldInvalid, "run.backup: только touched или none.");

        // ------------------------------------------------------------ icon
        if (manifest.Icon != null)
        {
            if (!PresetPaths.TryResolveInside(presetRoot, manifest.Icon, out string iconFull, out string iconError))
                Add(PresetDiagnosticCodes.PathInvalid, "icon: " + iconError, manifest.Icon);
            else if (!File.Exists(iconFull))
                Add(PresetDiagnosticCodes.FileMissing, "icon не найден: " + manifest.Icon, iconFull);
            else if (!iconFull.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                Add(PresetDiagnosticCodes.FieldInvalid, "icon должен быть .png: " + manifest.Icon, iconFull);
        }

        // ------------------------------------------------------------ layer index
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        var seenLayerIds = new HashSet<string>(StringComparer.Ordinal);
        var loaded = manifest.LoadedLayers;
        foreach (string folder in manifest.Layers)
        {
            string normalized = (folder ?? "").Replace('\\', '/').TrimEnd('/');
            if (normalized.Length == 0)
            {
                Add(PresetDiagnosticCodes.LayerInvalid, "Пустой путь слоя в layers.");
                continue;
            }

            if (!seenPaths.Add(normalized))
                Add(PresetDiagnosticCodes.LayerDuplicate, "Путь слоя повторяется: " + normalized, normalized);
        }

        foreach (PresetLayerEntry entry in loaded)
        {
            PresetLayerFile? layer = entry.Layer;
            if (layer == null)
                continue;

            if (!seenLayerIds.Add(layer.Id ?? ""))
                Add(PresetDiagnosticCodes.LayerIdDuplicate,
                    "layer.id повторяется: «" + layer.Id + "».", entry.FolderPath);

            AdditionalLayerDiagnostics(entry, presetRoot, Add);
        }

        // ------------------------------------------------------------ reserved names
        foreach (string file in PresetPaths.EnumerateFiles(presetRoot))
        {
            string relative = Path.GetRelativePath(presetRoot, file).Replace('\\', '/');
            if (PresetPaths.IsReservedName(relative))
            {
                Add(PresetDiagnosticCodes.ReservedName,
                    "Зарезервированное имя в пресете: " + relative, file);
            }
        }

        // ------------------------------------------------------------ runnable content
        // The empty warning needs the loaded layers; a manifest that was not loaded yet
        // (Save before Load) must not be reported as empty.
        bool layersKnown = manifest.Layers.Count == 0 || loaded.Count > 0;
        if (layersKnown && !manifest.HasEnabledSteps)
        {
            Add(PresetDiagnosticCodes.Empty,
                "Нет включённых слоёв с шагами: запуск недоступен.", presetRoot,
                severity: PresetSeverity.Warning);
        }

        return Stable(result);
    }

    /// <summary>Deep validation of one loaded layer (preset-format.md §5).</summary>
    public static IReadOnlyList<PresetDiagnostic> ValidateLayer(PresetLayerEntry entry, string presetRoot)
    {
        var result = new List<PresetDiagnostic>();
        void Add(string code, string message, string path = "", int line = 0, int column = 0,
            PresetSeverity severity = PresetSeverity.Error)
            => result.Add(new PresetDiagnostic(code, severity, message, path, line, column));

        AdditionalLayerDiagnostics(entry, presetRoot, Add);
        return Stable(result);
    }

    static void AdditionalLayerDiagnostics(PresetLayerEntry entry, string presetRoot,
        Action<string, string, string, int, int, PresetSeverity> add)
    {
        PresetLayerFile? layer = entry.Layer;
        if (layer == null)
            return;

        layer.Normalize();
        string at = " (слой " + (string.IsNullOrWhiteSpace(layer.Id) ? entry.FolderPath : layer.Id) + ")";
        if (layer.SchemaVersion > SupportedLayerSchemaVersion)
            add(PresetDiagnosticCodes.LayerInvalid,
                "layer.schemaVersion " + layer.SchemaVersion + " новее поддерживаемой "
                + SupportedLayerSchemaVersion + at, entry.FolderPath, 0, 0, PresetSeverity.Error);

        if (!IdPattern.IsMatch(layer.Id ?? ""))
            add(PresetDiagnosticCodes.FieldInvalid, "layer.id не по шаблону: «" + layer.Id + "»", entry.FolderPath, 0, 0, PresetSeverity.Error);
        if (string.IsNullOrWhiteSpace(layer.Name) || layer.Name.Length > 80)
            add(PresetDiagnosticCodes.FieldInvalid, "layer.name должен быть 1..80 символов" + at, entry.FolderPath, 0, 0, PresetSeverity.Error);
        if (!string.IsNullOrEmpty(layer.Color) && !ColorPattern.IsMatch(layer.Color))
            add(PresetDiagnosticCodes.FieldInvalid, "layer.color должен быть #rrggbb: «" + layer.Color + "»" + at, entry.FolderPath, 0, 0, PresetSeverity.Error);

        var stepIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (PresetLayerStep step in layer.Steps)
        {
            if (!IdPattern.IsMatch(step.Id ?? ""))
                add(PresetDiagnosticCodes.FieldInvalid,
                    "step.id не по шаблону: «" + step.Id + "»" + at, entry.FolderPath, 0, 0, PresetSeverity.Error);
            if (!stepIds.Add(step.Id ?? ""))
                add(PresetDiagnosticCodes.StepDuplicate,
                    "step.id повторяется в слое: «" + step.Id + "»" + at, entry.FolderPath, 0, 0, PresetSeverity.Error);

            if (!string.IsNullOrWhiteSpace(step.Name) && step.Name.Length > 80)
                add(PresetDiagnosticCodes.FieldInvalid, "step.name длиннее 80 символов" + at, entry.FolderPath, 0, 0, PresetSeverity.Error);

            if (string.IsNullOrWhiteSpace(step.Script))
            {
                add(PresetDiagnosticCodes.FieldInvalid,
                    "Шаг должен указывать script" + at, entry.FolderPath, 0, 0, PresetSeverity.Error);
                continue;
            }

            string script = step.Script.Replace('\\', '/');
            if (script.StartsWith("shared/", StringComparison.Ordinal))
            {
                if (!PresetPaths.TryResolveInside(presetRoot, script, out string sharedFull, out string sharedError))
                {
                    add(PresetDiagnosticCodes.SharedPathInvalid, "script: " + sharedError, script, 0, 0, PresetSeverity.Error);
                }
                else if (!PresetPaths.IsInside(PresetPaths.SharedFolder(presetRoot), sharedFull))
                {
                    add(PresetDiagnosticCodes.SharedPathInvalid,
                        "script должен оставаться внутри shared/: " + script, script, 0, 0, PresetSeverity.Error);
                }
                else if (!File.Exists(sharedFull))
                {
                    add(PresetDiagnosticCodes.SharedFileMissing, "Нет файла в shared: " + script, sharedFull, 0, 0, PresetSeverity.Error);
                }
                else if (!sharedFull.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
                {
                    add(PresetDiagnosticCodes.SharedPathInvalid, "Скрипт должен быть .cubic: " + script, sharedFull, 0, 0, PresetSeverity.Error);
                }
            }
            else if (script.Contains("shared/", StringComparison.Ordinal))
            {
                add(PresetDiagnosticCodes.SharedPathInvalid,
                    "Ссылка на shared допускается только от корня: " + script, script, 0, 0, PresetSeverity.Error);
            }
            else
            {
                if (!PresetPaths.TryResolveInside(entry.AbsoluteFolderPath, script, out string full, out string error))
                {
                    add(PresetDiagnosticCodes.PathInvalid, "script: " + error, script, 0, 0, PresetSeverity.Error);
                }
                else if (!File.Exists(full))
                {
                    add(PresetDiagnosticCodes.FileMissing, "Скрипт не найден: " + script, full, 0, 0, PresetSeverity.Error);
                }
                else if (!full.EndsWith(".cubic", StringComparison.OrdinalIgnoreCase))
                {
                    add(PresetDiagnosticCodes.PathInvalid, "Скрипт должен быть .cubic: " + script, full, 0, 0, PresetSeverity.Error);
                }
            }

            foreach (string key in step.Parameters.Keys)
            {
                if (string.IsNullOrWhiteSpace(key))
                    add(PresetDiagnosticCodes.FieldInvalid, "Пустой ключ параметра" + at, entry.FolderPath, 0, 0, PresetSeverity.Error);
            }
        }

        foreach (string build in layer.DisabledBuilds)
        {
            if (!PresetPaths.TryResolveInside(presetRoot, build, out string full, out string error))
            {
                add(PresetDiagnosticCodes.PathInvalid, "disabledBuilds: " + error, build, 0, 0, PresetSeverity.Error);
                continue;
            }

            if (!build.Replace('\\', '/').StartsWith("builds/", StringComparison.Ordinal)
                && !build.Replace('\\', '/').StartsWith("shared/builds/", StringComparison.Ordinal))
            {
                add(PresetDiagnosticCodes.FieldInvalid,
                    "disabledBuilds: путь не из builds/: " + build, build, 0, 0, PresetSeverity.Warning);
            }
            else if (!File.Exists(full))
            {
                add(PresetDiagnosticCodes.FileMissing, "Постройка не найдена: " + build, full, 0, 0, PresetSeverity.Warning);
            }
        }
    }

    static IReadOnlyList<PresetDiagnostic> Stable(List<PresetDiagnostic> result)
        => result
            .GroupBy(d => (d.Code, d.Severity, d.Message, d.Path, d.Line, d.Column))
            .Select(g => g.First())
            .OrderBy(d => d.Path, StringComparer.Ordinal)
            .ThenBy(d => d.Line)
            .ThenBy(d => d.Column)
            .ThenBy(d => d.Code, StringComparer.Ordinal)
            .ThenBy(d => d.Message, StringComparer.Ordinal)
            .ToList();
}
