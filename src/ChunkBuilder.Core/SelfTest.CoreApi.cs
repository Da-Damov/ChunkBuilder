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
}
