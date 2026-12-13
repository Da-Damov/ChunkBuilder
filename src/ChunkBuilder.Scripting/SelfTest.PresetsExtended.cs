namespace ChunkBuilder.Scripting;

/// <summary>
/// Headless checks of the SF1 additions: layer order/enabled flags, reserved and shared paths,
/// v1 legacy detection + migration, drafts and names (preset-format.md §3..§14).
/// Synthetic folders only.
/// </summary>
public static partial class ScriptSelfTest
{
    static string CheckPresetLayers()
    {
        using TestWorld root = TestWorld.Create("preset-layers", seed: null);
        string folder = WritePresetV2(root.Root, "layers", "layers", "Слои",
            layerFolder: "01-on", layerId: "on", layerName: "Включён");
        File.WriteAllText(Path.Combine(folder, "layers", "01-on", PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"on\", \"name\": \"Включён\", \"steps\": [ "
            + "{ \"id\": \"a\", \"script\": \"scripts/генераторы.cubic\", \"generator\": \"г\" }, "
            + "{ \"id\": \"b\", \"enabled\": false, \"script\": \"scripts/генераторы.cubic\", "
            + "\"generator\": \"г\" } ] }");
        string off = Path.Combine(folder, "layers", "02-off");
        Directory.CreateDirectory(Path.Combine(off, "scripts"));
        File.WriteAllText(Path.Combine(off, PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"off\", \"name\": \"Выключен\", \"enabled\": false, "
            + "\"steps\": [ { \"id\": \"c\", \"script\": \"scripts/генераторы.cubic\" } ] }");
        File.WriteAllText(Path.Combine(off, "scripts", "генераторы.cubic"), PresetGeneratorScript);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            PresetManifestText("layers", "Слои", "layers/01-on", "layers/02-off"));

        PresetLoadResult load = PresetLoader.Load(folder);
        if (!load.Ok)
            return "layers: валидный пресет не загрузился: " + string.Join("; ", load.Diagnostics);
        PresetCompileResult compiled = PresetCompiler.Compile(load.Manifest!, folder);
        if (!compiled.Ok)
            return "layers: компиляция не прошла: " + string.Join("; ", compiled.Diagnostics);
        if (compiled.Layers.Count != 1 || compiled.Layers[0] != "on")
            return "layers: выключенный слой попал в рецепт: " + string.Join(",", compiled.Layers);
        if (compiled.Instances.Count != 1 || compiled.Instances[0].Name != "on.a")
            return "layers: выключенный шаг попал в рецепт";
        if (compiled.Instances[0].Generator != "layers/01-on/scripts/генераторы::г")
            return "layers: путь модуля " + compiled.Instances[0].Generator;

        // Reserved recipe file and _preset folder are rejected by the validator.
        File.WriteAllText(Path.Combine(folder, ScriptCompiler.DefaultRecipeName), "x = 1\n");
        Directory.CreateDirectory(Path.Combine(folder, "_preset"));
        File.WriteAllText(Path.Combine(folder, "_preset", "auto.cubic"), "x = 1\n");
        IReadOnlyList<PresetDiagnostic> reserved = PresetValidator.Validate(load.Manifest!, folder);
        if (!reserved.Any(d => d.Code == PresetDiagnosticCodes.ReservedName))
            return "layers: зарезервированное имя не отклонено";
        File.Delete(Path.Combine(folder, ScriptCompiler.DefaultRecipeName));
        Directory.Delete(Path.Combine(folder, "_preset"), recursive: true);

        // A shared path that escapes the preset root and an absolute path are both rejected.
        string badLayer = Path.Combine(folder, "layers", "03-bad");
        Directory.CreateDirectory(Path.Combine(badLayer, "scripts"));
        File.WriteAllText(Path.Combine(badLayer, PresetLayerFile.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"bad\", \"name\": \"Плохой\", \"steps\": [ "
            + "{ \"id\": \"a\", \"script\": \"shared/../escape.cubic\" }, "
            + "{ \"id\": \"b\", \"script\": \"" + Path.Combine(root.Root, "absolute.cubic").Replace("\\", "\\\\") + "\" } ] }");
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            PresetManifestText("layers", "Слои", "layers/01-on", "layers/02-off", "layers/03-bad"));
        PresetLoadResult badLoad = PresetLoader.Load(folder);
        if (!badLoad.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.SharedPathInvalid))
            return "layers: shared-побег не отклонён";
        if (!badLoad.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.PathInvalid))
            return "layers: абсолютный путь не отклонён";

