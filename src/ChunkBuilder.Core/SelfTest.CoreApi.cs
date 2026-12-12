using System.IO.Compression;
using System.Text;

namespace ChunkBuilder;

public static partial class SelfTest
{
    /// <summary>Core API for the Create tab: templates, stream transfer, HUD and meta facade.</summary>
    static string CheckCoreApi()
    {
        string hud = CheckHudFromWorld();
        if (hud != "ok")
            return hud;

        string templates = CheckTemplates();
        if (templates != "ok")
            return templates;

        string transfer = CheckWorldTransfer();
        if (transfer != "ok")
            return transfer;

        string facade = CheckMetaFacade();
        if (facade != "ok")
            return facade;

        string rename = CheckWorldRename();
        if (rename != "ok")
            return rename;

        string templateCopy = CheckTemplateCopy();
        if (templateCopy != "ok")
            return templateCopy;

        return "ok";
    }

    static string CheckHudFromWorld()
    {
        HudPoint point = HudPoint.FromWorld(120, 64, -30);
        if (point != new HudPoint(120, -30, 64))
            return "FromWorld screen axes";
        if (point.WorldX != 120 || point.WorldY != 64 || point.WorldZ != -30)
            return "FromWorld world axes";
        if (!HudPoint.TryParse("(120, -30, 64)", out HudPoint parsed, out string error))
            return error;
        if (point != parsed)
            return "FromWorld parse mismatch";
        return "ok";
    }

    static string CheckTemplates()
    {
        using TestWorld catalog = TestWorld.Create("templates", seed: null);
        string forest = Path.Combine(catalog.Root, "Forest");
        string plain = Path.Combine(catalog.Root, "Plain");
        string invalid = Path.Combine(catalog.Root, "Invalid");
        Directory.CreateDirectory(forest);
        Directory.CreateDirectory(plain);
        Directory.CreateDirectory(invalid);

        File.WriteAllText(Path.Combine(forest, "template.json"),
            "{\"name\":\"Лесной\",\"description\":\"Тестовый лес\",\"mode\":\"Survival\","
            + "\"hasKillLayer\":true,\"bufferChunks\":7}");
        File.WriteAllText(Path.Combine(plain, WorldMetaNames.Mode), "Exploring");
        File.WriteAllText(Path.Combine(plain, "description.txt"), "Простой мир");
        ChunkFiles.WriteFilled(plain, 0, -1, 0, 8, 0);
        File.WriteAllText(Path.Combine(invalid, "template.json"),
            "{\"name\":\"Плохой\",\"mode\":\"Creative\"}");
        File.WriteAllText(Path.Combine(catalog.Root, "TemplateIndex.json"),
            "[{\"name\":\"Indexed\",\"description\":\"Из каталога\",\"mode\":\"Story\",\"bufferChunks\":99}]");

        var service = new WorldTemplatesService(templatesRoot: catalog.Root);
        List<TemplateInfo> templates = service.ListTemplates();
        if (templates.Count != 3)
            return "template count " + templates.Count;
        TemplateInfo? forestInfo = templates.FirstOrDefault(t => t.Name == "Лесной");
        if (forestInfo is not { Description: "Тестовый лес", Mode: "Survival", HasKillLayer: true, BufferChunks: 7 })
            return "template descriptor " + (forestInfo?.ToString() ?? "нет");
        TemplateInfo? plainInfo = templates.FirstOrDefault(t => t.Name == "Plain");
        if (plainInfo is not { Description: "Простой мир", Mode: "Exploring", HasKillLayer: true, BufferChunks: 5 })
            return "template world folder " + (plainInfo?.ToString() ?? "нет");
        TemplateInfo? indexedInfo = templates.FirstOrDefault(t => t.Name == "Indexed");
        if (indexedInfo is not { Mode: "Story", BufferChunks: WorldTemplatesService.MaxBufferChunks })
            return "template index " + (indexedInfo?.ToString() ?? "нет");
        if (templates.Any(t => !WorldMetaReader.IsValidMode(t.Mode)))
            return "template invalid mode";

        // The UI copy must not be able to mutate the next read.
        templates.Clear();
        if (service.ListTemplates().Count != 3)
            return "template mutable copy";

        List<TemplateInfo>? notified = null;
        service.TemplatesChanged += list => notified = list;
        string added = Path.Combine(catalog.Root, "Added");
        Directory.CreateDirectory(added);
        File.WriteAllText(Path.Combine(added, "template.json"),
            "{\"name\":\"Новый\",\"mode\":\"Hardcore\"}");
        List<TemplateInfo> refreshed = service.Refresh();
        if (refreshed.Count != 4 || notified == null || notified.Count != 4
            || notified.All(t => t.Name != "Новый"))
            return "template change event";

        notified = null;
        service.Refresh();
        if (notified != null)
            return "template event without changes";

        // Two roots: the user template wins over the built-in one with the same name.
        using TestWorld userCatalog = TestWorld.Create("templates-user", seed: null);
        string userForest = Path.Combine(userCatalog.Root, "Лесной");
        Directory.CreateDirectory(userForest);
        File.WriteAllText(Path.Combine(userForest, "template.json"),
            "{\"name\":\"Лесной\",\"description\":\"Пользовательский лес\",\"mode\":\"Hardcore\"}");
        var merged = new WorldTemplatesService(new[] { catalog.Root, userCatalog.Root });
        List<TemplateInfo> mergedList = merged.ListTemplates();
        TemplateInfo? winner = mergedList.FirstOrDefault(t => t.Name == "Лесной");
        if (winner is not { Description: "Пользовательский лес", Mode: "Hardcore" })
            return "template two roots " + (winner?.ToString() ?? "нет");
        if (mergedList.All(t => t.Name != "Plain"))
            return "template two roots: встроенный шаблон потерян";
        if (!merged.IsInsideAnyRoot(userForest)
            || merged.IsInsideAnyRoot(Path.Combine(Path.GetTempPath(), "chunkbuilder-outside-template")))
            return "template roots check";

        return "ok";
    }

