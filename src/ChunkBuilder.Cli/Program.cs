using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using ChunkBuilder;

namespace ChunkBuilder.Cli;

internal static class Program
{
    static readonly CancellationTokenSource Shutdown = new();

    static Program()
    {
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Shutdown.Cancel();
        };
    }

    static int Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("CHUNK_EDITOR_SELFTEST") == "1")
            return RunSelfTest();

        CleanupStartupTemp();

        if (args.Length == 0)
        {
            Console.Error.WriteLine(Usage);
            return 5;
        }

        string command = args[0];
        string[] rest = args[1..];
        try
        {
            return command switch
            {
                "selftest" => RunSelfTest(),
                "chunk-info" => RunChunkInfo(rest),
                "fill" => RunFill(rest),
                "export" => RunExport(rest),
                "cut" => RunCut(rest),
                "import" => RunImport(rest),
                "copy" => RunCopy(rest),
                "backup" => RunBackup(rest),
                "restore" => RunRestore(rest),
                "-h" or "--help" or "help" => PrintHelp(),
                _ => Unknown(command)
            };
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
    }

    static void CleanupStartupTemp()
    {
        try
        {
            DataPaths.FromEnvironment().CleanupStaleTemp();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    const string Usage =
        "ChunkBuilder.Cli <command> [flags]\n" +
        "  fill --world <dir> --from \"(X, Y, Z)\" [--to \"(X, Y, Z)\"] --block <id|name> [--data 0..255] [--light 0..12] [--yes] [--dry-run] [--json]\n" +
        "  export --world <dir> --from \"(X, Y, Z)\" [--to \"(X, Y, Z)\"] --out <file.bsbuild> [--dry-run] [--json]\n" +
        "  cut --world <dir> --from \"(X, Y, Z)\" [--to \"(X, Y, Z)\"] --out <file.bsbuild> [--light 0..12]\n" +
        "      [--dry-run] [--yes] [--json] [--backup-root <dir>]\n" +
        "  import --world <dir> --file <file.bsbuild> [--offset-cx N] [--offset-cy N] [--offset-cz N]\n" +
        "         [--chunk-conflict replace|skip] [--chest-conflict skip|replace] [--dry-run] [--yes] [--json]\n" +
        "  copy --source-world <dir> --from \"(X, Y, Z)\" [--to \"(X, Y, Z)\"] --target-world <dir>\n" +
        "       [--offset-cx N] [--offset-cy N] [--offset-cz N] [--chunk-conflict replace|skip]\n" +
        "       [--chest-conflict skip|replace] [--dry-run] [--yes] [--json]\n" +
        "  backup list [--world <dir>] [--backup-root <dir>] [--json]\n" +
        "  restore --backup <dir|snapshot.zip> [--yes] [--dry-run] [--backup-root <dir>] [--json]\n" +
        "  chunk-info --file <path> [--json]\n" +
        "  selftest";

    static int PrintHelp()
    {
        Console.WriteLine(Usage);
        return 0;
    }

    static int Unknown(string command)
    {
        Console.Error.WriteLine("Неизвестная команда: " + command);
        Console.Error.WriteLine(Usage);
        return 5;
    }

    static int RunSelfTest()
    {
        string result = SelfTest.Run();
        Console.WriteLine(result);
        return result == "ok" ? 0 : 1;
    }

    static DataPaths ResolveDataPaths(Flags flags)
    {
        string? root = flags.Single("--backup-root");
        return string.IsNullOrWhiteSpace(root)
            ? DataPaths.FromEnvironment()
            : new DataPaths(BlockResolver.CleanPath(root));
    }

    // ---------------------------------------------------------------- chunk-info

    static int RunChunkInfo(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        string? file = f.Single("--file");
        if (string.IsNullOrEmpty(file))
            return ArgError("Нужен --file <path>.");
        file = BlockResolver.CleanPath(file);

        if (!File.Exists(file))
        {
            Console.Error.WriteLine("Файл не найден: " + file);
            return 2;
        }

        ChunkInfo info = ChunkInfoReader.Read(file);
        bool json = f.Has("--json");

        if (json)
        {
            var output = new
            {
                ok = info.Verdict != "unknown",
                command = "chunk-info",
                exitCode = 0,
                file = info.File,
                size = info.Size,
                runCount = info.RunCount,
                expected5N = info.Expected5N,
                expected4N = info.Expected4N,
                sumLengths = info.SumLengths,
                format = info.Format,
                verdict = info.Verdict
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("file:        " + info.File);
            Console.WriteLine("size:        " + info.Size);
            Console.WriteLine("runCount:    " + info.RunCount);
            Console.WriteLine("expected5N:  " + info.Expected5N);
            Console.WriteLine("expected4N:  " + info.Expected4N);
            Console.WriteLine("sumLengths:  " + info.SumLengths);
            Console.WriteLine("format:      " + info.Format);
            Console.WriteLine("verdict:     " + info.Verdict);
        }

        return 0;
    }

    // ---------------------------------------------------------------- fill

    static int RunFill(string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");
        bool dryRun = f.Has("--dry-run");
        bool yes = f.Has("--yes");

        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg))
            return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);

        string? fromText = f.Single("--from");
        if (string.IsNullOrEmpty(fromText))
            return ArgError("Нужен --from \"(X, Y, Z)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);

        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText))
        {
            if (!HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
        }

        string? blockText = f.Single("--block");
        if (string.IsNullOrEmpty(blockText))
            return ArgError("Нужен --block <id|имя>.");
        BlockEntry? resolved = BlockResolver.ResolveBlock(blockText);
        if (resolved is null)
            return ArgError("Блок не найден: " + blockText);
        BlockEntry block = resolved.Value;

        byte data = 0;
        string? dataText = f.Single("--data");
        if (!string.IsNullOrEmpty(dataText))
        {
            if (!byte.TryParse(dataText, NumberStyles.Integer, CultureInfo.InvariantCulture, out data))
                return ArgError("--data должно быть 0..255.");
        }

        string? lightText = f.Single("--light");
        if (!string.IsNullOrEmpty(lightText))
        {
            if (!byte.TryParse(lightText, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte light) || light > 12)
                return ArgError("--light должно быть 0..12.");
            if (block.Id != 1)
                return ArgError("--light можно указывать только для Air (id 1).");
            data = light;
        }

        if (!Directory.Exists(world))
            return Fail(json, "fill", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan span = ChunkSpan.Between(from, to);

        var errors = new List<string>();
        var warnings = new List<string>();
        FillOperation.Validate(world, span, block, errors, warnings);
        if (errors.Count > 0)
            return Fail(json, "fill", world, 1, errors, warnings);

        OperationPlan plan = FillOperation.BuildOperation(world, span, block, data);
        bool write = yes && !dryRun;

        DataPaths paths = ResolveDataPaths(f);
        var runner = new OperationRunner(paths);
        OperationResult result = runner.Run(plan, new OperationOptions
        {
            DryRun = !write,
            CancellationToken = Shutdown.Token,
            Progress = json || !write ? null : new ConsoleProgress()
        });

        if (!json && write)
            Console.Error.WriteLine();

        sw.Stop();
        int exitCode = ExitCodeFor(result);

        if (json)
        {
            var errorItems = result.Errors.Select(e => (object)new { file = "", message = e }).ToList();
            var output = new
            {
                ok = exitCode == 0,
                command = "fill",
                exitCode,
                world,
                plan = new
                {
                    create = plan.Create,
                    overwrite = plan.Overwrite,
                    delete = plan.Delete,
                    skip = plan.Skip
                },
                result = new
                {
                    written = result.Written,
                    skipped = 0,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    notWritten = result.NotWritten
                },
                errors = errorItems,
                warnings = result.Warnings,
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = result.OpId,
                durationMs = sw.ElapsedMilliseconds
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Блок: " + block.ToString() + " data " + data);
            Console.WriteLine("Чанков в области: " + plan.ChunkCount);
            Console.WriteLine("  создать:  " + plan.Create.Count);
            Console.WriteLine("  заменить: " + plan.Overwrite.Count);
            foreach (string warning in result.Warnings)
                Console.WriteLine("warning: " + warning);
            if (write)
            {
                Console.WriteLine("Записано: " + result.Written + ", ошибок: " + result.Failed
                                  + ", отменено: " + result.Cancelled + ", статус: " + result.Status);
                foreach (string error in result.Errors)
                    Console.WriteLine("error: " + error);
                if (!string.IsNullOrEmpty(result.BackupPath))
                    Console.WriteLine("Бэкап: " + result.BackupPath);
                Console.WriteLine("Операция: " + result.OpId);
            }
            else
            {
                Console.WriteLine(dryRun ? "dry-run: записей нет." : "Без --yes: только план, записей нет.");
            }
        }

        return exitCode;
    }

    static int ExitCodeFor(OperationResult result)
        => result.Status switch
        {
            "ok" or "dry-run" => 0,
            "partial" => 3,
            "cancelled" => 4,
            _ => 2
        };

    static int Fail(bool json, string command, string world, int exitCode, IEnumerable<string> errors, IEnumerable<string>? warnings = null)
    {
        foreach (string error in errors)
            Console.Error.WriteLine(error);

        if (json)
        {
            var output = new
            {
                schemaVersion = 1,
                ok = false,
                command,
                exitCode,
                world,
                plan = new
                {
                    create = Array.Empty<string>(),
                    overwrite = Array.Empty<string>(),
                    delete = Array.Empty<string>(),
                    skip = Array.Empty<string>()
                },
                result = new { written = 0, skipped = 0, failed = 0, cancelled = 0, notWritten = Array.Empty<string>() },
                errors = errors.Select(e => (object)new { file = "", message = e }).ToArray(),
                warnings = warnings?.ToArray() ?? Array.Empty<string>(),
                backupPath = (string?)null,
                operationId = (string?)null,
                durationMs = 0L
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }

        return exitCode;
    }

    // ---------------------------------------------------------------- export

    static int RunExport(string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");
        bool dryRun = f.Has("--dry-run");

        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg))
            return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);

        string? fromText = f.Single("--from");
        if (string.IsNullOrEmpty(fromText))
            return ArgError("Нужен --from \"(X, Y, Z)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);

        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText))
        {
            if (!HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
        }

        string? outArg = f.Single("--out");
        if (string.IsNullOrEmpty(outArg))
            return ArgError("Нужен --out <file.bsbuild>.");
        string outPath = BlockResolver.CleanPath(outArg);

        if (!Directory.Exists(world))
            return Fail(json, "export", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan span = ChunkSpan.Between(from, to);
        DataPaths paths = ResolveDataPaths(f);

        BsBuildPlan plan = BsBuildWriter.BuildPlan(world, span);
        if (!plan.Ok)
            return Fail(json, "export", world, 1, plan.Errors, plan.Warnings);

        BsBuildResult result = BsBuildWriter.Write(plan, outPath, paths, new OperationOptions
        {
            DryRun = dryRun,
            CancellationToken = Shutdown.Token,
            Progress = json || dryRun ? null : new ConsoleProgress()
        });

        if (!json && !dryRun)
            Console.Error.WriteLine();

        sw.Stop();

        int exitCode = result.Status switch
        {
            "ok" or "dry-run" => 0,
            "cancelled" => 4,
            _ => 2
        };

        if (json)
        {
            var output = new
            {
                ok = exitCode == 0,
                command = "export",
                exitCode,
                world,
                outPath = result.OutPath,
                plan = new
                {
                    create = plan.Entries.Select(e => e.ArchivePath).ToList(),
                    overwrite = Array.Empty<string>(),
                    delete = Array.Empty<string>(),
                    skip = result.Skipped
                },
                result = new
                {
                    written = result.Files.Count,
                    skipped = result.Skipped.Count,
                    failed = result.Errors.Count,
                    cancelled = result.Status == "cancelled" ? 1 : 0,
                    chunks = result.Chunks,
                    chests = result.Chests,
                    hasSign = result.HasSign,
                    bytes = result.Bytes
                },
                files = result.Files.Select(x => new { path = x.Path, bytes = x.Bytes, sha256 = x.Sha256, format = x.Format }).ToList(),
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = result.Warnings,
                backupPath = (string?)null,
                operationId = result.OpId,
                durationMs = sw.ElapsedMilliseconds,
                status = result.Status
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Чанков: " + result.Chunks + ", сундуков: " + result.Chests
                              + ", Sign: " + (result.HasSign ? "да" : "нет"));
            foreach (string warning in result.Warnings)
                Console.WriteLine("warning: " + warning);
            foreach (string skipped in result.Skipped)
                Console.WriteLine("skip: " + skipped);
            if (dryRun)
            {
                Console.WriteLine("dry-run: записей нет, архив не создан.");
            }
            else
            {
                Console.WriteLine("Архив: " + result.OutPath + " (" + result.Bytes + " байт, файлов: " + result.Files.Count + ")");
                Console.WriteLine("Статус: " + result.Status);
                foreach (string error in result.Errors)
                    Console.WriteLine("error: " + error);
                Console.WriteLine("Операция: " + result.OpId);
            }
        }

        return exitCode;
    }

    // ---------------------------------------------------------------- cut

    static int RunCut(string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");
        bool dryRun = f.Has("--dry-run");
        bool yes = f.Has("--yes");

        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg))
            return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);

        string? fromText = f.Single("--from");
        if (string.IsNullOrEmpty(fromText))
            return ArgError("Нужен --from \"(X, Y, Z)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);

        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText))
        {
            if (!HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
        }

        string? outArg = f.Single("--out");
        if (string.IsNullOrEmpty(outArg))
            return ArgError("Нужен --out <file.bsbuild>.");
        string outPath = BlockResolver.CleanPath(outArg);

        byte light = CutOperation.DefaultLight;
        string? lightText = f.Single("--light");
        if (!string.IsNullOrEmpty(lightText))
        {
            if (!byte.TryParse(lightText, NumberStyles.Integer, CultureInfo.InvariantCulture, out light) || light > 12)
                return ArgError("--light должно быть 0..12.");
        }

        if (!Directory.Exists(world))
            return Fail(json, "cut", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan span = ChunkSpan.Between(from, to);
        bool write = yes && !dryRun;
        CutResult outcome = CutOperation.Run(world, span, outPath, light, ResolveDataPaths(f),
            new OperationOptions
            {
                DryRun = !write,
                CancellationToken = Shutdown.Token,
                Progress = json || !write ? null : new ConsoleProgress()
            });

        if (!json && write)
            Console.Error.WriteLine();
        sw.Stop();

        int exitCode;
        if (outcome.Ok)
            exitCode = 0;
        else if (outcome.ValidationFailed)
            exitCode = 1;
        else if (outcome.Replace != null)
            exitCode = ExitCodeFor(outcome.Replace);
        else
            exitCode = 2;

        if (json)
        {
            var output = new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command = "cut",
                exitCode,
                world,
                outPath = Path.GetFullPath(outPath),
                plan = new
                {
                    create = outcome.Plan?.Replace?.Create ?? Array.Empty<string>(),
                    overwrite = outcome.Plan?.Replace?.Overwrite ?? Array.Empty<string>(),
                    delete = outcome.Plan?.Replace?.Delete ?? Array.Empty<string>(),
                    skip = outcome.Plan?.Replace?.Skip ?? Array.Empty<string>()
                },
                result = new
                {
                    written = outcome.Replace?.Written ?? 0,
                    deleted = outcome.Replace?.Deleted ?? 0,
                    skipped = outcome.Plan?.Replace?.Skip.Count ?? 0,
                    failed = outcome.Replace?.Failed ?? 0,
                    cancelled = outcome.Replace?.Cancelled ?? 0,
                    notWritten = outcome.Replace?.NotWritten ?? new List<string>(),
                    chunks = outcome.Export?.Chunks ?? 0,
                    chests = outcome.Export?.Chests ?? 0,
                    bytes = outcome.Export?.Bytes ?? 0
                },
                archive = new
                {
                    verified = outcome.Verify?.Ok == true,
                    hasSign = outcome.Verify?.Archive?.HasSign ?? false,
                    skipped = outcome.Export?.Skipped ?? new List<string>()
                },
                errors = outcome.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = outcome.Warnings,
                backupPath = outcome.BackupPath,
                operationId = outcome.OperationId,
                durationMs = sw.ElapsedMilliseconds,
                status = outcome.Status
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Архив: " + Path.GetFullPath(outPath));
            Console.WriteLine("Air data (light): " + light.ToString(CultureInfo.InvariantCulture));
            if (outcome.Plan?.Replace is { } plan)
            {
                Console.WriteLine("Чанков: " + plan.ChunkCount);
                Console.WriteLine("  заменить: " + plan.Overwrite.Count);
                Console.WriteLine("  создать:  " + plan.Create.Count);
                Console.WriteLine("  удалить сундуков: " + plan.Delete.Count);
            }

            foreach (string warning in outcome.Warnings)
                Console.WriteLine("warning: " + warning);
            foreach (string error in outcome.Errors)
                Console.WriteLine("error: " + error);
            if (write)
            {
                Console.WriteLine("Записано: " + (outcome.Replace?.Written ?? 0)
                                  + ", удалено: " + (outcome.Replace?.Deleted ?? 0)
                                  + ", ошибок: " + (outcome.Replace?.Failed ?? 0)
                                  + ", статус: " + outcome.Status);
                if (!string.IsNullOrEmpty(outcome.BackupPath))
                    Console.WriteLine("Бэкап: " + outcome.BackupPath);
                Console.WriteLine("Архив проверен: " + (outcome.Verify?.Ok == true));
                Console.WriteLine("Операция: " + (outcome.OperationId ?? ""));
            }
            else
            {
                Console.WriteLine(dryRun ? "dry-run: записей нет." : "Без --yes: только план, записей нет.");
            }
        }

        return exitCode;
    }

    // ---------------------------------------------------------------- import

    static bool TryIntFlag(Flags f, string name, int fallback, out int value, out string? error)
    {
        value = fallback;
        error = null;
        string? text = f.Single(name);
        if (string.IsNullOrEmpty(text))
            return true;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            error = name + " должно быть целым числом.";
            return false;
        }

        return true;
    }

    static bool TryImportSettings(Flags f, out int offX, out int offY, out int offZ,
        out BsBuildConflictOptions conflicts, out string? error)
    {
        conflicts = new BsBuildConflictOptions();
        error = null;
        offX = 0;
        offY = 0;
        offZ = 0;
        if (!TryIntFlag(f, "--offset-cx", 0, out offX, out error)
            || !TryIntFlag(f, "--offset-cy", 0, out offY, out error)
            || !TryIntFlag(f, "--offset-cz", 0, out offZ, out error))
            return false;

        string chunkPolicy = f.Single("--chunk-conflict") ?? "replace";
        string chestPolicy = f.Single("--chest-conflict") ?? "skip";
        if (!BsBuildConflictOptions.IsValid(chunkPolicy))
        {
            error = "--chunk-conflict: только replace или skip.";
            return false;
        }

        if (!BsBuildConflictOptions.IsValid(chestPolicy))
        {
            error = "--chest-conflict: только skip или replace.";
            return false;
        }

        conflicts = new BsBuildConflictOptions
        {
            ChunkConflict = chunkPolicy.ToLowerInvariant(),
            ChestConflict = chestPolicy.ToLowerInvariant()
        };
        return true;
    }

    static int RunImport(string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");
        bool dryRun = f.Has("--dry-run");
        bool yes = f.Has("--yes");

        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg))
            return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);

        string? fileArg = f.Single("--file");
        if (string.IsNullOrEmpty(fileArg))
            return ArgError("Нужен --file <file.bsbuild>.");
        string file = BlockResolver.CleanPath(fileArg);

        if (!TryImportSettings(f, out int offX, out int offY, out int offZ, out BsBuildConflictOptions conflicts, out string? settingsError))
            return ArgError(settingsError ?? "Неверные параметры импорта.");

        if (!Directory.Exists(world))
            return Fail(json, "import", world, 2, new[] { "Папка мира не найдена: " + world });
        if (!File.Exists(file))
            return Fail(json, "import", world, 2, new[] { "Архив не найден: " + file });

        BsBuildReadResult read = BsBuildReader.Read(file);
        if (!read.Ok)
            return Fail(json, "import", world, 1, read.Errors, read.Warnings);

        OperationPlan plan = BsBuildImporter.BuildPlan(world, read.Archive!, offX, offY, offZ, conflicts);
        if (plan.Errors.Count > 0)
            return Fail(json, "import", world, 1, plan.Errors, plan.Warnings);

        bool write = yes && !dryRun;
        var runner = new OperationRunner(ResolveDataPaths(f));
        OperationResult result = runner.Run(plan, new OperationOptions
        {
            DryRun = !write,
            CancellationToken = Shutdown.Token,
            Progress = json || !write ? null : new ConsoleProgress()
        });

        if (!json && write)
            Console.Error.WriteLine();
        sw.Stop();
        int exitCode = ExitCodeFor(result);

        if (json)
        {
            var output = new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command = "import",
                exitCode,
                world,
                file,
                plan = new
                {
                    create = plan.Create,
                    overwrite = plan.Overwrite,
                    delete = plan.Delete,
                    skip = plan.Skip
                },
                result = new
                {
                    written = result.Written,
                    skipped = plan.Skip.Count,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    notWritten = result.NotWritten
                },
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = result.Warnings,
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = result.OpId,
                durationMs = sw.ElapsedMilliseconds
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Архив: " + file + " (" + read.Archive!.Files.Count + " файлов)");
            Console.WriteLine("  создать:  " + plan.Create.Count);
            Console.WriteLine("  заменить: " + plan.Overwrite.Count);
            Console.WriteLine("  пропустить: " + plan.Skip.Count);
            foreach (string warning in result.Warnings)
                Console.WriteLine("warning: " + warning);
            if (write)
            {
                Console.WriteLine("Записано: " + result.Written + ", ошибок: " + result.Failed
                                  + ", отменено: " + result.Cancelled + ", статус: " + result.Status);
                foreach (string error in result.Errors)
                    Console.WriteLine("error: " + error);
                if (!string.IsNullOrEmpty(result.BackupPath))
                    Console.WriteLine("Бэкап: " + result.BackupPath);
                Console.WriteLine("Операция: " + result.OpId);
            }
            else
            {
                Console.WriteLine(dryRun ? "dry-run: записей нет." : "Без --yes: только план, записей нет.");
            }
        }

        return exitCode;
    }

    // ---------------------------------------------------------------- copy

    static int RunCopy(string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");
        bool dryRun = f.Has("--dry-run");
        bool yes = f.Has("--yes");

        string? sourceArg = f.Single("--source-world");
        if (string.IsNullOrEmpty(sourceArg))
            return ArgError("Нужен --source-world <dir>.");
        string source = BlockResolver.CleanPath(sourceArg);

        string? targetArg = f.Single("--target-world");
        if (string.IsNullOrEmpty(targetArg))
            return ArgError("Нужен --target-world <dir>.");
        string target = BlockResolver.CleanPath(targetArg);

        string? fromText = f.Single("--from");
        if (string.IsNullOrEmpty(fromText))
            return ArgError("Нужен --from \"(X, Y, Z)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);

        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText))
        {
            if (!HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
        }

        if (!TryImportSettings(f, out int offX, out int offY, out int offZ, out BsBuildConflictOptions conflicts, out string? settingsError))
            return ArgError(settingsError ?? "Неверные параметры копии.");

        ChunkSpan span = ChunkSpan.Between(from, to);
        BsBuildCopyResult outcome = BsBuildCopier.Run(source, span, target, offX, offY, offZ,
            ResolveDataPaths(f),
            new OperationOptions
            {
                DryRun = !yes || dryRun,
                CancellationToken = Shutdown.Token,
                Progress = json || (!yes || dryRun) ? null : new ConsoleProgress()
            },
            conflicts);

        int exitCode;
        if (outcome.Ok)
            exitCode = 0;
        else if (outcome.Result != null)
            exitCode = ExitCodeFor(outcome.Result);
        else
            exitCode = outcome.ValidationFailed ? 1 : 2;

        if (!json && yes && !dryRun)
            Console.Error.WriteLine();
        sw.Stop();

        if (json)
        {
            var output = new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command = "copy",
                exitCode,
                world = target,
                sourceWorld = source,
                plan = new
                {
                    create = outcome.Plan?.Create ?? Array.Empty<string>(),
                    overwrite = outcome.Plan?.Overwrite ?? Array.Empty<string>(),
                    delete = outcome.Plan?.Delete ?? Array.Empty<string>(),
                    skip = outcome.Plan?.Skip ?? Array.Empty<string>()
                },
                result = new
                {
                    written = outcome.Result?.Written ?? 0,
                    skipped = outcome.Result != null ? outcome.Plan?.Skip.Count ?? 0 : 0,
                    failed = outcome.Result?.Failed ?? 0,
                    cancelled = outcome.Result?.Cancelled ?? 0,
                    notWritten = outcome.Result?.NotWritten ?? new List<string>()
                },
                errors = outcome.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = outcome.Warnings,
                backupPath = string.IsNullOrEmpty(outcome.Result?.BackupPath) ? null : outcome.Result.BackupPath,
                operationId = outcome.Result?.OpId,
                durationMs = sw.ElapsedMilliseconds,
                status = outcome.Result?.Status ?? "error"
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Источник: " + source);
            Console.WriteLine("Цель: " + target);
            if (outcome.Plan != null)
            {
                Console.WriteLine("Чанков: " + outcome.Plan.ChunkCount);
                Console.WriteLine("  создать:  " + outcome.Plan.Create.Count);
                Console.WriteLine("  заменить: " + outcome.Plan.Overwrite.Count);
                Console.WriteLine("  пропустить: " + outcome.Plan.Skip.Count);
            }

            foreach (string warning in outcome.Warnings)
                Console.WriteLine("warning: " + warning);
            foreach (string error in outcome.Errors)
                Console.WriteLine("error: " + error);
            if (outcome.Result != null && yes && !dryRun)
            {
                Console.WriteLine("Записано: " + outcome.Result.Written + ", ошибок: " + outcome.Result.Failed
                                  + ", отменено: " + outcome.Result.Cancelled + ", статус: " + outcome.Result.Status);
                if (!string.IsNullOrEmpty(outcome.Result.BackupPath))
                    Console.WriteLine("Бэкап: " + outcome.Result.BackupPath);
                Console.WriteLine("Операция: " + outcome.Result.OpId);
            }
            else
            {
                Console.WriteLine(dryRun ? "dry-run: записей нет." : "Без --yes: только план, записей нет.");
            }
        }

        return exitCode;
    }

    // ---------------------------------------------------------------- backup

    static int RunBackup(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], "list", StringComparison.OrdinalIgnoreCase))
            return ArgError("Использование: backup list [--world <dir>] [--backup-root <dir>] [--json]");

        var flags = ParseFlags(args[1..], out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        DataPaths paths = ResolveDataPaths(f);
        var service = new BackupService(paths);
        string? world = f.Single("--world");
        List<BackupInfo> backups = string.IsNullOrWhiteSpace(world)
            ? service.ListAllBackups()
            : service.ListBackups(WorldPaths.WorldName(BlockResolver.CleanPath(world)));

        if (f.Has("--json"))
        {
            var items = backups.Select(b => new
            {
                opId = b.OpId,
                createdUtc = b.CreatedUtc.ToString("o", CultureInfo.InvariantCulture),
                worldName = b.WorldName,
                backupPath = b.BackupPath,
                operationType = b.OperationType,
                status = b.Status,
                fileCount = b.FileCount
            }).ToList();
            var output = new
            {
                ok = true,
                command = "backup/list",
                exitCode = 0,
                count = backups.Count,
                backups = items
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Бэкапов: " + backups.Count);
            foreach (BackupInfo backup in backups)
            {
                Console.WriteLine(backup.CreatedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                                  + "  " + backup.Status.PadRight(10) + "  " + backup.OperationType.PadRight(8)
                                  + "  " + backup.WorldName + "  файлов: " + backup.FileCount);
                Console.WriteLine("  " + backup.OpId + "  " + backup.BackupPath);
            }
        }

        return 0;
    }

    // ---------------------------------------------------------------- restore

    static int RunRestore(string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");
        bool yes = f.Has("--yes");
        bool dryRun = f.Has("--dry-run");

        string? backupArg = f.Single("--backup");
        if (string.IsNullOrEmpty(backupArg))
            return ArgError("Нужен --backup <dir|snapshot.zip>.");
        string backupPath = BlockResolver.CleanPath(backupArg);

        DataPaths paths = ResolveDataPaths(f);
        var service = new RestoreService(paths);
        RestorePlan plan = service.BuildPlan(backupPath);

        if (!plan.Ok)
        {
            foreach (string error in plan.Errors)
                Console.Error.WriteLine(error);
            if (json)
            {
                var failed = new
                {
                    ok = false,
                    command = "restore",
                    exitCode = 1,
                    world = plan.WorldPath,
                    backupPath,
                    plan = new { restore = Array.Empty<string>(), delete = Array.Empty<string>() },
                    result = new { restored = 0, deleted = 0 },
                    errors = plan.Errors.Select(e => (object)new { file = "", message = e }).ToArray(),
                    warnings = plan.Warnings.ToArray(),
                    operationId = (string?)null,
                    durationMs = sw.ElapsedMilliseconds
                };
                Console.WriteLine(JsonSerializer.Serialize(failed, JsonOptions));
            }

            return 1;
        }

        bool write = yes && !dryRun;
        if (!write)
        {
            sw.Stop();
            if (json)
            {
                var preview = new
                {
                    ok = true,
                    command = "restore",
                    exitCode = 0,
                    world = plan.WorldPath,
                    backupPath,
                    plan = new { restore = plan.Restore, delete = plan.Delete },
                    result = new { restored = 0, deleted = 0 },
                    errors = Array.Empty<object>(),
                    warnings = plan.Warnings,
                    operationId = (string?)null,
                    durationMs = sw.ElapsedMilliseconds
                };
                Console.WriteLine(JsonSerializer.Serialize(preview, JsonOptions));
            }
            else
            {
                Console.WriteLine("Бэкап: " + plan.BackupDir);
                Console.WriteLine("Операция: " + plan.OpId + ", мир: " + plan.WorldPath);
                Console.WriteLine("Восстановить файлов: " + plan.Restore.Count);
                foreach (string file in plan.Restore)
                    Console.WriteLine("  restore: " + file);
                Console.WriteLine("Удалить созданных файлов: " + plan.Delete.Count);
                foreach (string file in plan.Delete)
                    Console.WriteLine("  delete:  " + file);
                Console.WriteLine(dryRun ? "dry-run: записей нет." : "Без --yes: только план, записей нет.");
            }

            return 0;
        }

        RestoreResult result = service.Restore(plan, new OperationOptions
        {
            CancellationToken = Shutdown.Token
        });

        sw.Stop();
        int exitCode = result.Status switch
        {
            "ok" => 0,
            "partial" => 3,
            "cancelled" => 4,
            _ => 2
        };

        if (json)
        {
            var output = new
            {
                ok = exitCode == 0,
                command = "restore",
                exitCode,
                world = result.WorldPath,
                backupPath,
                plan = new { restore = plan.Restore, delete = plan.Delete },
                result = new { restored = result.Restored, deleted = result.Deleted },
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToArray(),
                warnings = result.Warnings,
                backupPathOut = string.IsNullOrEmpty(result.FreshBackupPath) ? null : result.FreshBackupPath,
                operationId = result.OpId,
                durationMs = sw.ElapsedMilliseconds,
                status = result.Status
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + result.WorldPath);
            Console.WriteLine("Восстановлено: " + result.Restored + ", удалено: " + result.Deleted
                              + ", статус: " + result.Status);
            if (!string.IsNullOrEmpty(result.FreshBackupPath))
                Console.WriteLine("Свежий бэкап: " + result.FreshBackupPath);
            foreach (string error in result.Errors)
                Console.WriteLine("error: " + error);
            Console.WriteLine("Операция: " + result.OpId);
        }

        return exitCode;
    }

    static int ArgError(string message)
    {
        Console.Error.WriteLine(message);
        return 5;
    }

    sealed class ConsoleProgress : IProgress<OperationProgress>
    {
        public void Report(OperationProgress progress)
        {
            if (progress.TotalFiles <= 0)
                return;
            Console.Error.Write("\r" + progress.DoneFiles.ToString(CultureInfo.InvariantCulture) + "/"
                                + progress.TotalFiles.ToString(CultureInfo.InvariantCulture) + " "
                                + progress.CurrentFile + "            ");
        }
    }

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ---------------------------------------------------------------- flags

    sealed class Flags
    {
        readonly Dictionary<string, List<string>> values = new(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> switches = new(StringComparer.OrdinalIgnoreCase);

        public bool Has(string name) => switches.Contains(name);

        public string? Single(string name)
            => values.TryGetValue(name, out List<string>? list) && list.Count > 0 ? list[^1] : null;

        public void AddValue(string name, string value)
        {
            if (!values.TryGetValue(name, out List<string>? list))
            {
                list = new List<string>();
                values[name] = list;
            }

            list.Add(value);
        }

        public void AddSwitch(string name) => switches.Add(name);
    }

    static Flags? ParseFlags(string[] args, out string? error)
    {
        error = null;
        var flags = new Flags();
        int i = 0;
        while (i < args.Length)
        {
            string token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                error = "Лишний аргумент: " + token;
                return null;
            }

            if (token is "--yes" or "--dry-run" or "--json")
            {
                flags.AddSwitch(token);
                i++;
                continue;
            }

            if (token is not ("--world" or "--from" or "--to" or "--block" or "--data" or "--light" or "--file"
                or "--backup" or "--backup-root" or "--out" or "--source-world" or "--target-world"
                or "--offset-cx" or "--offset-cy" or "--offset-cz" or "--chunk-conflict" or "--chest-conflict"))
            {
                error = "Неизвестный флаг: " + token;
                return null;
            }

            int start = i + 1;
            int end = start;
            if (token is "--from" or "--to")
            {
                // Allow unquoted HUD coordinates such as: --from (120, -30, 64)
                while (end < args.Length && !args[end].StartsWith("--", StringComparison.Ordinal))
                    end++;
            }
            else if (start < args.Length)
            {
                end = start + 1;
            }

            if (end <= start)
            {
                error = "Флаг " + token + " требует значение.";
                return null;
            }

            flags.AddValue(token, string.Join(" ", args[start..end]));
            i = end;
        }

        return flags;
    }
}
