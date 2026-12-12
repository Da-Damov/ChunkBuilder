using System.IO.Compression;
using ChunkBuilder;
using ChunkBuilder.Scripting;
using Xunit;

namespace ChunkBuilder.Scripting.Tests;

public class ScriptOperationTests
{
    sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Root = TestWorld.Create("cubic-run", seed: null);
            World = Path.Combine(Root.Root, "мир");
            Scripts = Path.Combine(Root.Root, "скрипты");
            Directory.CreateDirectory(World);
            Directory.CreateDirectory(Scripts);
            Paths = new DataPaths(Path.Combine(Root.Root, "данные"));
        }

        public TestWorld Root { get; }
        public string World { get; }
        public string Scripts { get; }
        public DataPaths Paths { get; }

        public void Script(string text, string name = "генераторы.cubic")
            => File.WriteAllText(Path.Combine(Scripts, name), text);

        public OperationResult Run(ChunkSpan span, bool dryRun = false, bool overwrite = false,
            ScriptBackupMode backup = ScriptBackupMode.Touched, CancellationToken token = default,
            IProgress<ScriptProgress>? progress = null)
            => ScriptOperation.Run(new ScriptRunOptions
            {
                ScriptRoot = Scripts,
                WorldPath = World,
                Span = span,
                Seed = 123,
                OverwriteExisting = overwrite,
                Backup = backup,
                DryRun = dryRun,
                CancellationToken = token,
                Progress = progress,
                DataPaths = Paths
            });

        public void Dispose() => Root.Dispose();
    }

    static readonly ChunkSpan OneChunk = new(0, 0, 0, 0, 0, 0);

    const string SimpleScript =
        "@генератор(\"г\")\n" +
        "функция г(чанк):\n" +
        "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
        "    чанк.сундук(2, 0, 0, { Apple: 2 })\n" +
        "    чанк.табличка(1, 0, 0, \"т\")\n";

    static (ushort Id, byte Data)[] Unpack(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(ChunkRle.TryValidate(bytes, out string error), error);
        Assert.Equal(2 + 5 * BitConverter.ToUInt16(bytes), bytes.Length);
        Assert.True(ChunkRle.TryUnpack(bytes, out (ushort Id, byte Data)[] blocks, out error), error);
        return blocks;
    }

    [Fact]
    public void Run_WritesValidChunkChestAndSign()
    {
        using var fixture = new Fixture();
        fixture.Script(SimpleScript);

        OperationResult result = fixture.Run(OneChunk);

        Assert.Equal("ok", result.Status);
        string chunkPath = ChunkFiles.ChunkPath(fixture.World, 0, 0, 0);
        (ushort Id, byte Data)[] blocks = Unpack(chunkPath);
        Assert.Equal(8, blocks[ChunkBuffer.Index(0, 0, 0)].Id);
        Assert.Equal(1, blocks[ChunkBuffer.Index(0, 0, 0)].Data);

        Assert.True(File.Exists(ChestFile.ChestPath(fixture.World, 2, 0, 0)));
        Assert.True(File.Exists(SignFile.SignPath(fixture.World)));
        SignEntry sign = Assert.Single(SignFile.ReadFile(SignFile.SignPath(fixture.World)).Signs);
        Assert.Equal((1, 0, 0, "т"), (sign.X, sign.Y, sign.Z, sign.Text));
    }

    [Fact]
    public void DryRun_WritesNothing()
    {
        using var fixture = new Fixture();
        fixture.Script(SimpleScript);

        OperationResult result = fixture.Run(OneChunk, dryRun: true);

        Assert.Equal("dry-run", result.Status);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(fixture.World, 0, 0, 0)));
        Assert.False(File.Exists(ChestFile.ChestPath(fixture.World, 2, 0, 0)));
        Assert.False(File.Exists(SignFile.SignPath(fixture.World)));
    }

    [Fact]
    public void ExistingChunk_IsSkipped_UnlessOverwrite()
    {
        using var fixture = new Fixture();
        fixture.Script(SimpleScript);
        string path = ChunkFiles.WriteFilled(fixture.World, 0, 0, 0, 1, 0);
        byte[] original = File.ReadAllBytes(path);

        OperationResult skipped = fixture.Run(OneChunk);

        Assert.Equal("ok", skipped.Status);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Contains(skipped.Warnings, w => w.Contains("Пропущено существующих чанков", StringComparison.Ordinal));

        OperationResult overwritten = fixture.Run(OneChunk, overwrite: true);

        Assert.Equal("ok", overwritten.Status);
        Assert.NotEqual(original, File.ReadAllBytes(path));
        Assert.Equal(8, Unpack(path)[ChunkBuffer.Index(0, 0, 0)].Id);
    }

    [Fact]
    public void Backup_ContainsTheOriginalChunk()
    {
        using var fixture = new Fixture();
        fixture.Script(SimpleScript);
        string path = ChunkFiles.WriteFilled(fixture.World, 0, 0, 0, 1, 0);
        byte[] original = File.ReadAllBytes(path);

        OperationResult result = fixture.Run(OneChunk, overwrite: true);

        Assert.Equal("ok", result.Status);
        Assert.False(string.IsNullOrEmpty(result.BackupPath));
        string snapshot = Path.Combine(result.BackupPath, "snapshot.zip");
        Assert.True(File.Exists(snapshot));
        using ZipArchive archive = ZipFile.OpenRead(snapshot);
        ZipArchiveEntry entry = Assert.Single(archive.Entries,
            e => e.FullName == "0_0_0/0_0_0.chunk");
        using var memory = new MemoryStream();
        using Stream stream = entry.Open();
        stream.CopyTo(memory);
        Assert.Equal(original, memory.ToArray());
    }

    [Fact]
    public void BackupNone_SkipsTheBackup()
    {
        using var fixture = new Fixture();
        fixture.Script(SimpleScript);
        ChunkFiles.WriteFilled(fixture.World, 0, 0, 0, 1, 0);

        OperationResult result = fixture.Run(OneChunk, overwrite: true, backup: ScriptBackupMode.None);

        Assert.Equal("ok", result.Status);
        Assert.True(string.IsNullOrEmpty(result.BackupPath));
    }

    [Fact]
    public void CancelledToken_StopsWithoutWriting()
    {
        using var fixture = new Fixture();
        fixture.Script(SimpleScript);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        OperationResult result = fixture.Run(OneChunk, token: cancellation.Token);

        Assert.Equal("cancelled", result.Status);
        Assert.False(File.Exists(ChunkFiles.ChunkPath(fixture.World, 0, 0, 0)));
    }

    [Fact]
    public void Progress_ReportsDoneChunks()
    {
        using var fixture = new Fixture();
        fixture.Script(SimpleScript);
        var reports = new List<ScriptProgress>();

        OperationResult result = fixture.Run(OneChunk, progress: new SyncProgress(reports));

        Assert.Equal("ok", result.Status);
        ScriptProgress last = Assert.Single(reports);
        Assert.Equal((1, 1), (last.TotalChunks, last.DoneChunks));
        Assert.Equal("г", last.CurrentInstance);
    }

    sealed class SyncProgress : IProgress<ScriptProgress>
    {
        readonly List<ScriptProgress> reports;

        public SyncProgress(List<ScriptProgress> reports) => this.reports = reports;

        public void Report(ScriptProgress value) => reports.Add(value);
    }

    [Fact]
    public void RuntimeError_StopsWithDiagnostic()
    {
        using var fixture = new Fixture();
        fixture.Script(
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    вернуть 1 / 0\n");

        OperationResult result = fixture.Run(OneChunk);

        Assert.Equal("error", result.Status);
        Assert.Contains(result.Errors, e => e.Contains(ScriptDiagnosticCodes.DivisionByZero, StringComparison.Ordinal));
    }

    [Fact]
    public void CompileError_ReturnsErrorWithoutRunning()
    {
        using var fixture = new Fixture();
        fixture.Script("функция (\n");

        OperationResult result = fixture.Run(OneChunk);

        Assert.Equal("error", result.Status);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Deterministic_AcrossRuns()
    {
        using var fixture = new Fixture();
        fixture.Script(
            "@генератор(\"г\")\n" +
            "функция г(чанк):\n" +
            "    для x в 0..31:\n" +
            "        чанк.поставить(\"stone\", x, чанк.случайно(0, 31), 0)\n");
        string path = ChunkFiles.ChunkPath(fixture.World, 0, 0, 0);

        fixture.Run(OneChunk);
        byte[] first = File.ReadAllBytes(path);
        fixture.Run(OneChunk, overwrite: true);
        byte[] second = File.ReadAllBytes(path);

        Assert.Equal(first, second);
    }

    [Fact]
    public void WritesOutsideTheSpan_AreNotSaved()
    {
        using var fixture = new Fixture();
        fixture.Script(
            "@генератор(\"г\", радиус=1)\n" +
            "функция г(чанк):\n" +
            "    чанк.поставить(\"stone\", 0, 0, 0)\n" +
            "    чанк.поставить(\"gold\", 32, 0, 0)\n");

        OperationResult result = fixture.Run(OneChunk);

        Assert.Equal("ok", result.Status);
        Assert.True(File.Exists(ChunkFiles.ChunkPath(fixture.World, 0, 0, 0)));
        Assert.False(File.Exists(ChunkFiles.ChunkPath(fixture.World, 1, 0, 0)));
    }

    [Fact]
    public void MoreThan8192Chunks_IsNotRejected()
    {
        using var fixture = new Fixture();
        fixture.Script("функция библиотека(чанк):\n    вернуть\n");
        var span = new ChunkSpan(0, 0, 0, 8192, 0, 0);
        Assert.Equal(8193, span.Count);

        OperationResult result = fixture.Run(span);

        Assert.Equal("ok", result.Status);
        Assert.Equal(0, result.Written);
    }
}