    static string CheckWorldTransfer()
    {
        using TestWorld source = TestWorld.Create("transfer-source", seed: null);
        using TestWorld restored = TestWorld.Create("transfer-restored", seed: null);
        WriteMetaWorld(source.Root, spawn: new HudPoint(8, -4, 16));
        ChunkFiles.WriteFilled(source.Root, 0, 0, 0, 8, 3);
        ChunkFiles.WriteFilled(source.Root, 1, 0, 0, 1, 1);
        WriteChest(source.Root, 40, 5, 40, new byte[] { 0, 0, 0, 0 });
        File.WriteAllBytes(Path.Combine(source.Root, "Sign"),
            SignFile.Build(new[] { new SignEntry(40, 5, 40, "transfer-sign") }));

        Dictionary<string, byte[]> before = SnapshotWorld(source.Root);
        using var stream = new MemoryStream();
        WorldTransferResult packed = WorldTransfer.PackToStream(source.Root, stream);
        if (packed.Files != before.Count || packed.Bytes <= 0 || stream.Length == 0)
            return "transfer pack counts " + packed.Files + "/" + before.Count;
        if (HasTempFiles(source.Root))
            return "transfer pack temp";

        stream.Position = 0;
        WorldTransferResult unpacked = WorldTransfer.UnpackFromStream(stream, restored.Root);
        if (unpacked.Files != before.Count || unpacked.Bytes != packed.Bytes)
            return "transfer unpack counts " + unpacked.Files + "/" + before.Count;
        if (!SameSnapshot(before, SnapshotWorld(restored.Root)))
            return "transfer round-trip bytes";
        if (HasTempFiles(restored.Root))
            return "transfer unpack temp";
        if (!Directory.Exists(Path.Combine(restored.Root, "0_0_0")))
            return "transfer region folder";

        // A traversal entry must be rejected before the first file is written.
        using TestWorld hostileTarget = TestWorld.Create("transfer-hostile", seed: null);
        using var hostile = new MemoryStream();
        using (var zip = new ZipArchive(hostile, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("../escape.txt").Open(), new UTF8Encoding(false));
            writer.Write("escape");
        }
        hostile.Position = 0;
        bool rejected = false;
        try
        {
            WorldTransfer.UnpackFromStream(hostile, hostileTarget.Root);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        if (!rejected || Directory.EnumerateFileSystemEntries(hostileTarget.Root).Any())
            return "transfer traversal accepted";

        stream.Position = 0;
        File.WriteAllText(Path.Combine(restored.Root, "occupied.txt"), "x");
        bool nonEmptyRejected = false;
        try
        {
            WorldTransfer.UnpackFromStream(stream, restored.Root);
        }
        catch (InvalidOperationException)
        {
            nonEmptyRejected = true;
        }
        if (!nonEmptyRejected)
            return "transfer non-empty target accepted";
        return "ok";
    }

    static string CheckMetaFacade()
    {
        using TestWorld world = TestWorld.Create("facade-meta", seed: null);
        using TestWorld data = TestWorld.Create("facade-meta-data", seed: null);
        WriteMetaWorld(world.Root);
        var service = new WorldMetaService(new DataPaths(data.Root));
        var edit = new WorldMetaEdit { Mode = "Hardcore" };
        OperationPlan plan = service.PlanMetaEdit(world.Root, edit);
        if (plan.Errors.Count != 0 || plan.ActionableCount != 1)
            return "facade plan " + string.Join("; ", plan.Errors);

        Dictionary<string, byte[]> before = SnapshotWorld(world.Root);
        OperationResult dry = service.ApplyMetaEdit(plan, edit, CancellationToken.None, dryRun: true);
        if (dry.Status != "dry-run" || !SameSnapshot(before, SnapshotWorld(world.Root)))
            return "facade dry-run " + dry.Status;

        OperationResult applied = service.ApplyMetaEdit(plan, edit, CancellationToken.None);
        if (applied.Status != "ok" || applied.Written != 1 || service.ReadMeta(world.Root).Mode != "Hardcore")
            return "facade apply " + applied.Status;
        return "ok";
    }

    /// <summary>World name = folder name: preview, backup, move and config updates stay in Core.</summary>
    static string CheckWorldRename()
    {
        using TestWorld parent = TestWorld.Create("rename-worlds", seed: null);
        using TestWorld data = TestWorld.Create("rename-data", seed: null);
        using TestWorld config = TestWorld.Create("rename-config", seed: null);
        var paths = new DataPaths(data.Root);
        string oldPath = Path.Combine(parent.Root, "OldWorld");
        string newPath = Path.Combine(parent.Root, "NewWorld");
        Directory.CreateDirectory(oldPath);
        WriteMetaWorld(oldPath);
        ChunkFiles.WriteFilled(oldPath, 0, 0, 0, 8, 3);
        WriteChest(oldPath, 40, 5, 40, new byte[] { 0, 0, 0, 0 });
        Dictionary<string, byte[]> before = SnapshotWorld(oldPath);

        var settings = new SettingsService(new ConfigPaths(config.Root));
        var recent = new RecentWorldsService(settings: settings);
        recent.Add(oldPath);
        settings.Update(s => s.LastWorld = oldPath);
        var service = new WorldRenameService(paths, recent, settings);

        WorldRenamePlan plan = service.BuildPlan(oldPath, "NewWorld");
        if (!plan.Ok || plan.OldPath != oldPath || plan.NewPath != newPath
            || plan.OldName != "OldWorld" || plan.NewName != "NewWorld"
            || plan.Files.Count != before.Count)
            return "rename plan " + string.Join("; ", plan.Errors);
        if (!Directory.Exists(oldPath) || Directory.Exists(newPath)
            || Journal.ReadAll(paths).Count != 0 || new BackupService(paths).ListAllBackups().Count != 0)
            return "rename plan wrote files";

        WorldRenameResult dry = service.Rename(plan, CancellationToken.None, null, dryRun: true);
        if (dry.Status != "dry-run" || !Directory.Exists(oldPath) || Directory.Exists(newPath)
            || Journal.ReadAll(paths).Count != 0 || new BackupService(paths).ListAllBackups().Count != 0)
            return "rename dry-run " + dry.Status;

        WorldRenameResult result = service.Rename(plan);
        if (!result.Ok || result.Status != "ok" || !Directory.Exists(newPath) || Directory.Exists(oldPath))
            return "rename result " + result.Status + " " + string.Join("; ", result.Errors);
        if (!SameSnapshot(before, SnapshotWorld(newPath)))
            return "rename bytes changed";
        if (HasTempFiles(parent.Root) || HasTempFiles(data.Root))
            return "rename tmpwrite left";

        List<JournalRecord> journal = Journal.ReadAll(paths);
        if (journal.Count != 1 || journal[0].Type != "rename" || journal[0].Status != "ok"
            || string.IsNullOrEmpty(journal[0].BackupPath))
            return "rename journal " + journal.Count;
        OperationMetadata? metadata = new BackupService(paths).ReadOperationMetadata(result.BackupPath);
        if (metadata == null || metadata.Type != "rename" || metadata.Files.Count != before.Count
            || !metadata.Parameters.TryGetValue("oldName", out string? oldName) || oldName != "OldWorld"
            || !metadata.Parameters.TryGetValue("newName", out string? newName) || newName != "NewWorld")
            return "rename backup metadata";
        var backedUp = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using (var archive = ZipFile.OpenRead(Path.Combine(result.BackupPath, "snapshot.zip")))
        {
            foreach (var entry in archive.Entries)
            {
                using Stream input = entry.Open();
                using var memory = new MemoryStream();
                input.CopyTo(memory);
                backedUp[entry.FullName] = memory.ToArray();
            }
        }
        if (!SameSnapshot(before, backedUp))
            return "rename backup bytes";

        List<WorldInfo> worlds = recent.GetRecentWorlds();
        if (worlds.Count != 1 || worlds[0].FullPath != newPath || !worlds[0].Exists)
            return "rename recent worlds";
        if (!string.Equals(settings.GetCurrent().LastWorld, newPath, StringComparison.Ordinal))
            return "rename LastWorld";

        Directory.CreateDirectory(Path.Combine(parent.Root, "Taken"));
        if (service.BuildPlan(newPath, "../escape").Ok || service.BuildPlan(newPath, "NewWorld").Ok
            || service.BuildPlan(newPath, "Taken").Ok)
            return "rename invalid names accepted";

        return "ok";
    }

    /// <summary>Templates stay read-only; copy goes through a plan, backup and stream transfer.</summary>
    static string CheckTemplateCopy()
    {
        using TestWorld catalog = TestWorld.Create("copy-templates", seed: null);
        using TestWorld data = TestWorld.Create("copy-data", seed: null);
        var paths = new DataPaths(data.Root);
        string forest = Path.Combine(catalog.Root, "Forest");
        Directory.CreateDirectory(forest);
        File.WriteAllText(Path.Combine(forest, "template.json"),
            "{\"name\":\"Лесной\",\"description\":\"Тестовый лес\",\"mode\":\"Survival\"}");
        File.WriteAllText(Path.Combine(forest, WorldMetaNames.Mode), "Survival");
        File.WriteAllText(Path.Combine(forest, WorldMetaNames.Seed), "forest-seed");
        ChunkFiles.WriteFilled(forest, 0, 0, 0, 8, 3);
        Dictionary<string, byte[]> sourceBefore = SnapshotWorld(forest);

        var templates = new WorldTemplatesService(templatesRoot: catalog.Root);
        TemplateInfo template = templates.ListTemplates().FirstOrDefault(t => t.Name == "Лесной")
            ?? throw new InvalidOperationException("template not found");
        if (!string.Equals(template.SourcePath, Path.GetFullPath(forest), StringComparison.Ordinal))
            return "template source path " + template.SourcePath;
        var service = new WorldTemplateCopyService(templates, paths);

        string destination = Path.Combine(data.Root, "destination");
        OperationPlan plan = service.BuildPlan(template, destination);
        if (plan.Errors.Count != 0 || plan.ActionableCount != sourceBefore.Count || plan.Overwrite.Count != 0
            || Directory.Exists(destination))
            return "template copy plan " + string.Join("; ", plan.Errors);

        OperationResult dry = service.CopyTo(template, destination, dryRun: true);
        if (dry.Status != "dry-run" || Directory.Exists(destination)
            || Journal.ReadAll(paths).Count != 0 || new BackupService(paths).ListAllBackups().Count != 0)
            return "template copy dry-run " + dry.Status;

        OperationResult applied = service.CopyTo(template, destination);
        if (!applied.Ok || applied.Status != "ok" || applied.Written != sourceBefore.Count)
            return "template copy result " + applied.Status + " " + string.Join("; ", applied.Errors);
        if (!SameSnapshot(sourceBefore, SnapshotWorld(destination)))
            return "template copy bytes";
        if (!SameSnapshot(sourceBefore, SnapshotWorld(forest)))
            return "template source mutated";
        List<JournalRecord> journal = Journal.ReadAll(paths);
        if (journal.Count != 1 || journal[0].Type != "copy" || journal[0].Status != "ok")
            return "template copy journal " + journal.Count;

        using var stream = new MemoryStream();
        WorldTransferResult packed = service.CopyToStream(template, stream);
        if (packed.Files != sourceBefore.Count || stream.Length == 0)
            return "template stream pack " + packed.Files;
        stream.Position = 0;
        string unpacked = Path.Combine(data.Root, "unpacked");
        WorldTransferResult unpackResult = service.CopyFromStream(stream, unpacked);
        if (unpackResult.Files != sourceBefore.Count || !SameSnapshot(sourceBefore, SnapshotWorld(unpacked)))
            return "template stream round-trip";

        File.WriteAllText(Path.Combine(destination, WorldMetaNames.Seed), "changed");
        OperationPlan overwritePlan = service.BuildPlan(template, destination, overwrite: true);
        if (overwritePlan.Errors.Count != 0 || !overwritePlan.Overwrite.Contains(WorldMetaNames.Seed))
            return "template overwrite plan " + string.Join("; ", overwritePlan.Errors);
        OperationResult overwritten = service.CopyTo(template, destination, overwrite: true);
        if (!overwritten.Ok || !SameSnapshot(sourceBefore, SnapshotWorld(destination)))
            return "template overwrite result " + overwritten.Status;
        if (new BackupService(paths).ListAllBackups().Count != 1)
            return "template overwrite backup";

        if (service.BuildPlan(template, destination).Errors.Count == 0)
            return "template non-empty target accepted";
        if (service.BuildPlan(template, Path.Combine(catalog.Root, "Inside")).Errors.Count == 0)
            return "template copy into catalog accepted";

        File.WriteAllText(Path.Combine(catalog.Root, "DescriptorOnly.json"),
            "{\"name\":\"Описание\",\"mode\":\"Story\"}");
        TemplateInfo descriptorOnly = new WorldTemplatesService(templatesRoot: catalog.Root)
            .ListTemplates().First(t => t.Name == "Описание");
        if (descriptorOnly.SourcePath.Length != 0
            || service.BuildPlan(descriptorOnly, Path.Combine(data.Root, "descriptor")).Errors.Count == 0)
            return "template descriptor-only source";

        if (HasTempFiles(catalog.Root) || HasTempFiles(data.Root))
            return "template copy tmpwrite left";
        return "ok";
    }
}
