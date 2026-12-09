using System.Text.RegularExpressions;

namespace ChunkBuilder.Scripting;

/// <summary>
/// Structural validation of a preset (preset-format.md §5, §12): field ranges, duplicates,
/// runtime consistency, path containment and file existence. Script/generator checks that
/// need compilation belong to <see cref="PresetCompiler"/>.
/// </summary>
public static class PresetValidator
{
    public const int SupportedSchemaVersion = PresetManifest.CurrentSchemaVersion;

    public static readonly Regex IdPattern =
        new("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);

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
        if (manifest.SchemaVersion > SupportedSchemaVersion)
        {
            Add(PresetDiagnosticCodes.SchemaUnsupported,
                "Версия схемы " + manifest.SchemaVersion + " новее поддерживаемой "
                + SupportedSchemaVersion + ": обновите приложение. Пресет только для чтения.");
        }
        else if (manifest.SchemaVersion < 1)
        {
            Add(PresetDiagnosticCodes.FieldInvalid, "schemaVersion должен быть не меньше 1.");
        }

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

        // ------------------------------------------------------------ runtime and terrain
        var terrainNodes = manifest.Layers
            .SelectMany(layer => layer.Nodes)
            .Where(node => node.Kind == PresetNodeKind.Terrain)
            .ToList();
        bool hasTerrainNode = terrainNodes.Count > 0;
        bool hasTerrainFallback = manifest.Terrain != null;
        bool hasLayers = manifest.Layers.Count > 0;

        if (manifest.Runtime == PresetRuntime.Terrain)
        {
            if (hasTerrainNode)
            {
                if (terrainNodes.Count != 1)
                    Add(PresetDiagnosticCodes.TerrainNodeInvalid,
                        "В terrain-пресете должен быть ровно один terrain-узел.");
                if (manifest.Layers.Count(layer => layer.Enabled) != 1)
                    Add(PresetDiagnosticCodes.TerrainNodeInvalid,
                        "В terrain-пресете должен быть ровно один включённый слой.");
                if (manifest.Layers.Any(layer => layer.Nodes.Any(node => node.Kind != PresetNodeKind.Terrain))
                    || manifest.Layers.Any(layer => layer.Builds.Count > 0 || layer.DisabledBuilds.Count > 0)
                    || manifest.BuildPool.Count > 0)
                {
                    Add(PresetDiagnosticCodes.TerrainNodeInvalid,
                        "Terrain-пресет не может содержать скрипты, постройки и пулы построек.");
                }

                foreach (PresetNode node in terrainNodes)
                {
                    if (!node.Enabled)
                        Add(PresetDiagnosticCodes.TerrainNodeInvalid,
                            "Выключенный terrain-узел делает пресет невалидным для запуска.");
                    if (node.Terrain == null)
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "terrain-узел требует блок terrain.");
                }

                if (manifest.Layers.Any(layer => !layer.Enabled
                                                 && layer.Nodes.Any(node => node.Kind == PresetNodeKind.Terrain)))
                {
                    Add(PresetDiagnosticCodes.TerrainNodeInvalid,
                        "Terrain-узел находится в выключенном слое: запуск невозможен.");
                }

                if (hasTerrainFallback)
                {
                    TerrainPresetSettings? nodeSettings = terrainNodes[0].Terrain;
                    if (nodeSettings != null && nodeSettings.Matches(manifest.Terrain))
                    {
                        Add(PresetDiagnosticCodes.TerrainDuplicate,
                            "Есть и terrain-узел, и блок terrain с теми же значениями: главнее узел.",
                            severity: PresetSeverity.Warning);
                    }
                    else
                    {
                        Add(PresetDiagnosticCodes.TerrainDuplicate,
                            "Terrain-узел и блок terrain расходятся: значения узла главнее.");
                    }
                }
            }
            else if (hasTerrainFallback)
            {
                if (hasLayers)
                    Add(PresetDiagnosticCodes.RuntimeMixed,
                        "Нельзя одновременно задавать layers и terrain: гибридные пресеты не поддерживаются.");
            }
            else
            {
                Add(PresetDiagnosticCodes.TerrainMissing,
                    "runtime=terrain требует terrain-узел или блок terrain.");
            }
        }
        else
        {
            if (hasTerrainFallback)
                Add(PresetDiagnosticCodes.RuntimeMixed, "runtime=scripts не использует terrain.");
            if (hasTerrainNode)
                Add(PresetDiagnosticCodes.TerrainNodeInvalid,
                    "Terrain-узел допустим только при runtime=terrain.");
        }

