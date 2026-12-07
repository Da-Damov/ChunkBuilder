namespace ChunkBuilder.Scripting;

public static partial class ScriptSelfTest
{
    static string CheckScriptOperation()
    {
        using TestWorld root = TestWorld.Create("cubic-op", seed: null);
        string world = Path.Combine(root.Root, "мир");
        string scripts = Path.Combine(root.Root, "скрипты");
        Directory.CreateDirectory(world);
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(scripts, "генераторы.cubic"),
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
            "    чанк.сундук(1, 0, 0, { Apple: 1 })\n" +
            "    чанк.табличка(2, 0, 0, \"т\")\n");
        var paths = new DataPaths(Path.Combine(root.Root, "данные"));
        var span = new ChunkSpan(0, 0, 0, 0, 0, 0);

        ScriptRunOptions Options(bool dryRun = false, CancellationToken token = default) => new()
        {
            ScriptRoot = scripts,
            WorldPath = world,
            Span = span,
            Seed = 5,
            DryRun = dryRun,
            CancellationToken = token,
            DataPaths = paths
        };

        OperationResult dry = ScriptOperation.Run(Options(dryRun: true));
        if (dry.Status != "dry-run")
            return "cubic operation: dry-run статус " + dry.Status;
        if (File.Exists(ChunkFiles.ChunkPath(world, 0, 0, 0)))
            return "cubic operation: dry-run записал чанк";

        OperationResult written = ScriptOperation.Run(Options());
        if (written.Status != "ok")
            return "cubic operation: статус " + written.Status + ": " + string.Join("; ", written.Errors);
        string chunkPath = ChunkFiles.ChunkPath(world, 0, 0, 0);
        if (!File.Exists(chunkPath))
            return "cubic operation: чанк не записан";
        byte[] bytes = File.ReadAllBytes(chunkPath);
        if (!ChunkRle.TryValidate(bytes, out string error))
            return "cubic operation: чанк не bs-code-5: " + error;
        if (!File.Exists(ChestFile.ChestPath(world, 1, 0, 0)))
            return "cubic operation: сундук не записан";
        if (!File.Exists(SignFile.SignPath(world)))
            return "cubic operation: Sign не записан";

        byte[] original = File.ReadAllBytes(chunkPath);
        OperationResult skipped = ScriptOperation.Run(Options());
        if (skipped.Status != "ok" || !File.ReadAllBytes(chunkPath).AsSpan().SequenceEqual(original))
            return "cubic operation: существующий чанк не пропущен";

        OperationResult overwritten = ScriptOperation.Run(new ScriptRunOptions
        {
            ScriptRoot = scripts,
            WorldPath = world,
            Span = span,
            Seed = 5,
            OverwriteExisting = true,
            DataPaths = paths
        });
        if (overwritten.Status != "ok" || string.IsNullOrEmpty(overwritten.BackupPath))
            return "cubic operation: перезапись без бэкапа";

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        OperationResult cancelled = ScriptOperation.Run(Options(token: cancellation.Token));
        if (cancelled.Status != "cancelled")
            return "cubic operation: отмена не остановила прогон: " + cancelled.Status;

        return "ok";
    }
}
