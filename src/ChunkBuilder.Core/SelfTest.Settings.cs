using System.Text.Json;

namespace ChunkBuilder;

public static partial class SelfTest
{
    static string CheckStage10Settings()
    {
        string settings = CheckSettingsRoundTrip();
        if (settings != "ok")
            return settings;

        string recent = CheckRecentWorlds();
        if (recent != "ok")
            return recent;

        string rotation = CheckBackupRotation();
        if (rotation != "ok")
            return rotation;

        return CheckPlanDto();
    }

    static string CheckSettingsRoundTrip()
    {
        using TestWorld config = TestWorld.Create("settings", seed: null);
        var paths = new ConfigPaths(config.Root);
        var service = new SettingsService(paths);

        Settings defaults = service.GetCurrent();
        if (defaults.BackupLimitPerWorld != 20 || defaults.BufferChunks != 5
            || defaults.DefaultLighting != "SUN" || defaults.DefaultChunkConflict != "replace"
            || defaults.DefaultChestConflict != "skip")
            return "settings defaults";
        if (defaults.ScriptChunkWarningThreshold != 8192 || defaults.ScriptBackupMode != "touched"
            || defaults.ScriptDefaultLight != 1)
            return "settings script defaults";
        if (!File.Exists(paths.SettingsFile))
            return "settings file missing";
        if (Directory.EnumerateFiles(config.Root, "*" + AtomicFile.TempSuffix, SearchOption.AllDirectories).Any())
            return "settings tmpwrite left";

        int changed = 0;
        service.SettingsChanged += _ => changed++;
        service.Update(s => s with
        {
            LastWorld = "/tmp/selected-world",
            BackupRoot = "/tmp/backups",
            BackupLimitPerWorld = 7,
            BufferChunks = 2,
            KillLayerEnabled = true,
            LastBlockId = 8,
            LastData = 3,
            ScriptChunkWarningThreshold = 1234,
            ScriptBackupMode = "none",
            ScriptDefaultLight = 7
        });
        if (changed != 1)
            return "settings event " + changed;

        Settings roundTrip = new SettingsService(paths).GetCurrent();
        if (roundTrip.LastWorld != "/tmp/selected-world" || roundTrip.BackupLimitPerWorld != 7
            || roundTrip.BufferChunks != 2 || !roundTrip.KillLayerEnabled
            || roundTrip.LastBlockId != 8 || roundTrip.LastData != 3)
            return "settings round-trip";
        if (roundTrip.ScriptChunkWarningThreshold != 1234 || roundTrip.ScriptBackupMode != "none"
            || roundTrip.ScriptDefaultLight != 7)
            return "settings script round-trip";

        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(paths.SettingsFile)))
        {
            if (doc.RootElement.GetProperty("backupLimitPerWorld").GetInt32() != 7)
                return "settings json backup limit";
            if (doc.RootElement.GetProperty("lastBlockId").GetInt32() != 8)
                return "settings json last block";
            if (doc.RootElement.GetProperty("scriptChunkWarningThreshold").GetInt32() != 1234
                || doc.RootElement.GetProperty("scriptBackupMode").GetString() != "none"
                || doc.RootElement.GetProperty("scriptDefaultLight").GetInt32() != 7)
                return "settings json script";
        }

        service.Update(s => s with
        {
            ScriptChunkWarningThreshold = -5,
            ScriptBackupMode = "bogus",
            ScriptDefaultLight = 99
        });
        Settings normalized = service.GetCurrent();
        if (normalized.ScriptChunkWarningThreshold != 0 || normalized.ScriptBackupMode != "touched"
            || normalized.ScriptDefaultLight != 15)
            return "settings script normalize";
        if (new SettingsService(paths).GetCurrent().ScriptBackupMode != "touched")
            return "settings script normalize persisted";

        if (Directory.EnumerateFiles(config.Root, "*" + AtomicFile.TempSuffix, SearchOption.AllDirectories).Any())
            return "settings tmpwrite after update";

        const string broken = "{ \"backupLimitPerWorld\": ";
        File.WriteAllText(paths.SettingsFile, broken);
        Settings recovered = new SettingsService(paths).GetCurrent();
        if (recovered.BackupLimitPerWorld != 20 || recovered.LastWorld != null)
            return "settings recovery defaults";
        if (!File.Exists(paths.BadSettingsFile) || File.ReadAllText(paths.BadSettingsFile) != broken)
            return "settings .bad";
        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(paths.SettingsFile)))
        {
            if (doc.RootElement.GetProperty("backupLimitPerWorld").GetInt32() != 20)
                return "settings recreated json";
        }

        return "ok";
    }

    static string CheckRecentWorlds()
    {
        using TestWorld config = TestWorld.Create("recentconfig", seed: null);
        using TestWorld worlds = TestWorld.Create("recentworlds", seed: null);
        var paths = new ConfigPaths(config.Root);
        var settings = new SettingsService(paths);
        var service = new RecentWorldsService(settings: settings);

        int events = 0;
        service.RecentWorldsChanged += _ => events++;
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 12; i++)
        {
            string path = Path.Combine(worlds.Root, "w" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(path);
            service.Add(path, openedUtc: start.AddMinutes(i));
        }

        List<WorldInfo> first = service.GetRecentWorlds();
        if (first.Count != 10 || !first[0].FullPath.EndsWith("w11", StringComparison.Ordinal)
            || !first[^1].FullPath.EndsWith("w02", StringComparison.Ordinal))
            return "recent limit/order " + first.Count;
        if (!first[0].Exists)
            return "recent exists for actual folder";
        if (settings.GetCurrent().RecentWorlds.Count != 10)
            return "recent settings sync";

        string older = Path.Combine(worlds.Root, "w03");
        service.Add(older, openedUtc: start.AddDays(1));
        List<WorldInfo> afterDedup = service.GetRecentWorlds();
        if (afterDedup.Count != 10 || !afterDedup[0].FullPath.EndsWith("w03", StringComparison.Ordinal)
            || afterDedup.Count(x => x.FullPath.EndsWith("w03", StringComparison.Ordinal)) != 1)
            return "recent dedup/lru";

        string missing = Path.Combine(worlds.Root, "does-not-exist");
        service.Add(missing, openedUtc: start.AddDays(2));
        List<WorldInfo> afterMissing = service.GetRecentWorlds();
        if (afterMissing[0].Exists || !afterMissing[0].FullPath.EndsWith("does-not-exist", StringComparison.Ordinal))
            return "recent missing path";
        if (events < 14)
            return "recent events " + events;

        List<WorldInfo> persisted = new RecentWorldsService(settings: settings).GetRecentWorlds();
        if (persisted.Count != 10 || persisted[0].FullPath != afterMissing[0].FullPath)
            return "recent persistence";
        if (settings.GetCurrent().RecentWorlds[0] != persisted[0].FullPath)
            return "recent settings first";

        service.Remove(missing);
        if (service.GetRecentWorlds().Any(x => x.FullPath == missing))
            return "recent remove";

        return "ok";
    }

    static string CheckBackupRotation()
    {
        using TestWorld world = TestWorld.Create("rotworld");
        using TestWorld data = TestWorld.Create("rotdata", seed: null);
        ChunkFiles.WriteFilled(world.Root, 0, 0, 0, 8, 3);

        var paths = new DataPaths(data.Root);
        var backups = new BackupService(paths);
        string worldName = WorldPaths.WorldName(world.Root);
        string[] affected = { "0_0_0/0_0_0.chunk" };

        for (int i = 0; i < 4; i++)
        {
            backups.CreateBackup(world.Root, "op-rot-" + i, "fill",
                Array.Empty<string>(), affected, Array.Empty<string>());
        }

        var all = backups.ListBackups(worldName);
        if (all.Count != 4)
            return "rotation setup " + all.Count;
        BackupInfo newest = Ordered(all).First();
        var rotation = new BackupRotation(paths);

        IReadOnlyList<string> deleted = rotation.Rotate(worldName, 2, newest.BackupPath);
        if (deleted.Count != 2)
            return "rotation deleted " + deleted.Count;
        List<BackupInfo> left = backups.ListBackups(worldName);
        if (left.Count != 2 || left.Any(b => deleted.Contains(b.BackupPath, PathIdentity.Comparer)))
            return "rotation remaining " + left.Count;
        if (!Directory.Exists(newest.BackupPath))
            return "rotation removed current";
        JournalRecord? record = Journal.ReadAll(paths).LastOrDefault(r => r.Type == BackupRotation.JournalType);
        if (record == null || record.Status != "ok" || deleted.Any(d => !record.Files.Contains(d)))
            return "rotation journal";

        // Even an old nominated backup must survive; only the middle one goes away.
        for (int i = 0; i < 2; i++)
        {
            backups.CreateBackup(world.Root, "op-prot-" + i, "fill",
                Array.Empty<string>(), affected, Array.Empty<string>());
        }

        BackupInfo oldest = Ordered(backups.ListBackups(worldName)).Last();
        IReadOnlyList<string> second = rotation.Rotate(worldName, 2, oldest.BackupPath);
        if (second.Count != 1)
            return "rotation protected deleted " + second.Count;
        if (!Directory.Exists(oldest.BackupPath))
            return "rotation old current removed";
        if (backups.ListBackups(worldName).Count != 3)
            return "rotation protected remaining";
        if (Journal.ReadAll(paths).Count(r => r.Type == BackupRotation.JournalType) != 2)
            return "rotation journal second";

        return "ok";
    }

    static IOrderedEnumerable<BackupInfo> Ordered(List<BackupInfo> list)
        => list.OrderByDescending(b => b.CreatedUtc).ThenByDescending(b => b.BackupPath, StringComparer.Ordinal);

    static string CheckPlanDto()
    {
        using TestWorld world = TestWorld.Create("plandto");
        if (!HudPoint.TryParse("(0, 0, 0)", out HudPoint from, out string error))
            return error;
        if (!HudPoint.TryParse("(32, 0, 0)", out HudPoint to, out error))
            return error;

        ChunkSpan span = ChunkSpan.Between(from, to);
        BlockEntry stone = BlockResolver.FindId(8)!.Value;
        OperationPlan plan = FillOperation.BuildOperation(world.Root, span, stone, 0);
        OperationPlanDto dto = plan.ToDto();

        if (dto.ChunkCount != 2 || dto.ActionableCount != 2)
            return "plan dto counts " + dto.ChunkCount + "/" + dto.ActionableCount;
        if (dto.Blocks is not { MinX: 0, MaxX: 63, MinY: 0, MinZ: 0, MaxZ: 31 })
            return "plan dto blocks";
        if (dto.Hud is null || dto.Hud.From != new PlanPoint(0, 0, 0) || dto.Hud.To.X != 63)
            return "plan dto hud";
        if (dto.Create.Length != 2 || dto.Overwrite.Length != 0 || dto.Delete.Length != 0 || dto.Skip.Length != 0)
            return "plan dto actions";
        if (File.Exists(world.ChunkPath(0, 0, 0)) || File.Exists(world.ChunkPath(1, 0, 0)))
            return "plan dto wrote chunks";

        string json = JsonSerializer.Serialize(dto);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement blocks = doc.RootElement.GetProperty("blocks");
        if (blocks.GetProperty("minX").GetInt32() != 0 || blocks.GetProperty("maxX").GetInt32() != 63)
            return "plan dto json blocks";
        if (doc.RootElement.GetProperty("chunkCount").GetInt32() != 2)
            return "plan dto json chunk count";

        var scriptPlan = new OperationPlan
        {
            Type = OperationType.Script,
            WorldPath = world.Root,
            NeedsBackup = false
        };
        if (scriptPlan.ToDto().Type != "script")
            return "plan dto script type";

        return "ok";
    }
}
