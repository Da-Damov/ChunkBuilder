using System.Collections.Concurrent;
using System.Globalization;

namespace ChunkBuilder.Scripting;

/// <summary>Backup policy of a script run (host-api.md §4).</summary>
public enum ScriptBackupMode
{
    Touched,
    None
}

/// <summary>Inputs of a script run: scripts, world, chunk span and write policy.</summary>
public sealed class ScriptRunOptions
{
    public string ScriptRoot { get; init; } = "";
    public string? EntryFile { get; init; }
    public string? RecipePath { get; init; }
    public string WorldPath { get; init; } = "";
    public ChunkSpan Span { get; init; }
    public int Seed { get; init; }
    public bool OverwriteExisting { get; init; }
    public ScriptBackupMode Backup { get; init; } = ScriptBackupMode.Touched;
    public int DefaultLight { get; init; } = 1;

    /// <summary>Worker threads; 0 = auto, 1 = sequential (P7 safe mode decides if parallel is possible).</summary>
    public int Threads { get; init; } = 1;

    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
    public bool DryRun { get; init; }
    public Action<string>? Print { get; init; }
    public DataPaths? DataPaths { get; init; }

    /// <summary>Flush a batch after this many planned files.</summary>
    public int BatchFiles { get; init; } = 256;
}

/// <summary>
/// Executes a compiled script program over a chunk span and turns the result into
/// OperationPlan batches executed by OperationRunner (lock, journal, backup, atomic).
/// Buffers are flushed as soon as no future window can need them, so memory stays bounded
/// by the radius window plus one batch.
/// </summary>
public sealed class ScriptRunner
{
    readonly ScriptRunOptions options;
    readonly ScriptUnit unit;
    readonly ScriptEngine engine;
    readonly DataPaths paths;
    readonly ChunkStore store = new();
    readonly List<OperationFile> pendingFiles = new();
    readonly Dictionary<(int X, int Y, int Z), string> pendingSigns = new();
    readonly List<string> errors = new();
    readonly List<string> warnings = new();

    int pendingChunks;
    long skippedChunks;
    long skippedChests;
    int totalWritten;
    int totalFailed;
    int totalCancelled;
    readonly List<string> notWritten = new();
    string lastOpId = "";
    string lastBackup = "";

