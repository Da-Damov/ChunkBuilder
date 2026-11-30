namespace ChunkBuilder;

public static partial class SelfTest
{
    /// <summary>
    /// Headless checks for the four user-facing world actions: default archive folders, the
    /// delete/copy cut modes and the conflict choice exposed by world-to-world copy.
    /// </summary>
    static string CheckWorldActions()
    {
        string outputs = CheckArtifactOutputs();
        if (outputs != "ok")
            return outputs;

        string cut = CheckCutModes();
        if (cut != "ok")
            return cut;

        string light = CheckCutLightArgument();
        if (light != "ok")
            return light;

        string cutFolderCheck = CheckCutFolderContract();
        if (cutFolderCheck != "ok")
            return cutFolderCheck;

        string cutLayout = CheckCutWorldLayout();
        if (cutLayout != "ok")
            return cutLayout;

        string conflicts = CheckCopyConflictChoice();
        if (conflicts != "ok")
            return conflicts;

        string backupScope = CheckManualBackupScope();
        if (backupScope != "ok")
            return backupScope;

        return "ok";
    }

    static string CheckManualBackupScope()
    {
        using TestWorld world = TestWorld.Create("backup-scope");
        using TestWorld data = TestWorld.Create("backup-scope-data");
        var paths = new DataPaths(data.Root);
        paths.EnsureCreated();
        var backups = new BackupService(paths);
        Directory.CreateDirectory(Path.GetDirectoryName(world.ChunkPath(0, 0, 0))!);
        File.WriteAllBytes(world.ChunkPath(0, 0, 0), ChunkFiles.CreatePayload(8, 3));

        BackupPlan whole = backups.BuildPlan(world.Root, BackupScope.WholeWorld);
        if (!whole.Ok || whole.Files.Count != 2 || whole.ChunkCount != 1
            || !whole.Files.Contains("seed.txt", StringComparer.Ordinal)
            || !whole.Files.Contains("0_0_0/0_0_0.chunk", StringComparer.Ordinal))
            return "whole-world backup plan: " + string.Join("; ", whole.Errors);

        BackupPlan range = backups.BuildPlan(world.Root, BackupScope.CurrentRange, SmallSpan());
        if (!range.Ok || range.Files.Count != 1 || range.ChunkCount != 1
            || !string.Equals(range.Files[0], "0_0_0/0_0_0.chunk", StringComparison.Ordinal))
            return "range backup plan: " + string.Join("; ", range.Errors);

        BackupInfo info = backups.CreateBackup(whole, "scope-test", "manual");
        if (info.FileCount != 2 || !File.Exists(Path.Combine(info.BackupPath, "snapshot.zip")))
            return "manual backup snapshot: " + info.BackupPath;

        return "ok";
    }

    static string CheckArtifactOutputs()
    {
        using TestWorld world = TestWorld.Create("artifact-world", seed: null);
        using TestWorld data = TestWorld.Create("artifact-data", seed: null);
        var paths = new DataPaths(data.Root);
        paths.EnsureCreated();
        if (!Directory.Exists(paths.CutDir) || !Directory.Exists(paths.ExportDir))
            return "default archive folders not created";

        string export = WorldArtifactPaths.Resolve(paths, null, null, world.Root, cut: false);
        if (!string.Equals(Path.GetDirectoryName(export), paths.ExportDir, StringComparison.Ordinal))
            return "default export folder: " + export;
        if (!export.EndsWith(WorldArtifactPaths.ArchiveExtension, StringComparison.OrdinalIgnoreCase))
            return "default export extension: " + export;

        string cut = WorldArtifactPaths.Resolve(paths, null, null, world.Root, cut: true);
        if (!string.Equals(cut, paths.CutDir, StringComparison.Ordinal))
            return "default cut folder: " + cut;
        string cutNamed = WorldArtifactPaths.Resolve(paths, null, "hall", world.Root, cut: true);
        if (!string.Equals(cutNamed, paths.CutDir, StringComparison.Ordinal))
            return "cut name must not create an archive: " + cutNamed;
        string cutWorld = WorldArtifactPaths.CutWorldFolder(cut, world.Root);
        if (!string.Equals(cutWorld, Path.Combine(paths.CutDir, WorldPaths.WorldName(world.Root)), StringComparison.Ordinal))
            return "cut world folder: " + cutWorld;

        string named = WorldArtifactPaths.Resolve(paths, null, "hall", world.Root, cut: false);
        if (!string.Equals(Path.GetFileName(named), "hall.bsbuild", StringComparison.Ordinal))
            return "named archive: " + named;

        string explicitPath = Path.Combine(data.Root, "custom-cut");
        string explicitCut = WorldArtifactPaths.Resolve(paths, explicitPath, "ignored", world.Root, cut: true);
        if (!string.Equals(explicitCut, Path.GetFullPath(explicitPath), StringComparison.Ordinal))
            return "explicit --out lost: " + explicitCut;

        bool rejected = false;
        try
        {
            WorldArtifactPaths.Resolve(paths, null, "../evil", world.Root, cut: false);
        }
        catch (ArgumentException)
        {
            rejected = true;
        }

        if (!rejected)
            return "unsafe archive name accepted";

        return "ok";
    }