        return "ok";
    }

    static string CheckPresetLegacy()
    {
        using TestWorld root = TestWorld.Create("preset-legacy", seed: null);
        string presets = Path.Combine(root.Root, "presets");
        string folder = Path.Combine(presets, "old");
        Directory.CreateDirectory(Path.Combine(folder, "scripts"));
        Directory.CreateDirectory(Path.Combine(folder, "builds"));
        const string v1 = """
        {
          "schemaVersion": 1,
          "id": "old",
          "name": "Старый",
          "runtime": "scripts",
          "layers": [
            { "id": "terrain", "name": "Рельеф", "nodes": [
              { "id": "surface", "kind": "script", "script": "scripts/г.cubic", "generator": "г" } ] }
          ]
        }
        """;
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName), v1);
        File.WriteAllText(Path.Combine(folder, "scripts", "г.cubic"), PresetGeneratorScript);
        File.WriteAllBytes(Path.Combine(folder, "builds", "дом.bsbuild"), new byte[] { 1, 2, 3 });

        PresetLoadResult load = PresetLoader.Load(folder, PresetSource.BuiltIn);
        if (load.Manifest == null || !load.Entry.IsLegacyV1 || !load.ReadOnly)
            return "legacy: v1 не помечен как legacy";
        if (!load.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.V1Legacy))
            return "legacy: нет preset-v1-legacy";

        PresetCompileResult compiled = PresetCompiler.Compile(load.Manifest, folder);
        if (compiled.Ok || !compiled.Diagnostics.Any(d => d.Code == PresetDiagnosticCodes.V1Legacy
                                                         && d.Severity == PresetSeverity.Error))
        {
            return "legacy: v1 скомпилировался новым компилятором";
        }

        var paths = new PresetPaths(Path.Combine(root.Root, "data"), presets);
        var service = new PresetService(paths);
        PresetEntry? draft = service.ForkToDraft(load.Entry, "old-draft", "Мигрированный",
            out IReadOnlyList<PresetDiagnostic> migration);
        if (draft == null)
            return "legacy: миграция в черновик не удалась: " + string.Join("; ", migration);
        if (!migration.Any(d => d.Code == PresetDiagnosticCodes.Migration))
            return "legacy: миграция не дала диагностику";

        PresetLoadResult migrated = service.Load(draft.FolderPath);
        if (migrated.Manifest == null || migrated.Manifest.SchemaVersion != 2
            || migrated.Manifest.IsLegacyV1)
        {
            return "legacy: черновик не v2";
        }

        if (migrated.Manifest.Id != "old-draft" || migrated.Manifest.Name != "Мигрированный")
            return "legacy: id/имя черновика не переписаны";
        if (migrated.Layers.Count != 1 || migrated.Layers[0].Layer == null)
            return "legacy: слой не перенесён";
        if (migrated.Layers[0].Layer!.Steps.Count != 1
            || migrated.Layers[0].Layer!.Steps[0].Script != "scripts/г.cubic")
        {
            return "legacy: шаг не перенесён";
        }

        if (!File.Exists(Path.Combine(draft.FolderPath, "layers", "01-terrain", "scripts", "г.cubic")))
            return "legacy: скрипт не скопирован в слой";
        if (!PresetPaths.EnumerateFiles(draft.FolderPath)
                .Any(file => file.EndsWith("дом.bsbuild", StringComparison.Ordinal)))
        {
            return "legacy: постройка потеряна при миграции";
        }

        // The source v1 preset stays untouched.
        if (!File.ReadAllText(Path.Combine(folder, PresetJson.FileName)).Contains("\"runtime\": \"scripts\"",
                StringComparison.Ordinal))
        {
            return "legacy: исходный v1-пресет изменён";
        }

        return "ok";
    }

    static string CheckPresetDrafts()
    {
        using TestWorld root = TestWorld.Create("preset-drafts", seed: null);
        string data = Path.Combine(root.Root, "data");
        string builtIn = Path.Combine(root.Root, "builtin");
        Directory.CreateDirectory(builtIn);
        var paths = new PresetPaths(data, builtIn);
        var service = new PresetService(paths);

        // A legacy single-file draft is migrated into .draft/<id>/ together with its assets.
        Directory.CreateDirectory(paths.DraftDir);
        File.WriteAllText(Path.Combine(paths.DraftDir, PresetJson.FileName),
            PresetJson.Serialize(new PresetManifest { SchemaVersion = 1, Id = "legacy", Name = "Старый" }));
        Directory.CreateDirectory(Path.Combine(paths.DraftDir, "scripts"));
        File.WriteAllText(Path.Combine(paths.DraftDir, "scripts", "старый.cubic"), "x = 1\n");
        IReadOnlyList<PresetDraftInfo> migrated = service.ListDrafts(out IReadOnlyList<PresetDiagnostic> migration);
        if (!migrated.Any(d => d.Id == "legacy"))
            return "drafts: старый одиночный черновик не перенесён";
        if (!File.Exists(Path.Combine(paths.DraftDir, "legacy", "scripts", "старый.cubic")))
            return "drafts: ассет старого черновика не перенесён";
        if (File.Exists(Path.Combine(paths.DraftDir, PresetJson.FileName)))
            return "drafts: старый preset.json остался на месте";
        if (!migration.Any(d => d.Code == PresetDiagnosticCodes.DraftMigration))
            return "drafts: миграция не дала диагностику";

        // Two draft folders with stable ids; schemas are written on save; nothing leaks into the user root.
        var first = new PresetManifest { SchemaVersion = 2, Name = "Первый" };
        string id1 = service.FreeDraftId("draft");
        if (id1 != "draft")
            return "drafts: FreeDraftId " + id1;
        PresetSaveResult saved1 = service.SaveDraft(first, id1);
        if (!saved1.Ok || !File.Exists(Path.Combine(service.DraftPath(id1), PresetJson.FileName)))
            return "drafts: SaveDraft не записал preset.json: " + string.Join("; ", saved1.Diagnostics);
        if (!PresetSchemas.Exists(service.DraftPath(id1)))
            return "drafts: схемы не записаны при сохранении";

        var second = new PresetManifest { SchemaVersion = 2, Name = "Второй" };
        string id2 = service.FreeDraftId("draft");
        if (id2 != "draft-2")
            return "drafts: FreeDraftId после первого " + id2;
        service.SaveDraft(second, id2);

        IReadOnlyList<PresetDraftInfo> drafts = service.ListDrafts();
        if (drafts.Count != 3 || !drafts.Any(d => d.Id == id1) || !drafts.Any(d => d.Id == id2))
            return "drafts: ListDrafts " + drafts.Count;
        if (service.LoadDraft(id1)?.Manifest?.Name != "Первый")
            return "drafts: LoadDraft(id)";
        if (service.LoadDraft("нет-такого") != null)
            return "drafts: LoadDraft отсутствующего не null";

        // Delete one draft, keep the rest.
        service.DeleteDraft(id2);
        if (service.ListDrafts().Count != 2)
            return "drafts: DeleteDraft не удалил папку";

        // Name rules: case-insensitive, no collision with user presets or drafts.
        string busy = WritePresetV2(paths.UserRoot, "busy", "busy", "Занято");
        if (!File.Exists(Path.Combine(busy, PresetJson.FileName)))
            return "drafts: пользовательский пресет не записан";
        if (!service.NameExists("Занято") || !service.NameExists("зАнЯтО"))
            return "names: NameExists не игнорирует регистр";
        if (service.NameExists("Свободно"))
            return "names: NameExists нашёл несуществующее имя";
        if (service.FreeName("Занято") != "Занято-0001")
            return "names: FreeName " + service.FreeName("Занято");
        if (!service.NameExists("Первый"))
            return "names: черновик не участвует в NameExists";
        if (service.NameExists("занято", exceptId: "busy"))
            return "names: exceptId не исключает пресет";

        // FreeId checks a file, not only folders.
        string blocker = Path.Combine(paths.UserRoot, "surface-copy");
        File.WriteAllText(blocker, "x");
        if (service.FreeId("surface") != "surface-copy-2")
            return "names: FreeId не учёл файл " + service.FreeId("surface");
        Directory.CreateDirectory(Path.Combine(paths.UserRoot, "surface-copy-2"));
        if (service.FreeId("surface") != "surface-copy-3")
            return "names: FreeId не учёл папку " + service.FreeId("surface");

        // Promote moves the draft folder into the user root and removes the draft.
        string promoteId = "promoted";
        PresetEntry? promoted = service.PromoteDraft(id1, promoteId, "Первый",
            overwrite: false, out IReadOnlyList<PresetDiagnostic> promoteDiagnostics);
        if (promoted == null)
            return "drafts: PromoteDraft " + string.Join("; ", promoteDiagnostics);
        if (!File.Exists(Path.Combine(paths.UserRoot, promoteId, PresetJson.FileName)))
            return "drafts: пресет не появился в пользовательском каталоге";
        if (Directory.Exists(service.DraftPath(id1)))
            return "drafts: черновик остался после переноса";
        if (!service.NameExists("Первый") || service.NameExists("Первый", exceptId: promoteId))
            return "drafts: имя перенесённого пресета";

        return "ok";
    }
}