        TerrainPresetSettings? terrainSettings = manifest.Runtime == PresetRuntime.Terrain
            ? (terrainNodes.FirstOrDefault(node => node.Terrain != null)?.Terrain ?? manifest.Terrain)
            : manifest.Terrain;
        if (terrainSettings != null)
        {
            if (manifest.Runtime == PresetRuntime.Terrain && terrainSettings.Seed is < 0 or > 999999)
                Add(PresetDiagnosticCodes.FieldInvalid, "terrain.seed должен быть 0..999999.");
            GenerationRequest request = terrainSettings.ToRequest(
                new ChunkSpan(0, 0, 0, 0, 0, 0), terrainSettings.Seed, terrainSettings.SunLevel);
            var errors = new List<string>();
            var warnings = new List<string>();
            request.Validate(errors, warnings);
            foreach (string error in errors)
                Add(PresetDiagnosticCodes.FieldInvalid, "terrain: " + error);
            foreach (string warning in warnings)
                Add(PresetDiagnosticCodes.FieldInvalid, "terrain: " + warning, severity: PresetSeverity.Warning);
        }

        // ------------------------------------------------------------ paths
        void CheckFile(string? relative, string? extension, string what)
        {
            if (!PresetPaths.TryResolveInside(presetRoot, relative, out string full, out string error))
            {
                Add(PresetDiagnosticCodes.PathInvalid, what + ": " + error, relative ?? "");
                return;
            }

            if (!File.Exists(full))
            {
                Add(PresetDiagnosticCodes.FileMissing, what + " не найден: " + relative, full);
                return;
            }

            if (extension != null && !full.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                Add(PresetDiagnosticCodes.FieldInvalid, what + " должен быть " + extension + ": " + relative, full);
        }

        if (manifest.Icon != null)
            CheckFile(manifest.Icon, ".png", "icon");

        foreach (string build in manifest.BuildPool)
            CheckFile(build, ".bsbuild", "buildPool");

        // ------------------------------------------------------------ layers and nodes
        var layerIds = new HashSet<string>(StringComparer.Ordinal);
        var layerNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (PresetLayer layer in manifest.Layers)
        {
            string layerId = layer.Id ?? "";
            if (!IdPattern.IsMatch(layerId))
                Add(PresetDiagnosticCodes.FieldInvalid, "layer.id не по шаблону: «" + layerId + "».");
            if (!layerIds.Add(layerId))
                Add(PresetDiagnosticCodes.LayerDuplicate, "layer.id повторяется: «" + layerId + "».");

            if (string.IsNullOrWhiteSpace(layer.Name) || layer.Name.Length > 80)
                Add(PresetDiagnosticCodes.FieldInvalid, "layer.name должен быть 1..80 символов.");
            else if (!layerNames.Add(layer.Name))
                Add(PresetDiagnosticCodes.LayerDuplicate, "layer.name повторяется: «" + layer.Name + "».");

            foreach (string build in layer.Builds)
                CheckFile(build, ".bsbuild", "layer " + layerId + ": builds");
            foreach (string build in layer.DisabledBuilds)
            {
                if (!layer.Builds.Contains(build, StringComparer.Ordinal))
                    Add(PresetDiagnosticCodes.FieldInvalid,
                        "disabledBuilds: путь не из builds слоя " + layerId + ": " + build,
                        severity: PresetSeverity.Warning);
            }

            var nodeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (PresetNode node in layer.Nodes)
            {
                string nodeId = node.Id ?? "";
                if (!IdPattern.IsMatch(nodeId))
                    Add(PresetDiagnosticCodes.FieldInvalid,
                        "node.id не по шаблону: «" + nodeId + "» (слой " + layerId + ").");
                if (!nodeIds.Add(nodeId))
                    Add(PresetDiagnosticCodes.NodeDuplicate,
                        "node.id повторяется в слое " + layerId + ": «" + nodeId + "».");

                if (node.Kind == PresetNodeKind.Script)
                {
                    if (string.IsNullOrWhiteSpace(node.Script))
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "Узел script должен указывать script (слой " + layerId + ", узел " + nodeId + ").");
                    else
                        CheckFile(node.Script, ".cubic", "script узла " + layerId + "." + nodeId);

                    if (node.Build != null)
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "Узел script не может иметь build (слой " + layerId + ", узел " + nodeId + ").");
                    if (node.Placement != null)
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "Узел script не может иметь placement (слой " + layerId + ", узел " + nodeId + ").");
                    if (node.Terrain != null)
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "Узел script не может иметь terrain (слой " + layerId + ", узел " + nodeId + ").");
                }
                else if (node.Kind == PresetNodeKind.Build)
                {
                    if (string.IsNullOrWhiteSpace(node.Build))
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "Узел build должен указывать build (слой " + layerId + ", узел " + nodeId + ").");
                    else
                        CheckFile(node.Build, ".bsbuild", "build узла " + layerId + "." + nodeId);

                    if (node.Script != null || node.Generator != null)
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "Узел build не может иметь script/generator (слой " + layerId + ", узел " + nodeId + ").");
                    if (node.Terrain != null)
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "Узел build не может иметь terrain (слой " + layerId + ", узел " + nodeId + ").");
                    ValidatePlacement(node.Placement ?? new BuildPlacement(), layerId, nodeId, Add);
                }
                else
                {
                    if (node.Script != null || node.Generator != null || node.Build != null
                        || node.Placement != null)
                    {
                        Add(PresetDiagnosticCodes.FieldInvalid,
                            "Узел terrain не может иметь script/generator/build/placement (слой "
                            + layerId + ", узел " + nodeId + ").");
                    }
                }
            }
        }

        // ------------------------------------------------------------ reserved recipe file
        foreach (string file in PresetPaths.EnumerateFiles(presetRoot, "*.cubic"))
        {
            string name = Path.GetFileName(file);
            if (name.Equals(ScriptCompiler.DefaultRecipeName, StringComparison.OrdinalIgnoreCase)
                || name.Equals(ScriptCompiler.DefaultRecipeNameEnglish, StringComparison.OrdinalIgnoreCase))
            {
                Add(PresetDiagnosticCodes.RecipeReserved,
                    "Файл рецепта запрещён в пресете: рецепт строится из preset.json.", file);
            }
        }

        // ------------------------------------------------------------ runnable content
        if (manifest.Runtime == PresetRuntime.Scripts
            && !manifest.Layers.Any(layer => layer.Enabled
                                             && layer.Nodes.Any(node => node.Enabled)))
        {
            Add(PresetDiagnosticCodes.Empty,
                "Нет включённых слоёв с узлами: запуск недоступен.", severity: PresetSeverity.Warning);
        }

        // Stable order and no duplicate messages.
        return result
            .GroupBy(d => (d.Code, d.Severity, d.Message, d.Path, d.Line, d.Column))
            .Select(g => g.First())
            .OrderBy(d => d.Path, StringComparer.Ordinal)
            .ThenBy(d => d.Line)
            .ThenBy(d => d.Column)
            .ThenBy(d => d.Code, StringComparer.Ordinal)
            .ThenBy(d => d.Message, StringComparer.Ordinal)
            .ToList();
    }

    static void ValidatePlacement(BuildPlacement placement, string layerId, string nodeId,
        Action<string, string, string, int, int, PresetSeverity> add)
    {
        string at = " (слой " + layerId + ", узел " + nodeId + ")";
        if (placement.ChancePercent is < 0 or > 100)
            add(PresetDiagnosticCodes.FieldInvalid, "placement.chancePercent должен быть 0..100" + at, "", 0, 0, PresetSeverity.Error);
        if (placement.Radius is < 0 or > 8)
            add(PresetDiagnosticCodes.FieldInvalid, "placement.radius должен быть 0..8" + at, "", 0, 0, PresetSeverity.Error);
        if (placement.Offset == null || placement.Offset.Length != 3)
            add(PresetDiagnosticCodes.FieldInvalid, "placement.offset должен быть [X, Y, Z]" + at, "", 0, 0, PresetSeverity.Error);
        else
        {
            if (placement.Offset[0] is < 0 or > 31 || placement.Offset[2] is < 0 or > 31)
                add(PresetDiagnosticCodes.FieldInvalid, "placement.offset X/Z должны быть 0..31" + at, "", 0, 0, PresetSeverity.Error);
            if (placement.Offset[1] is < -100 or > 200)
                add(PresetDiagnosticCodes.FieldInvalid, "placement.offset Y должен быть -100..200" + at, "", 0, 0, PresetSeverity.Error);
        }

        if (placement.MinY > placement.MaxY)
            add(PresetDiagnosticCodes.FieldInvalid, "placement.minY больше maxY" + at, "", 0, 0, PresetSeverity.Error);
        if (placement.MinY is < -100 or > 200 || placement.MaxY is < -100 or > 200)
            add(PresetDiagnosticCodes.FieldInvalid, "placement.minY/maxY должны быть -100..200" + at, "", 0, 0, PresetSeverity.Error);
    }
}