    static string CheckCutModes()
    {
        using TestWorld world = TestWorld.Create("cut-modes");
        using TestWorld data = TestWorld.Create("cut-modes-data");
        var paths = new DataPaths(data.Root);

        byte[] first = ChunkFiles.CreatePayload(8, 3);
        byte[] second = ChunkFiles.CreatePayload(9, 4);
        Directory.CreateDirectory(Path.GetDirectoryName(world.ChunkPath(0, 0, 0))!);
        File.WriteAllBytes(world.ChunkPath(0, 0, 0), first);
        File.WriteAllBytes(world.ChunkPath(1, 0, 0), second);
        byte[] insideChest = { 1, 2, 3, 4 };
        WriteChest(world.Root, 10, 5, 20, insideChest);
        byte[] signBytes = SignFile.Build(new[]
        {
            new SignEntry(10, 5, 20, "inside"),
            new SignEntry(200, 5, 40, "outside")
        });
        string signPath = SignFile.SignPath(world.Root);
        File.WriteAllBytes(signPath, signBytes);

        Dictionary<string, byte[]> before = SnapshotWorld(world.Root);
        ChunkSpan span = SmallSpan();

        // --copy: raw chunk/chest files are staged in Cut and verified, the world stays intact.
        string copyFolder = Path.Combine(data.Root, "copy-only");
        CutResult copy = CutOperation.Run(world.Root, span, copyFolder, CutOperation.DefaultLight,
            CutMode.Copy, paths, new OperationOptions());
        if (!copy.Ok || copy.Verify?.Ok != true)
            return "cut copy mode: " + copy.Status + " " + string.Join("; ", copy.Errors);
        if (!SameSnapshot(before, SnapshotWorld(world.Root)))
            return "cut copy mode changed world";
        if (copy.Plan?.Replace is not { NeedsBackup: false }
            || copy.Replace == null || copy.Replace.Written != 0 || copy.Replace.Deleted != 0)
            return "cut copy mode wrote world files";
        string copyWorld = Path.Combine(copyFolder, WorldPaths.WorldName(world.Root));
        if (!string.Equals(copy.Plan?.OutPath, copyWorld, StringComparison.Ordinal)
            || !string.Equals(copy.ArchivePath, copyWorld, StringComparison.Ordinal))
            return "cut copy folder path: " + copy.ArchivePath;
        string copiedChunk = Path.Combine(copyWorld, "0_0_0", "0_0_0.chunk");
        if (!File.Exists(copiedChunk) || !File.ReadAllBytes(copiedChunk).AsSpan().SequenceEqual(first))
            return "cut copy folder bytes";
        string copiedSign = Path.Combine(copyWorld, "Sign");
        if (!File.Exists(copiedSign) || !File.ReadAllBytes(copiedSign).AsSpan().SequenceEqual(signBytes)
            || copy.Export?.HasSign != true)
            return "cut copy folder Sign";
        if (Directory.EnumerateFiles(copyFolder, "*.bsbuild", SearchOption.AllDirectories).Any())
            return "cut copy wrote .bsbuild";

        // Default world action: delete chunk files after the Cut copy is proven.
        string deleteFolder = Path.Combine(data.Root, "delete");
        CutResult deleted = CutOperation.Run(world.Root, span, deleteFolder, CutOperation.DefaultLight,
            CutMode.Delete, paths, new OperationOptions());
        if (!deleted.Ok || deleted.Verify?.Ok != true)
            return "cut delete mode: " + deleted.Status + " " + string.Join("; ", deleted.Errors);
        if (File.Exists(world.ChunkPath(0, 0, 0)) || File.Exists(world.ChunkPath(1, 0, 0)))
            return "cut delete mode left chunk files";
        if (File.Exists(Path.Combine(world.Root, "0_0_0", "10_5_20.chest")))
            return "cut delete mode left chest";
        SignReadResult afterDelete = SignFile.ReadFile(signPath);
        if (!afterDelete.CanRewrite || afterDelete.Signs.Count != 1 || afterDelete.Signs[0].Text != "outside")
            return "cut delete mode sign cleanup";
        if (string.IsNullOrEmpty(deleted.BackupPath))
            return "cut delete mode has no backup";

        string deleteWorld = Path.Combine(deleteFolder, WorldPaths.WorldName(world.Root));
        string stagedFirst = Path.Combine(deleteWorld, "0_0_0", "0_0_0.chunk");
        string stagedSecond = Path.Combine(deleteWorld, "0_0_0", "1_0_0.chunk");
        string stagedChest = Path.Combine(deleteWorld, "0_0_0", "10_5_20.chest");
        if (!File.ReadAllBytes(stagedFirst).AsSpan().SequenceEqual(first)
            || !File.ReadAllBytes(stagedSecond).AsSpan().SequenceEqual(second)
            || !File.ReadAllBytes(stagedChest).AsSpan().SequenceEqual(insideChest))
            return "cut delete folder lost original bytes";
        // Cut keeps the Sign bytes from before phase B, while the world's Sign is cleaned.
        if (!File.ReadAllBytes(Path.Combine(deleteWorld, "Sign")).AsSpan().SequenceEqual(signBytes))
            return "cut delete folder Sign bytes";

        Dictionary<string, byte[]> backup = ReadZip(Path.Combine(deleted.BackupPath, "snapshot.zip"));
        if (!backup.TryGetValue("0_0_0/0_0_0.chunk", out byte[]? savedFirst)
            || !savedFirst.AsSpan().SequenceEqual(first))
            return "cut delete backup lost chunk";
        if (!backup.TryGetValue("0_0_0/10_5_20.chest", out byte[]? savedChest)
            || !savedChest.AsSpan().SequenceEqual(insideChest))
            return "cut delete backup lost chest";

        RestoreResult restored = new RestoreService(paths).Restore(deleted.BackupPath, new OperationOptions());
        if (restored.Status != "ok")
            return "cut delete restore: " + restored.Status;
        if (!SameSnapshot(before, SnapshotWorld(world.Root)))
            return "cut delete restore mismatch";

        return "ok";
    }

