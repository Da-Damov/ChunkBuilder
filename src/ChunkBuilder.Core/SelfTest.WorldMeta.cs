using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ChunkBuilder;

public static partial class SelfTest
{
    static readonly string[] ReadOnlyMeta = { "version", "time.dat", "beds", "Plants" };

    /// <summary>Meta-only synthetic world: no game, no real world, byte-level assertions.</summary>
    static string CheckWorldMeta()
    {
        using TestWorld world = TestWorld.Create("worldmeta", seed: null);
        using TestWorld data = TestWorld.Create("worldmetadata");
        var paths = new DataPaths(data.Root);
        var service = new WorldMetaService(paths);
        string root = world.Root;

        var initialSpawn = new HudPoint(8, -4, 16);
        WriteMetaWorld(root, spawn: initialSpawn);
        // Decoys: meta edits must never touch chunks, chests, Sign or region folders.
        ChunkFiles.WriteFilled(root, 0, 0, 0, 8, 3);
        WriteChest(root, 40, 5, 40, new byte[] { 1, 2, 3, 4 });
        byte[] signBytes = SignFile.Build(new[] { new SignEntry(40, 5, 40, "meta-sign") });
        File.WriteAllBytes(Path.Combine(root, "Sign"), signBytes);
        Dictionary<string, byte[]> nonMetaBefore = SnapshotNonMeta(root);
        Dictionary<string, byte[]> readOnlyBefore = SnapshotReadOnly(root);

        // --- read: values, sizes, no warnings on a valid meta-only world
        WorldMetaReadResult read = WorldMetaReader.Read(root);
        WorldMetaInfo info = read.Info;
        if (info.WorldPath != root || info.Version != "2" || info.Mode != "Survival" || info.Seed != "selftest")
            return "meta read text " + info.Version + "/" + info.Mode + "/" + info.Seed;
        if (info.Time != 0.5f || info.SpawnWorldX != 8 || info.SpawnWorldY != 16 || info.SpawnWorldZ != -4
            || info.Beds != 0 || info.Plants != 0)
            return "meta read values " + info.Time + "/" + info.SpawnWorldX + "," + info.SpawnWorldY + "," + info.SpawnWorldZ;
        if (info.Warnings.Count != 0 || info.InvalidFields.Count != 0)
            return "meta read warnings " + string.Join("; ", info.Warnings);
        if (read.Files.Count != 7)
            return "meta file count " + read.Files.Count;
        var expectedSizes = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["version"] = 1, ["mode"] = 8, ["seed.txt"] = 8,
            ["time.dat"] = 4, ["last.pos"] = 12, ["beds"] = 4, ["Plants"] = 4
        };
        foreach (string name in WorldMetaNames.All)
        {
            WorldMetaFileState? state = read.File(name);
            if (state is not { Exists: true, Valid: true, InvalidSize: false } || state.Size != expectedSizes[name])
                return "meta state " + name + " " + state?.Size + "/" + state?.Valid;
        }

        // --- mode only: byte-for-byte everything else, no BOM, no newline, backup only "mode"
        Dictionary<string, byte[]> before = SnapshotWorld(root);
        var modeEdit = new WorldMetaEdit { Mode = "Exploring" };
        OperationPlan modePlan = service.PlanMetaEdit(root, modeEdit);
        if (modePlan.Errors.Count != 0 || modePlan.ActionableCount != 1 || !modePlan.Overwrite.Contains("mode")
            || modePlan.Create.Count != 0 || modePlan.Delete.Count != 0)
            return "meta mode plan " + string.Join("; ", modePlan.Errors) + " files " + modePlan.ActionableCount;
        if (modePlan.Files.Any(f => ReadOnlyMeta.Contains(f.RelativePath, StringComparer.Ordinal)))
            return "meta mode plan includes read-only files";

