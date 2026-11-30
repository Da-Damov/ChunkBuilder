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

        string conflicts = CheckCopyConflictChoice();
        if (conflicts != "ok")
            return conflicts;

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
        if (!string.Equals(Path.GetDirectoryName(cut), paths.CutDir, StringComparison.Ordinal))
            return "default cut folder: " + cut;

        string named = WorldArtifactPaths.Resolve(paths, null, "hall", world.Root, cut: false);
        if (!string.Equals(Path.GetFileName(named), "hall.bsbuild", StringComparison.Ordinal))
            return "named archive: " + named;

        string explicitPath = Path.Combine(data.Root, "custom.bsbuild");
        string explicitArchive = WorldArtifactPaths.Resolve(paths, explicitPath, "ignored", world.Root, cut: true);
        if (!string.Equals(explicitArchive, Path.GetFullPath(explicitPath), StringComparison.Ordinal))
            return "explicit --out lost: " + explicitArchive;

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

        // --copy: the archive is written and verified, the world stays byte-for-byte intact.
        string copyArchive = Path.Combine(data.Root, "copy-only.bsbuild");
        CutResult copy = CutOperation.Run(world.Root, span, copyArchive, CutOperation.DefaultLight,
            CutMode.Copy, paths, new OperationOptions());
        if (!copy.Ok || copy.Verify?.Ok != true)
            return "cut copy mode: " + copy.Status + " " + string.Join("; ", copy.Errors);
        if (!SameSnapshot(before, SnapshotWorld(world.Root)))
            return "cut copy mode changed world";
        if (copy.Plan?.Replace is not { NeedsBackup: false }
            || copy.Replace == null || copy.Replace.Written != 0 || copy.Replace.Deleted != 0)
            return "cut copy mode wrote world files";
        BsBuildReadResult copyRead = BsBuildReader.Read(copyArchive);
        if (!copyRead.Ok)
            return "cut copy archive: " + string.Join("; ", copyRead.Errors);
        if (!copyRead.Archive!.Bytes.TryGetValue("chunks/0_0_0/0_0_0.chunk", out byte[]? copiedFirst)
            || !copiedFirst.AsSpan().SequenceEqual(first))
            return "cut copy archive bytes";

        // Default world action: delete chunk files after the archive is proven.
        string deleteArchive = Path.Combine(data.Root, "delete.bsbuild");
        CutResult deleted = CutOperation.Run(world.Root, span, deleteArchive, CutOperation.DefaultLight,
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

        BsBuildReadResult deleteRead = BsBuildReader.Read(deleteArchive);
        if (!deleteRead.Ok
            || !deleteRead.Archive!.Bytes.TryGetValue("chunks/0_0_0/0_0_0.chunk", out byte[]? archivedFirst)
            || !archivedFirst.AsSpan().SequenceEqual(first)
            || !deleteRead.Archive.Bytes.TryGetValue("chunks/0_0_0/1_0_0.chunk", out byte[]? archivedSecond)
            || !archivedSecond.AsSpan().SequenceEqual(second))
            return "cut delete archive lost original bytes";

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