    /// <summary>
    /// UI passes one data byte for every operation. It can be a block's data (0..255), not an Air
    /// light: only CutMode.Air may validate it. Delete/Copy must still build and run a valid plan.
    /// </summary>
    static string CheckCutLightArgument()
    {
        const byte uiBlockData = 128; // valid block data, invalid Air light
        using TestWorld world = TestWorld.Create("cut-light");
        using TestWorld data = TestWorld.Create("cut-light-data");
        var paths = new DataPaths(data.Root);
        ChunkSpan span = SmallSpan();

        byte[] original = ChunkFiles.CreatePayload(8, uiBlockData);
        Directory.CreateDirectory(Path.GetDirectoryName(world.ChunkPath(0, 0, 0))!);
        File.WriteAllBytes(world.ChunkPath(0, 0, 0), original);
        byte[] chestBytes = { 9, 9, 9 };
        WriteChest(world.Root, 10, 5, 20, chestBytes);
        Dictionary<string, byte[]> before = SnapshotWorld(world.Root);

        CutPlan copyPlan = CutOperation.BuildPlan(world.Root, span,
            Path.Combine(data.Root, "copy-plan.bsbuild"), uiBlockData, CutMode.Copy);
        if (!copyPlan.Ok)
            return "cut copy plan with block data: " + string.Join("; ", copyPlan.Errors);
        if (copyPlan.Light != CutOperation.DefaultLight || copyPlan.Mode != CutMode.Copy)
            return "cut copy plan light/mode: " + copyPlan.Light + "/" + copyPlan.Mode;
        if (copyPlan.Replace is not { NeedsBackup: false }
            || copyPlan.Replace.Files.Any(f => f.Action is PlanAction.Create or PlanAction.Overwrite))
            return "cut copy plan writes world";
        if (!SameSnapshot(before, SnapshotWorld(world.Root)))
            return "cut copy plan changed world";

        CutPlan deletePlan = CutOperation.BuildPlan(world.Root, span,
            Path.Combine(data.Root, "delete-plan.bsbuild"), uiBlockData, CutMode.Delete);
        if (!deletePlan.Ok)
            return "cut delete plan with block data: " + string.Join("; ", deletePlan.Errors);
        if (deletePlan.Light != CutOperation.DefaultLight || deletePlan.Mode != CutMode.Delete)
            return "cut delete plan light/mode: " + deletePlan.Light + "/" + deletePlan.Mode;
        if (deletePlan.Replace?.Overwrite.Count != 0 || deletePlan.Replace.Create.Count != 0)
            return "cut delete plan writes air";
        if (!deletePlan.Replace.Delete.Contains("0_0_0/0_0_0.chunk", StringComparer.Ordinal)
            || !deletePlan.Replace.Delete.Contains("0_0_0/10_5_20.chest", StringComparer.Ordinal))
            return "cut delete plan misses chunk/chest delete";

        CutPlan airPlan = CutOperation.BuildPlan(world.Root, span,
            Path.Combine(data.Root, "air-plan.bsbuild"), uiBlockData, CutMode.Air);
        if (airPlan.Ok || !airPlan.Errors.Exists(e => e.Contains("--light", StringComparison.Ordinal)))
            return "cut air accepted invalid light";
        CutPlan airMaxPlan = CutOperation.BuildPlan(world.Root, span,
            Path.Combine(data.Root, "air-max.bsbuild"), 12, CutMode.Air);
        if (!airMaxPlan.Ok || airMaxPlan.Light != 12)
            return "cut air rejected max light: " + string.Join("; ", airMaxPlan.Errors);

        CutResult copy = CutOperation.Run(world.Root, span,
            Path.Combine(data.Root, "copy-run.bsbuild"), uiBlockData, CutMode.Copy, paths,
            new OperationOptions());
        if (!copy.Ok || copy.Verify?.Ok != true)
            return "cut copy run with block data: " + copy.Status + " " + string.Join("; ", copy.Errors);
        if (!SameSnapshot(before, SnapshotWorld(world.Root)))
            return "cut copy run changed world";

        string archive = Path.Combine(data.Root, "delete-run.bsbuild");
        CutResult deleted = CutOperation.Run(world.Root, span, archive, uiBlockData, CutMode.Delete,
            paths, new OperationOptions());
        if (!deleted.Ok || deleted.Plan?.Light != CutOperation.DefaultLight)
            return "cut delete run with block data: " + deleted.Status + " " + string.Join("; ", deleted.Errors);
        if (File.Exists(world.ChunkPath(0, 0, 0))
            || File.Exists(Path.Combine(world.Root, "0_0_0", "10_5_20.chest")))
            return "cut delete run left chunk/chest";

        string archiveWorld = Path.Combine(archive, WorldPaths.WorldName(world.Root));
        string staged = Path.Combine(archiveWorld, "0_0_0", "0_0_0.chunk");
        string stagedChest = Path.Combine(archiveWorld, "0_0_0", "10_5_20.chest");
        if (!File.ReadAllBytes(staged).AsSpan().SequenceEqual(original)
            || !File.ReadAllBytes(stagedChest).AsSpan().SequenceEqual(chestBytes))
            return "cut delete run folder lost bytes";

        if (string.IsNullOrEmpty(deleted.BackupPath))
            return "cut delete run has no backup";
        Dictionary<string, byte[]> backup = ReadZip(Path.Combine(deleted.BackupPath, "snapshot.zip"));
        if (!backup.TryGetValue("0_0_0/0_0_0.chunk", out byte[]? saved)
            || !saved.AsSpan().SequenceEqual(original))
            return "cut delete run backup lost chunk";

        return "ok";
    }