    public ScriptRunner(ScriptRunOptions options, ScriptUnit unit)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.unit = unit ?? throw new ArgumentNullException(nameof(unit));
        paths = options.DataPaths ?? DataPaths.FromEnvironment();
        engine = new ScriptEngine(new ScriptEngineOptions
        {
            Unit = unit,
            Seed = options.Seed,
            TotalChunks = (int)Math.Min(int.MaxValue, options.Span.Count),
            DefaultLight = options.DefaultLight,
            Print = options.Print,
            CreateBuild = CreateBuild,
            CancellationToken = options.CancellationToken,
            Progress = options.Progress
        });
    }

    public OperationResult Run()
    {
        if (string.IsNullOrWhiteSpace(options.WorldPath) || !Directory.Exists(options.WorldPath))
        {
            errors.Add("Папка мира не найдена: " + options.WorldPath);
            return Compose("error");
        }

        int threads = GenerateOperation.ResolveThreads(options.Threads);
        bool parallel = threads > 1 && CanRunParallel();
        if (threads > 1 && !parallel)
            warnings.Add("Многопоточность недоступна для этого пресета: один поток.");

        bool cancelled = false;
        if (parallel)
        {
            cancelled = RunParallel(threads);
        }
        else
        {
            try
            {
                RunSequential();
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (ScriptRuntimeException exception)
            {
                errors.Add(exception.ToDiagnostic().ToString());
            }
        }

        if (cancelled)
            warnings.Add("Прогон отменён: частичный результат сохранён в журнале.");

        if (skippedChunks > 0)
            warnings.Add("Пропущено существующих чанков: " + skippedChunks.ToString(CultureInfo.InvariantCulture) + ".");
        if (skippedChests > 0)
            warnings.Add("Пропущено существующих сундуков: " + skippedChests.ToString(CultureInfo.InvariantCulture) + ".");

        string status = errors.Count > 0 ? "error" : cancelled ? "cancelled" : options.DryRun ? "dry-run" : "ok";
        return Compose(status);
    }

    void RunSequential()
    {
        foreach ((int cx, int cy, int cz) in EnumerateSpan(options.Span))
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            engine.ExecuteChunk(cx, cy, cz, store);
            Evict(cx, cy, cz);
            if (pendingFiles.Count >= Math.Max(1, options.BatchFiles))
                ExecuteBatch();
        }

        foreach ((int x, int y, int z) in store.Keys.ToList())
        {
            ChunkBuffer? buffer = store.Remove(x, y, z);
            if (buffer != null)
                Flush(buffer);
        }

        ExecuteBatch();
    }

    /// <summary>
    /// Safe mode (P7b): all instances must have radius=0 and state=chunk, so one worker owns
    /// exactly one chunk. Workers have their own engine and store; the coordinator merges the
    /// outcomes in span order (chunks, chests, signs, prints, errors), which keeps the result
    /// byte-identical to a single-threaded run.
    /// </summary>
    bool RunParallel(int threads)
    {
        List<(int X, int Y, int Z)> chunks = EnumerateSpan(options.Span).ToList();
        int count = chunks.Count;
        int next = -1;
        int running = threads;
        using var queue = new BlockingCollection<Outcome>(Math.Max(1, threads * 2));
        Exception? workerError = null;
        var gate = new object();
        var workers = new Task[threads];
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(options.CancellationToken);

        for (int w = 0; w < threads; w++)
        {
            workers[w] = Task.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        int index = Interlocked.Increment(ref next);
                        if (index >= count)
                            break;
                        options.CancellationToken.ThrowIfCancellationRequested();
                        (int cx, int cy, int cz) = chunks[index];
                        queue.Add(ProcessOne(index, cx, cy, cz), stop.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception exception)
                {
                    lock (gate)
                        workerError ??= exception;
                }
                finally
                {
                    if (Interlocked.Decrement(ref running) == 0)
                        queue.CompleteAdding();
                }
            });
        }

        var pending = new SortedDictionary<int, Outcome>();
        int written = 0;
        bool cancelled = false;
        try
        {
            foreach (Outcome outcome in queue.GetConsumingEnumerable(stop.Token))
            {
                pending[outcome.Index] = outcome;
                while (pending.Remove(written, out Outcome? ready))
                {
                    Apply(ready);
                    written++;
                    options.Progress?.Report(new ScriptProgress(count, written, "", ""));
                }
            }

            ExecuteBatch();
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        finally
        {
            stop.Cancel();
            queue.CompleteAdding();
            try
            {
                Task.WaitAll(workers);
            }
            catch (AggregateException)
            {
            }
        }

        if (workerError is ScriptRuntimeException runtime)
            throw runtime;
        if (workerError != null)
            throw new InvalidOperationException("Ошибка воркера: " + workerError.Message, workerError);
        return cancelled;
    }

    /// <summary>One chunk in its own engine/store: only the worker touches them.</summary>
    Outcome ProcessOne(int index, int cx, int cy, int cz)
    {
        var localStore = new ChunkStore();
        var prints = new List<string>();
        var localErrors = new List<string>();
        var localEngine = new ScriptEngine(new ScriptEngineOptions
        {
            Unit = unit,
            Seed = options.Seed,
            TotalChunks = (int)Math.Min(int.MaxValue, options.Span.Count),
            DefaultLight = options.DefaultLight,
            Print = prints.Add,
            CreateBuild = CreateBuild,
            CancellationToken = options.CancellationToken
        });

        try
        {
            localEngine.ExecuteChunk(cx, cy, cz, localStore);
        }
        catch (ScriptRuntimeException exception)
        {
            localErrors.Add(exception.ToDiagnostic().ToString());
        }

        ChunkBuffer? buffer = localStore.Remove(cx, cy, cz);
        localStore.Clear();
        return new Outcome(index, buffer, prints, localErrors);
    }

    void Apply(Outcome outcome)
    {
        foreach (string line in outcome.Prints)
            options.Print?.Invoke(line);
        errors.AddRange(outcome.Errors);
        if (outcome.Buffer != null)
            Flush(outcome.Buffer);
        if (pendingFiles.Count >= Math.Max(1, options.BatchFiles))
            ExecuteBatch();
    }

    sealed record Outcome(int Index, ChunkBuffer? Buffer, List<string> Prints, List<string> Errors);

    /// <summary>Parallel scripts are allowed only with radius=0 and state=chunk for every instance.</summary>
    bool CanRunParallel()
    {
        foreach (ScriptInstance instance in unit.Instances)
        {
            if (!unit.Definitions.TryGetValue(instance.Generator, out GeneratorDefinition? definition))
                return false;
            if (definition.Descriptor.Radius != 0 || definition.Descriptor.StateMode != "chunk")
                return false;
        }

        return true;
    }

    /// <summary>Chunk order of the spec: X → Z → Y.</summary>
    static IEnumerable<(int X, int Y, int Z)> EnumerateSpan(ChunkSpan span)
    {
        for (int cx = span.Cx0; cx <= span.Cx1; cx++)
        {
            for (int cz = span.Cz0; cz <= span.Cz1; cz++)
            {
                for (int cy = span.Cy0; cy <= span.Cy1; cy++)
                    yield return (cx, cy, cz);
            }
        }
    }

    void Evict(int cx, int cy, int cz)
    {
        int radius = engine.MaxRadius;
        var frontier = (X: cx - radius, Z: cz - radius, Y: cy - radius);
        foreach ((int X, int Y, int Z) key in store.Keys.ToList())
        {
            if (Compare(key.X, key.Z, key.Y, frontier.X, frontier.Z, frontier.Y) >= 0)
                continue;
            ChunkBuffer? buffer = store.Remove(key.X, key.Y, key.Z);
            if (buffer != null)
                Flush(buffer);
        }
    }

    static int Compare(int x, int z, int y, int fx, int fz, int fy)
    {
        int result = x.CompareTo(fx);
        if (result != 0)
            return result;
        result = z.CompareTo(fz);
        return result != 0 ? result : y.CompareTo(fy);
    }

    bool InSpan(int cx, int cy, int cz) =>
        cx >= options.Span.Cx0 && cx <= options.Span.Cx1
        && cy >= options.Span.Cy0 && cy <= options.Span.Cy1
        && cz >= options.Span.Cz0 && cz <= options.Span.Cz1;

    void Flush(ChunkBuffer buffer)
    {
        // The requested span is the output area: neighbour writes used for reads are not saved.
        if (!InSpan(buffer.Cx, buffer.Cy, buffer.Cz))
            return;
        if (!buffer.Touched && buffer.Chests.Count == 0 && buffer.Signs.Count == 0)
            return;

        bool exists = File.Exists(ChunkFiles.ChunkPath(options.WorldPath, buffer.Cx, buffer.Cy, buffer.Cz));
        if (exists && !options.OverwriteExisting)
        {
            skippedChunks++;
            return;
        }

        pendingFiles.Add(new OperationFile(buffer.RelativePath,
            exists ? PlanAction.Overwrite : PlanAction.Create, buffer.Pack));
        pendingChunks++;

        foreach (KeyValuePair<(int X, int Y, int Z), CubicDict> chest in buffer.Chests)
        {
            string relative = ChestFile.ChestRelativePath(chest.Key.X, chest.Key.Y, chest.Key.Z);
            bool chestExists = File.Exists(WorldPaths.ToLocal(options.WorldPath, relative));
            if (chestExists && !options.OverwriteExisting)
            {
                skippedChests++;
                continue;
            }

            CubicDict contents = chest.Value;
            pendingFiles.Add(new OperationFile(relative,
                chestExists ? PlanAction.Overwrite : PlanAction.Create,
                () => ChestFile.Build(contents.Select(pair =>
                    new ChestItem(pair.Key, 0, (uint)(long)pair.Value!)).ToList())));
        }

        foreach (KeyValuePair<(int X, int Y, int Z), string> sign in buffer.Signs)
            pendingSigns[sign.Key] = sign.Value;
    }

    void ExecuteBatch()
    {
        if (pendingFiles.Count == 0 && pendingSigns.Count == 0)
            return;

        var plan = new OperationPlan
        {
            Type = OperationType.Script,
            WorldPath = options.WorldPath,
            Description = "Скриптовая генерация",
            NeedsBackup = options.Backup == ScriptBackupMode.Touched,
            ChunkCount = pendingChunks
        };
        plan.Files.AddRange(pendingFiles);
        AddSignFile(plan);

        OperationResult result = new OperationRunner(paths).Run(plan, new OperationOptions
        {
            DryRun = options.DryRun,
            CancellationToken = options.CancellationToken
        });

        totalWritten += result.Written;
        totalFailed += result.Failed;
        totalCancelled += result.Cancelled;
        notWritten.AddRange(result.NotWritten);
        errors.AddRange(result.Errors);
        warnings.AddRange(result.Warnings);
        if (!string.IsNullOrEmpty(result.OpId))
            lastOpId = result.OpId;
        if (!string.IsNullOrEmpty(result.BackupPath))
            lastBackup = result.BackupPath;

        pendingFiles.Clear();
        pendingSigns.Clear();
        pendingChunks = 0;
    }

    void AddSignFile(OperationPlan plan)
    {
        if (pendingSigns.Count == 0)
            return;

        string signPath = SignFile.SignPath(options.WorldPath);
        bool exists = File.Exists(signPath);
        var byCoord = new Dictionary<(int X, int Y, int Z), SignEntry>();
        if (exists)
        {
            SignReadResult read = SignFile.ReadFile(signPath);
            if (!read.CanRewrite)
            {
                warnings.Add("Sign не перезаписан: файл мира не проходит round-trip gate.");
                return;
            }

            foreach (SignEntry entry in read.Signs)
                byCoord[(entry.X, entry.Y, entry.Z)] = entry;
        }

        foreach (KeyValuePair<(int X, int Y, int Z), string> sign in pendingSigns)
            byCoord[sign.Key] = new SignEntry(sign.Key.X, sign.Key.Y, sign.Key.Z, sign.Value);

        List<SignEntry> merged = byCoord.Values
            .OrderBy(e => e.X).ThenBy(e => e.Y).ThenBy(e => e.Z).ThenBy(e => e.Text, StringComparer.Ordinal)
            .ToList();
        byte[] bytes = SignFile.Build(merged);
        plan.Files.Add(new OperationFile("Sign", exists ? PlanAction.Overwrite : PlanAction.Create, () => bytes));
    }

    object? CreateBuild(string path) => BuildFiles.Load(options.ScriptRoot, path);

    OperationResult Compose(string status) => new(lastOpId, status, lastBackup, errors, warnings)
    {
        Written = totalWritten,
        Failed = totalFailed,
        Cancelled = totalCancelled,
        NotWritten = notWritten,
        WorldPath = options.WorldPath,
        OperationType = "script"
    };
}

/// <summary>Public entry point of script generation through the operation pipeline.</summary>
public static class ScriptOperation
{
    /// <summary>Compiles, resolves, executes and writes through OperationRunner.</summary>
    public static OperationResult Run(ScriptRunOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ScriptCompileResult compiled = ScriptCompiler.Compile(new ScriptCompileOptions
        {
            ScriptRoot = options.ScriptRoot,
            EntryFile = options.EntryFile,
            RecipePath = options.RecipePath
        });
        if (!compiled.Ok || compiled.Program?.Unit == null)
        {
            return new OperationResult("", "error", "",
                compiled.Diagnostics.Where(d => d.Severity == ScriptSeverity.Error).Select(d => d.ToString()).ToList(),
                compiled.Diagnostics.Where(d => d.Severity == ScriptSeverity.Warning).Select(d => d.ToString()).ToList())
            {
                WorldPath = options.WorldPath,
                OperationType = "script"
            };
        }

        return new ScriptRunner(options, compiled.Program.Unit).Run();
    }
}