        OperationResult modeResult = service.ApplyMetaEdit(root, modeEdit, CancellationToken.None);
        if (modeResult.Status != "ok" || modeResult.Written != 1 || modeResult.Failed != 0)
            return "meta mode result " + modeResult.Status + " " + modeResult.Written;
        if (!SameExcept(before, SnapshotWorld(root), "mode"))
            return "meta mode changed other files";
        if (!File.ReadAllBytes(Path.Combine(root, "mode")).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes("Exploring")))
            return "meta mode bytes";
        info = service.ReadMeta(root);
        if (info.Mode != "Exploring" || info.Seed != "selftest" || info.Time != 0.5f)
            return "meta mode repeat-read " + info.Mode;

        var backupService = new BackupService(paths);
        List<BackupInfo> backups = backupService.ListBackups(WorldPaths.WorldName(root));
        if (backups.Count != 1)
            return "meta backup count " + backups.Count;
        OperationMetadata? metadata = backupService.ReadOperationMetadata(backups[0].BackupPath);
        if (metadata == null || metadata.Files.Count != 1 || metadata.Files[0] != "mode" || metadata.Type != "meta")
            return "meta backup files " + (metadata == null ? "null" : string.Join(",", metadata.Files));
        using (var archive = ZipFile.OpenRead(Path.Combine(backups[0].BackupPath, "snapshot.zip")))
        {
            if (archive.Entries.Count != 1 || archive.Entries[0].FullName != "mode")
                return "meta snapshot entries " + archive.Entries.Count;
        }
        List<JournalRecord> journal = Journal.ReadAll(paths);
        if (journal.Count != 1 || journal[0].Type != "meta" || journal[0].Status != "ok")
            return "meta journal " + journal.Count;

        // --- seed: UTF-8 without BOM and without an extra newline
        const string newSeed = "новый_seed_✓";
        before = SnapshotWorld(root);
        var seedEdit = new WorldMetaEdit { Seed = newSeed };
        OperationPlan seedPlan = service.PlanMetaEdit(root, seedEdit);
        if (seedPlan.ActionableCount != 1 || seedPlan.Files.Any(f => ReadOnlyMeta.Contains(f.RelativePath, StringComparer.Ordinal)))
            return "meta seed plan";
        OperationResult seedResult = service.ApplyMetaEdit(root, seedEdit, CancellationToken.None);
        if (seedResult.Status != "ok" || seedResult.Written != 1 || !SameExcept(before, SnapshotWorld(root), "seed.txt"))
            return "meta seed result";
        byte[] seedBytes = File.ReadAllBytes(Path.Combine(root, "seed.txt"));
        if (!seedBytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(newSeed)))
            return "meta seed bytes";
        if (service.ReadMeta(root).Seed != newSeed)
            return "meta seed repeat-read";

        // --- spawn: HUD (120, -30, 64) -> last.pos world (120, 64, -30)
        before = SnapshotWorld(root);
        var hud = new HudPoint(120, -30, 64);
        var spawnEdit = new WorldMetaEdit { SpawnHud = hud };
        OperationPlan spawnPlan = service.PlanMetaEdit(root, spawnEdit);
        if (spawnPlan.ActionableCount != 1 || spawnPlan.Files.Any(f => ReadOnlyMeta.Contains(f.RelativePath, StringComparer.Ordinal)))
            return "meta spawn plan";
        OperationResult spawnResult = service.ApplyMetaEdit(root, spawnEdit, CancellationToken.None);
        if (spawnResult.Status != "ok" || spawnResult.Written != 1 || !SameExcept(before, SnapshotWorld(root), "last.pos"))
            return "meta spawn result";
        byte[] spawnBytes = File.ReadAllBytes(Path.Combine(root, "last.pos"));
        if (spawnBytes.Length != 12
            || SingleAt(spawnBytes, 0) != 120 || SingleAt(spawnBytes, 4) != 64 || SingleAt(spawnBytes, 8) != -30)
            return "meta spawn bytes";
        info = service.ReadMeta(root);
        if (info.SpawnWorldX != 120 || info.SpawnWorldY != 64 || info.SpawnWorldZ != -30)
            return "meta spawn repeat-read " + info.SpawnWorldX + "," + info.SpawnWorldY + "," + info.SpawnWorldZ;

        // --- there are no edit flags for version/time.dat/beds/Plants: empty edit writes nothing
        OperationPlan emptyPlan = service.PlanMetaEdit(root, new WorldMetaEdit());
        if (emptyPlan.ActionableCount != 0 || emptyPlan.Errors.Count != 0
            || emptyPlan.Files.Any(f => ReadOnlyMeta.Contains(f.RelativePath, StringComparer.Ordinal)))
            return "meta empty plan " + emptyPlan.ActionableCount;
        before = SnapshotWorld(root);
        int journalBefore = Journal.ReadAll(paths).Count;
        int backupsBefore = backupService.ListAllBackups().Count;
        OperationResult emptyResult = service.ApplyMetaEdit(root, new WorldMetaEdit(), CancellationToken.None);
        if (emptyResult.Written != 0 || emptyResult.Status != "ok" || !SameSnapshot(before, SnapshotWorld(root)))
            return "meta empty result";
        if (Journal.ReadAll(paths).Count != journalBefore || backupService.ListAllBackups().Count != backupsBefore)
            return "meta empty wrote journal/backup";

        // --- Plants is read-only: odd size stays silent, does not block an edit and is never repaired
        string plantsPath = Path.Combine(root, WorldMetaNames.Plants);
        byte[] savedPlants = File.ReadAllBytes(plantsPath);
        foreach (byte[] sample in new[]
                 {
                     Array.Empty<byte>(),
                     new byte[] { 1, 2, 3 },
                     new byte[] { 7, 0, 0, 0, 9, 9, 9, 9 }
                 })
        {
            File.WriteAllBytes(plantsPath, sample);
            WorldMetaReadResult lenient = WorldMetaReader.Read(root);
            if (lenient.Info.InvalidFields.Count != 0
                || lenient.Info.Warnings.Any(w => w.Contains(WorldMetaNames.Plants, StringComparison.Ordinal)))
                return "meta Plants checked " + string.Join("; ", lenient.Info.Warnings);
            WorldMetaFileState? plantsState = lenient.File(WorldMetaNames.Plants);
            if (plantsState is not { Exists: true, Valid: true, InvalidSize: false } || plantsState.Size != sample.Length)
                return "meta Plants state " + plantsState?.Size;
            if (lenient.Info.Plants != 0)
                return "meta Plants value " + lenient.Info.Plants.ToString(CultureInfo.InvariantCulture);

            before = SnapshotWorld(root);
            OperationResult lenientResult = service.ApplyMetaEdit(root, new WorldMetaEdit { Mode = "Story" },
                CancellationToken.None);
            if (lenientResult.Status != "ok" || lenientResult.Written != 1
                || !SameExcept(before, SnapshotWorld(root), "mode"))
                return "meta Plants blocked edit " + lenientResult.Status;
        }

        // Missing Plants is also silent; a mode edit must not create the file.
        File.Delete(plantsPath);
        WorldMetaReadResult missingPlants = WorldMetaReader.Read(root);
        if (missingPlants.Info.InvalidFields.Count != 0
            || missingPlants.Info.Warnings.Any(w => w.Contains(WorldMetaNames.Plants, StringComparison.Ordinal))
            || missingPlants.Info.Plants != 0
            || missingPlants.File(WorldMetaNames.Plants) is not { Exists: false })
            return "meta Plants missing checked";
        before = SnapshotWorld(root);
        OperationResult afterMissing = service.ApplyMetaEdit(root, new WorldMetaEdit { Seed = "без-Plants" },
            CancellationToken.None);
        if (afterMissing.Status != "ok" || afterMissing.Written != 1 || !SameExcept(before, SnapshotWorld(root), "seed.txt"))
            return "meta Plants missing blocked edit " + afterMissing.Status;
        File.WriteAllBytes(plantsPath, savedPlants);

        // --- Beds is read-only too: odd size and missing file are silent and never repaired
        string bedsPath = Path.Combine(root, WorldMetaNames.Beds);
        byte[] savedBeds = File.ReadAllBytes(bedsPath);
        foreach (byte[] sample in new[]
                 {
                     Array.Empty<byte>(),
                     new byte[] { 1, 2, 3 },
                     new byte[] { 7, 0, 0, 0, 9, 9, 9, 9 }
                 })
        {
            File.WriteAllBytes(bedsPath, sample);
            WorldMetaReadResult lenient = WorldMetaReader.Read(root);
            if (lenient.Info.InvalidFields.Count != 0
                || lenient.Info.Warnings.Any(w => w.Contains(WorldMetaNames.Beds, StringComparison.Ordinal)))
                return "meta Beds checked " + string.Join("; ", lenient.Info.Warnings);
            WorldMetaFileState? bedsState = lenient.File(WorldMetaNames.Beds);
            if (bedsState is not { Exists: true, Valid: true, InvalidSize: false } || bedsState.Size != sample.Length)
                return "meta Beds state " + bedsState?.Size;
            if (lenient.Info.Beds != 0)
                return "meta Beds value " + lenient.Info.Beds.ToString(CultureInfo.InvariantCulture);

            before = SnapshotWorld(root);
            OperationResult lenientResult = service.ApplyMetaEdit(root, new WorldMetaEdit { Mode = "Story" },
                CancellationToken.None);
            if (lenientResult.Status != "ok" || lenientResult.Written != 1
                || !SameExcept(before, SnapshotWorld(root), "mode"))
                return "meta Beds blocked edit " + lenientResult.Status;
        }

        File.Delete(bedsPath);
        WorldMetaReadResult missingBeds = WorldMetaReader.Read(root);
        if (missingBeds.Info.InvalidFields.Count != 0
            || missingBeds.Info.Warnings.Any(w => w.Contains(WorldMetaNames.Beds, StringComparison.Ordinal))
            || missingBeds.Info.Beds != 0
            || missingBeds.File(WorldMetaNames.Beds) is not { Exists: false })
            return "meta Beds missing checked";
        before = SnapshotWorld(root);
        OperationResult afterMissingBeds = service.ApplyMetaEdit(root, new WorldMetaEdit { Seed = "без-beds" },
            CancellationToken.None);
        if (afterMissingBeds.Status != "ok" || afterMissingBeds.Written != 1 || !SameExcept(before, SnapshotWorld(root), "seed.txt"))
            return "meta Beds missing blocked edit " + afterMissingBeds.Status;
        File.WriteAllBytes(bedsPath, savedBeds);

        // --- dry-run: no files, no backup, no journal
        before = SnapshotWorld(root);
        journalBefore = Journal.ReadAll(paths).Count;
        backupsBefore = backupService.ListAllBackups().Count;
        OperationResult dry = service.ApplyMetaEdit(root, new WorldMetaEdit { Mode = "Story" },
            CancellationToken.None, null, dryRun: true);
        if (dry.Status != "dry-run" || dry.Written != 0 || !SameSnapshot(before, SnapshotWorld(root)))
            return "meta dry-run result";
        if (Journal.ReadAll(paths).Count != journalBefore || backupService.ListAllBackups().Count != backupsBefore)
            return "meta dry-run wrote journal/backup";

        // --- unknown size is InvalidField and rejects every edit; only last.pos can be forced back
        foreach (string field in new[] { WorldMetaNames.Time, WorldMetaNames.Spawn })
        {
            string path = Path.Combine(root, field);
            byte[] original = File.ReadAllBytes(path);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            WorldMetaReadResult badRead = WorldMetaReader.Read(root);
            WorldMetaInfo badInfo = badRead.Info;
            if (!badInfo.InvalidFields.Contains(field) || badRead.File(field)?.InvalidSize != true)
                return "meta invalid field " + field + " " + string.Join(",", badInfo.InvalidFields);

            before = SnapshotWorld(root);
            var rejectedEdit = new WorldMetaEdit { Mode = "Hardcore" };
            OperationPlan rejectedPlan = service.PlanMetaEdit(root, rejectedEdit);
            if (rejectedPlan.Errors.Count == 0 || rejectedPlan.ActionableCount != 0)
                return "meta invalid plan " + field;
            OperationResult rejected = service.ApplyMetaEdit(root, rejectedEdit, CancellationToken.None);
            if (rejected.Status != "error" || rejected.Written != 0 || !SameSnapshot(before, SnapshotWorld(root)))
                return "meta invalid write " + field + " " + rejected.Status;

            if (field == WorldMetaNames.Spawn)
            {
                WorldMetaEdit forced = new() { SpawnHud = new HudPoint(1, 2, 3), ForceUnknownMeta = true };
                OperationPlan forcedPlan = service.PlanMetaEdit(root, forced);
                if (forcedPlan.Errors.Count != 0 || forcedPlan.ActionableCount != 1
                    || forcedPlan.Files.Any(f => ReadOnlyMeta.Contains(f.RelativePath, StringComparer.Ordinal)))
                    return "meta forced plan " + field + " " + string.Join("; ", forcedPlan.Errors);
                OperationResult forcedResult = service.ApplyMetaEdit(root, forced, CancellationToken.None);
                if (forcedResult.Status != "ok" || forcedResult.Written != 1)
                    return "meta forced result " + field + " " + forcedResult.Status;
                if (WorldMetaReader.ReadInfo(root).InvalidFields.Contains(field))
                    return "meta forced repeat-read " + field;
            }

            File.WriteAllBytes(path, original);
            if (WorldMetaReader.ReadInfo(root).InvalidFields.Count != 0)
                return "meta invalid restore " + field;
        }

        if (HasTempFiles(root) || HasTempFiles(data.Root))
            return "meta tmpwrite left";
        if (!SameSnapshot(nonMetaBefore, SnapshotNonMeta(root)))
            return "meta edit touched chunk/chest/Sign/region";
        if (!SameSnapshot(readOnlyBefore, SnapshotReadOnly(root)))
            return "meta edit touched version/time.dat/beds/Plants";

        return "ok";
    }

    static void WriteMetaWorld(string root, string version = "2", string mode = "Survival", string seed = "selftest",
        float time = 0.5f, HudPoint? spawn = null, int beds = 0, int plants = 0)
    {
        HudPoint point = spawn ?? new HudPoint(0, 0, 0);
        File.WriteAllBytes(Path.Combine(root, "version"), Encoding.UTF8.GetBytes(version));
        File.WriteAllBytes(Path.Combine(root, "mode"), Encoding.UTF8.GetBytes(mode));
        File.WriteAllBytes(Path.Combine(root, "seed.txt"), Encoding.UTF8.GetBytes(seed));
        File.WriteAllBytes(Path.Combine(root, "time.dat"), FloatBytes(time));

        byte[] position = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(position.AsSpan(0, 4), BitConverter.SingleToInt32Bits(point.WorldX));
        BinaryPrimitives.WriteInt32LittleEndian(position.AsSpan(4, 4), BitConverter.SingleToInt32Bits(point.WorldY));
        BinaryPrimitives.WriteInt32LittleEndian(position.AsSpan(8, 4), BitConverter.SingleToInt32Bits(point.WorldZ));
        File.WriteAllBytes(Path.Combine(root, "last.pos"), position);
        File.WriteAllBytes(Path.Combine(root, "beds"), IntBytes(beds));
        File.WriteAllBytes(Path.Combine(root, "Plants"), IntBytes(plants));
    }

    static byte[] FloatBytes(float value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));
        return bytes;
    }

    static byte[] IntBytes(int value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    static float SingleAt(byte[] bytes, int offset)
        => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4)));

    static Dictionary<string, byte[]> SnapshotReadOnly(string root)
    {
        var snapshot = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string field in ReadOnlyMeta)
        {
            string path = Path.Combine(root, field);
            if (File.Exists(path))
                snapshot[field] = File.ReadAllBytes(path);
        }

        return snapshot;
    }

    static Dictionary<string, byte[]> SnapshotNonMeta(string root)
    {
        var snapshot = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, byte[]> pair in SnapshotWorld(root))
        {
            if (!WorldMetaNames.IsMetaFile(Path.GetFileName(pair.Key)))
                snapshot[pair.Key] = pair.Value;
        }

        return snapshot;
    }

    static bool SameExcept(Dictionary<string, byte[]> before, Dictionary<string, byte[]> after, params string[] allowed)
    {
        if (before.Count != after.Count)
            return false;
        foreach (KeyValuePair<string, byte[]> pair in before)
        {
            if (allowed.Contains(pair.Key, StringComparer.Ordinal))
                continue;
            if (!after.TryGetValue(pair.Key, out byte[]? current) || !current.AsSpan().SequenceEqual(pair.Value))
                return false;
        }

        return true;
    }
}