    /// <summary>
    /// Cut deposits raw files into Cut/&lt;world name&gt;: Sign plus region folders with negative
    /// coordinates and chests, no .bsbuild. Repeated cut keeps the first folder and writes a
    /// &lt;world name&gt;-2 sibling; a Cut folder inside the world is rejected.
    /// </summary>
    static string CheckCutFolderContract()
    {
        using TestWorld world = TestWorld.Create("cut-folder");
        using TestWorld data = TestWorld.Create("cut-folder-data");
        var paths = new DataPaths(data.Root);
        paths.EnsureCreated();

        byte[] first = ChunkFiles.CreatePayload(8, 3);
        byte[] second = ChunkFiles.CreatePayload(9, 4);
        byte[] chestBytes = { 1, 2, 3, 4 };
        byte[] outsideChest = { 5, 6, 7, 8 };
        ChunkFiles.WriteFilled(world.Root, -2, 0, -2, 8, 3);
        ChunkFiles.WriteFilled(world.Root, -1, 0, -1, 9, 4);
        WriteChest(world.Root, -40, 5, -40, chestBytes);
        WriteChest(world.Root, -100, 5, -40, outsideChest);
        byte[] signBytes = SignFile.Build(new[] { new SignEntry(-40, 5, -40, "inside") });
        File.WriteAllBytes(SignFile.SignPath(world.Root), signBytes);
        Dictionary<string, byte[]> worldBefore = SnapshotWorld(world.Root);
        Dictionary<string, byte[]> exportBefore = SnapshotWorld(paths.ExportDir);

        var span = new ChunkSpan(-2, 0, -2, -1, 0, -1);
        CutPlan inside = CutOperation.BuildPlan(world.Root, span, Path.Combine(world.Root, "Cut"),
            CutOperation.DefaultLight, CutMode.Copy);
        if (inside.Ok || !inside.Errors.Exists(e => e.Contains("вне папки мира", StringComparison.Ordinal)))
            return "cut folder inside world accepted";
        if (Directory.Exists(Path.Combine(world.Root, "Cut")))
            return "rejected cut created folder";

        CutResult firstRun = CutOperation.Run(world.Root, span, WorldArtifactPaths.Resolve(paths, null, null,
            world.Root, cut: true), CutOperation.DefaultLight, CutMode.Copy, paths, new OperationOptions());
        if (!firstRun.Ok)
            return "cut folder run: " + string.Join("; ", firstRun.Errors);

        string cutWorld = Path.Combine(paths.CutDir, WorldPaths.WorldName(world.Root));
        if (!string.Equals(firstRun.ArchivePath, cutWorld, StringComparison.Ordinal)
            || !Directory.Exists(cutWorld)
            || Directory.EnumerateFileSystemEntries(paths.CutDir).Count() != 1)
            return "cut world folder missing: " + firstRun.ArchivePath;

        string firstRelative = ChunkFiles.RegionName(-2, 0, -2) + "/" + ChunkFiles.ChunkName(-2, 0, -2);
        string secondRelative = ChunkFiles.RegionName(-1, 0, -1) + "/" + ChunkFiles.ChunkName(-1, 0, -1);
        string chestRelative = ChunkFiles.RegionName(-2, 0, -2) + "/-40_5_-40.chest";
        foreach ((string relative, byte[] expected) in new[]
                 {
                     (firstRelative, first), (secondRelative, second), (chestRelative, chestBytes),
                     ("Sign", signBytes)
                 })
        {
            string file = Path.Combine(cutWorld, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(expected))
                return "cut folder negative coordinates: " + relative;
        }

        if (Directory.EnumerateFiles(cutWorld, "*", SearchOption.AllDirectories).Count() != 4)
            return "cut folder unexpected files";
        if (firstRun.Export?.HasSign != true || firstRun.Export.HasSigns)
            return "cut Sign flags";
        if (Directory.EnumerateFiles(paths.CutDir, "*.bsbuild", SearchOption.AllDirectories).Any())
            return "cut wrote .bsbuild";
        if (!SameSnapshot(worldBefore, SnapshotWorld(world.Root)))
            return "cut folder changed world";
        if (!SameSnapshot(exportBefore, SnapshotWorld(paths.ExportDir)))
            return "cut changed Export folder";

        Dictionary<string, byte[]> stagedBefore = SnapshotWorld(cutWorld);
        CutResult secondRun = CutOperation.Run(world.Root, span, paths.CutDir, CutOperation.DefaultLight,
            CutMode.Copy, paths, new OperationOptions());
        string repeatedWorld = cutWorld + "-2";
        if (!secondRun.Ok || !string.Equals(secondRun.ArchivePath, repeatedWorld, StringComparison.Ordinal))
            return "repeated cut folder: " + secondRun.ArchivePath;
        if (!SameSnapshot(stagedBefore, SnapshotWorld(cutWorld)))
            return "repeated cut changed first folder";
        Dictionary<string, byte[]> repeated = SnapshotWorld(repeatedWorld);
        if (!SameSnapshot(stagedBefore, repeated))
            return "repeated cut bytes differ";
        if (Directory.EnumerateFileSystemEntries(paths.CutDir).Count() != 2)
            return "repeated cut root entries";

        // md-4 and unknown chunks are copied byte for byte with warnings, never rewritten.
        using TestWorld raw = TestWorld.Create("cut-raw");
        using TestWorld rawData = TestWorld.Create("cut-raw-data");
        byte[] md4 = { 1, 0, 0, 128, 8, 0 };
        byte[] unknown = { 1, 0, 9, 9, 9, 9, 9, 9, 9 };
        Directory.CreateDirectory(Path.GetDirectoryName(raw.ChunkPath(0, 0, 0))!);
        File.WriteAllBytes(raw.ChunkPath(0, 0, 0), md4);
        File.WriteAllBytes(raw.ChunkPath(1, 0, 0), unknown);
        string rawFolder = Path.Combine(rawData.Root, "Cut");
        CutResult rawCut = CutOperation.Run(raw.Root, SmallSpan(), rawFolder, CutOperation.DefaultLight,
            CutMode.Copy, new DataPaths(rawData.Root), new OperationOptions());
        if (!rawCut.Ok
            || !rawCut.Warnings.Exists(w => w.Contains("md-4", StringComparison.Ordinal))
            || !rawCut.Warnings.Exists(w => w.Contains("неизвестный формат", StringComparison.Ordinal)))
            return "cut raw format warnings: " + string.Join("; ", rawCut.Warnings);
        string rawWorldFolder = Path.Combine(rawFolder, WorldPaths.WorldName(raw.Root));
        if (!File.ReadAllBytes(Path.Combine(rawWorldFolder, "0_0_0", "0_0_0.chunk")).AsSpan().SequenceEqual(md4)
            || !File.ReadAllBytes(Path.Combine(rawWorldFolder, "0_0_0", "1_0_0.chunk")).AsSpan().SequenceEqual(unknown)
            || File.Exists(Path.Combine(rawWorldFolder, "Sign")) || rawCut.Export?.HasSign != false)
            return "cut raw bytes changed";

        return "ok";
    }

    /// <summary>
    /// Every cut destination, including an explicit --out, is a Cut root: each world gets its own
    /// <world name> folder with Sign and region folders. Two worlds never share a subfolder;
    /// repeating a cut adds -2/-3 siblings instead of overwriting.
    /// </summary>
    static string CheckCutWorldLayout()
    {
        using TestWorld first = TestWorld.Create("cut-layout-first");
        using TestWorld second = TestWorld.Create("cut-layout-second");
        using TestWorld data = TestWorld.Create("cut-layout-data");
        var paths = new DataPaths(data.Root);

        byte[] firstChunk = ChunkFiles.CreatePayload(8, 3);
        byte[] secondChunk = ChunkFiles.CreatePayload(9, 4);
        byte[] firstSign = SignFile.Build(new[] { new SignEntry(10, 5, 20, "first") });
        byte[] secondSign = SignFile.Build(new[] { new SignEntry(10, 5, 20, "second") });
        foreach ((TestWorld world, byte[] chunk, byte[] sign) in new[]
                 {
                     (first, firstChunk, firstSign), (second, secondChunk, secondSign)
                 })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(world.ChunkPath(0, 0, 0))!);
            File.WriteAllBytes(world.ChunkPath(0, 0, 0), chunk);
            File.WriteAllBytes(SignFile.SignPath(world.Root), sign);
        }

        string outRoot = Path.Combine(data.Root, "explicit-cut");
        ChunkSpan span = SmallSpan();
        CutResult firstRun = CutOperation.Run(first.Root, span, outRoot, CutOperation.DefaultLight,
            CutMode.Copy, paths, new OperationOptions());
        CutResult secondRun = CutOperation.Run(second.Root, span, outRoot, CutOperation.DefaultLight,
            CutMode.Copy, paths, new OperationOptions());
        if (!firstRun.Ok || !secondRun.Ok)
            return "cut layout runs: " + string.Join("; ", firstRun.Errors.Concat(secondRun.Errors));

        string firstFolder = Path.Combine(outRoot, WorldPaths.WorldName(first.Root));
        string secondFolder = Path.Combine(outRoot, WorldPaths.WorldName(second.Root));
        CutResult repeatRun = CutOperation.Run(first.Root, span, outRoot, CutOperation.DefaultLight,
            CutMode.Copy, paths, new OperationOptions());
        CutResult repeatRun2 = CutOperation.Run(first.Root, span, outRoot, CutOperation.DefaultLight,
            CutMode.Copy, paths, new OperationOptions());
        if (!repeatRun.Ok || !repeatRun2.Ok
            || !string.Equals(repeatRun.ArchivePath, firstFolder + "-2", StringComparison.Ordinal)
            || !string.Equals(repeatRun2.ArchivePath, firstFolder + "-3", StringComparison.Ordinal))
            return "repeated cut folders: " + repeatRun.ArchivePath + " / " + repeatRun2.ArchivePath;
        if (!string.Equals(firstRun.ArchivePath, firstFolder, StringComparison.Ordinal)
            || !string.Equals(secondRun.ArchivePath, secondFolder, StringComparison.Ordinal)
            || string.Equals(firstFolder, secondFolder, StringComparison.Ordinal))
            return "cut layout folders: " + firstRun.ArchivePath + " / " + secondRun.ArchivePath;
        if (Directory.EnumerateFileSystemEntries(outRoot).Count() != 4)
            return "cut root has unexpected entries";

        foreach ((string folder, byte[] chunk, byte[] sign, CutResult run) in new[]
                 {
                     (firstFolder, firstChunk, firstSign, firstRun),
                     (secondFolder, secondChunk, secondSign, secondRun)
                 })
        {
            string relative = "0_0_0/0_0_0.chunk";
            string chunkPath = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.ReadAllBytes(chunkPath).AsSpan().SequenceEqual(chunk))
                return "cut layout chunk bytes: " + relative;
            if (!File.ReadAllBytes(Path.Combine(folder, "Sign")).AsSpan().SequenceEqual(sign))
                return "cut layout Sign bytes";
            if (Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count() != 2)
                return "cut layout file count";
            if (run.Export?.HasSign != true
                || !run.Export.Files.Any(f => f.Path == "Sign")
                || !run.Export.Files.Any(f => f.Path == relative))
                return "cut layout report";
            if (run.Verify?.Ok != true)
                return "cut layout verification";
        }

        string repeatFolder = firstFolder + "-2";
        if (!File.ReadAllBytes(Path.Combine(repeatFolder, "Sign")).AsSpan().SequenceEqual(firstSign)
            || Directory.EnumerateFiles(repeatFolder, "*", SearchOption.AllDirectories).Count() != 2)
            return "repeated cut folder files";

        return "ok";
    }

    static string CheckCopyConflictChoice()
    {
        using TestWorld source = TestWorld.Create("conflict-source");
        using TestWorld target = TestWorld.Create("conflict-target");
        using TestWorld data = TestWorld.Create("conflict-data");

        Directory.CreateDirectory(Path.GetDirectoryName(source.ChunkPath(0, 0, 0))!);
        Directory.CreateDirectory(Path.GetDirectoryName(target.ChunkPath(0, 0, 0))!);
        File.WriteAllBytes(source.ChunkPath(0, 0, 0), ChunkFiles.CreatePayload(8, 3));
        byte[] existing = ChunkFiles.CreatePayload(7, 2);
        File.WriteAllBytes(target.ChunkPath(0, 0, 0), existing);
        byte[] sourceChest = { 8, 8, 8 };
        byte[] existingChest = { 7, 7, 7 };
        WriteChest(source.Root, 10, 5, 20, sourceChest);
        WriteChest(target.Root, 10, 5, 20, existingChest);

        const string relative = "0_0_0/0_0_0.chunk";
        const string chestRelative = "0_0_0/10_5_20.chest";
        var paths = new DataPaths(data.Root);
        BsBuildCopyResult skip = BsBuildCopier.Run(source.Root, SmallSpan(), target.Root, 0, 0, 0, paths,
            new OperationOptions { DryRun = true },
            new BsBuildConflictOptions { ChunkConflict = "skip", ChestConflict = "skip" });
        if (!skip.Ok || skip.Plan == null)
            return "copy skip preview: " + string.Join("; ", skip.Errors);
        if (!skip.Plan.Skip.Contains(relative, StringComparer.Ordinal) || skip.Plan.Overwrite.Count != 0)
            return "copy skip preview plan";
        if (skip.Conflicts is null || !skip.Conflicts.Chunk.Contains(relative, StringComparer.Ordinal)
            || !skip.Conflicts.Chest.Contains(chestRelative, StringComparer.Ordinal)
            || skip.Conflicts.ChunkPolicy != "skip" || skip.Conflicts.ChestPolicy != "skip")
            return "copy skip conflict report";

        BsBuildCopyResult replace = BsBuildCopier.Run(source.Root, SmallSpan(), target.Root, 0, 0, 0, paths,
            new OperationOptions { DryRun = true },
            new BsBuildConflictOptions { ChunkConflict = "replace", ChestConflict = "skip" });
        if (!replace.Ok || replace.Plan == null)
            return "copy replace preview: " + string.Join("; ", replace.Errors);
        if (!replace.Plan.Overwrite.Contains(relative, StringComparer.Ordinal))
            return "copy replace preview plan";
        if (replace.Conflicts is null || !replace.Conflicts.Chunk.Contains(relative, StringComparer.Ordinal)
            || replace.Conflicts.ChunkPolicy != "replace")
            return "copy replace conflict report";

        if (!File.ReadAllBytes(target.ChunkPath(0, 0, 0)).AsSpan().SequenceEqual(existing))
            return "copy preview changed target";
        if (!File.ReadAllBytes(Path.Combine(target.Root, "0_0_0", "10_5_20.chest"))
                .AsSpan().SequenceEqual(existingChest))
            return "copy preview changed target chest";
        if (File.Exists(Path.Combine(data.Root, "temp")))
            return "copy preview left temp";

        return "ok";
    }
}
