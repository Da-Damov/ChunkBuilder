using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using ChunkBuilder;
using ChunkBuilder.Scripting;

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
                "generate" => RunGenerate(rest),
                "relight" => RunRelight(rest),
                "export" => RunExport(rest),
                "cut" => RunCut(rest),
                "import" => RunImport(rest),
                "copy" => RunCopy(rest),
                "backup" => RunBackup(rest),
                "restore" => RunRestore(rest),
                "sign" => RunSign(rest),
                "chest" => RunChest(rest),
                "world" => RunWorld(rest),
                "config" => RunConfig(rest),
                "recent" => RunRecent(rest),
                "cubic" => RunCubic(rest),
                "preset" => RunPreset(rest),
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
        "  # координаты HUD/FPS: (X, Z, Y), второе — глубина Z, третье — высота Y\n" +
        "  fill --world <dir> --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"] --block <id|name> [--data 0..255] [--light 0..12] [--yes] [--dry-run] [--json]\n" +
        "  generate --world <dir> --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"] --mode terrain|fields|beautiful\n" +
        "      [--preset \"Снежные горы\"|\"Стандарт\"|\"Острова\"|\"Поля\"]\n" +
        "      [--seed N] [--base-height N] [--amplitude N] [--frequency F] [--fade N] [--flat-height N]\n" +
        "      [--water-level N] [--river-depth N] [--coal N] [--iron N] [--gold N]\n" +
        "      [--waterfalls true|false] [--sun 0..15] [--overwrite|--rebuild] [--allow-over-limit] [--threads N]\n" +
        "      [--dry-run] [--yes] [--json]\n" +
        "  relight --world <dir> --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"] --sun 0..15\n" +
        "      [--allow-over-limit] [--dry-run] [--yes] [--json]\n" +
        "  # generate: по умолчанию skip существующих, --overwrite, --rebuild = delete+create; только .chunk\n" +
        "  # --threads: 0 = все ядра, иначе 1..CPU (на Android максимум 4)\n" +
        "  # relight: data = Water ? 0 : Sun; md-4/unknown и id>500 пропускаются с warning\n" +
        "  export --world <dir> --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"] [--out <file.bsbuild> | --name <file>]\n" +
        "      [--dry-run] [--json] [--backup-root <dir>]\n" +
        "  cut --world <dir> --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"] [--out <dir>]\n" +
        "      [--cut-mode delete|copy|air] [--copy] [--light 0..12] [--dry-run] [--yes] [--json]\n" +
        "      [--backup-root <dir>]\n" +
        "  # export пишет .bsbuild в <данные>/Export; cut копирует Sign и .chunk/.chest в <данные>/Cut/<имя мира>\n" +
        "  # cut по умолчанию удаляет чанки; --light без --cut-mode включает legacy Air\n" +
        "  import --world <dir> --file <file.bsbuild> [--offset-cx N] [--offset-cy N] [--offset-cz N]\n" +
        "         [--chunk-conflict replace|skip|ask] [--chest-conflict skip|replace|ask] [--dry-run] [--yes] [--json]\n" +
        "  copy --source-world <dir> --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"] --target-world <dir>\n" +
        "       [--offset-cx N] [--offset-cy N] [--offset-cz N] [--chunk-conflict replace|skip|ask]\n" +
        "       [--chest-conflict skip|replace|ask] [--dry-run] [--yes] [--json]\n" +
        "  backup list [--world <dir>] [--backup-root <dir>] [--json]\n" +
        "  backup create --world <dir> [--scope world|chunks] [--from \"(X, Z, Y)\"] [--to \"(X, Z, Y)\"]\n" +
        "                [--yes] [--dry-run] [--backup-root <dir>] [--json]\n" +
        "  # create: scope=world — весь мир; scope=chunks — текущий диапазон (нужен --from)\n" +
        "  restore --backup <dir|snapshot.zip> [--yes] [--dry-run] [--backup-root <dir>] [--json]\n" +
        "  sign list --world <dir> [--from \"(X, Z, Y)\"] [--to \"(X, Z, Y)\"] [--json]\n" +
        "  sign add --world <dir> --x N --y N --z N --text <text> [--yes] [--dry-run] [--json]\n" +
        "  sign set --world <dir> --x N --y N --z N --text <text> [--yes] [--dry-run] [--json]\n" +
        "  sign remove --world <dir> --x N --y N --z N [--yes] [--dry-run] [--json]\n" +
        "  chest list --world <dir> [--from \"(X, Z, Y)\"] [--to \"(X, Z, Y)\"] [--json]\n" +
        "  chest show --world <dir> [--at \"(X, Z, Y)\" | --x N --y N --z N] [--json]\n" +
        "  chest create|add|set|remove --world <dir> [--at \"(X, Z, Y)\" | --x N --y N --z N]\n" +
        "      [--name <text> --data 0..255 --count 0..4294967295] [--slot N] [--yes] [--dry-run] [--json]\n" +
        "  world meta show --world <dir> [--json]\n" +
        "  world meta set --world <dir> [--mode Story|Survival|Hardcore|Exploring]\n" +
        "      [--seed <text>] [--spawn-x N --spawn-y N --spawn-z N] [--force-unknown-meta]\n" +
        "      [--dry-run] [--yes] [--json]\n" +
        "  # meta set: --spawn-x/y/z в порядке HUD (X, Z, Y); version, time.dat, beds, Plants только для чтения\n" +
        "  chunk-info --file <path> [--json]\n" +
        "  config get --key <name> [--json]\n" +
        "  config set --key <name> --value <text> [--json]\n" +
        "  config list [--json]\n" +
        "  recent list [--json]\n" +
        "  recent add --world <dir> [--json]\n" +
        "  recent remove --world <dir> [--json]\n" +
        "  cubic check --scripts <файл|папка> [--recipe <файл>] [--json]\n" +
        "  cubic run --scripts <файл|папка> --world <путь> --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"] --seed N\n" +
        "      [--recipe <файл>] [--overwrite] [--backup touched|none] [--default-light 0..15] [--threads N]\n" +
        "      [--dry-run] [--yes] [--json]\n" +
        "  preset list [--root <dir>] [--json]\n" +
        "  preset check --preset \"<папка>\" [--json]\n" +
        "  preset run --preset \"<папка>\" --world \"<мир>\" --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"]\n" +
        "      [--seed N] [--default-light 0..15] [--overwrite] [--backup touched|none] [--threads N]\n" +
        "      [--allow-over-limit] [--rebuild] [--dry-run] [--yes] [--json]\n" +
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
        if (result == "ok")
            result = ScriptSelfTest.Run();
        if (result == "ok")
            result = PresetCliSelfTest();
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
            return ArgError("Нужен --from \"(X, Z, Y)\".");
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
                plan = plan.ToDto(),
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

    // ---------------------------------------------------------------- generate

    static int RunGenerate(string[] args)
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
            return ArgError("Нужен --from \"(X, Z, Y)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);

        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText))
        {
            if (!HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
        }

        string? modeText = f.Single("--mode");
        GenerationMode mode;
        switch ((modeText ?? "").Trim().ToLowerInvariant())
        {
            case "terrain": mode = GenerationMode.Terrain; break;
            case "fields": mode = GenerationMode.Fields; break;
            case "beautiful": mode = GenerationMode.Beautiful; break;
            default: return ArgError("Нужен --mode terrain|fields|beautiful.");
        }

        TerrainPreset preset = TerrainPresets.DefaultFor(mode);
        string? presetText = f.Single("--preset");
        if (!string.IsNullOrWhiteSpace(presetText))
        {
            TerrainPreset? found = TerrainPresets.Find(presetText);
            if (found is null)
                return ArgError("Неизвестный пресет: " + presetText + ". Доступны: " + TerrainPresets.Names + ".");
            preset = found;
        }

        int seed = 12345;
        int baseHeight = preset.BaseHeight;
        int amplitude = preset.Amplitude;
        double frequency = preset.Frequency;
        int fade = preset.FadeWidth;
        int flatHeight = 0;
        int waterLevel = preset.WaterLevel;
        int riverDepth = preset.RiverDepth;
        int coal = preset.CoalPercent;
        int iron = preset.IronPercent;
        int gold = preset.GoldPercent;
        int sun = mode == GenerationMode.Beautiful ? 1 : 0;
        bool waterfalls = true;

        string? numberError = ReadInt(f, "--seed", ref seed)
                              ?? ReadInt(f, "--base-height", ref baseHeight)
                              ?? ReadInt(f, "--amplitude", ref amplitude)
                              ?? ReadDouble(f, "--frequency", ref frequency)
                              ?? ReadInt(f, "--fade", ref fade)
                              ?? ReadInt(f, "--flat-height", ref flatHeight)
                              ?? ReadInt(f, "--water-level", ref waterLevel)
                              ?? ReadInt(f, "--river-depth", ref riverDepth)
                              ?? ReadInt(f, "--coal", ref coal)
                              ?? ReadInt(f, "--iron", ref iron)
                              ?? ReadInt(f, "--gold", ref gold)
                              ?? ReadInt(f, "--sun", ref sun);
        if (numberError != null)
            return ArgError(numberError);

        string? waterfallText = f.Single("--waterfalls");
        if (!string.IsNullOrWhiteSpace(waterfallText))
        {
            switch (waterfallText.Trim().ToLowerInvariant())
            {
                case "true" or "1": waterfalls = true; break;
                case "false" or "0": waterfalls = false; break;
                default: return ArgError("--waterfalls должно быть true|false.");
            }
        }

        if (!Directory.Exists(world))
            return Fail(json, "generate", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan span = ChunkSpan.Between(from, to);
        bool allowOverLimit = f.Has("--allow-over-limit");
        if (GenerateOperation.ExceedsSoftLimit(span) && !allowOverLimit)
        {
            return Fail(json, "generate", world, 1, new[]
            {
                "Диапазон " + span.Count + " чанков больше мягкого лимита " + ChunkSpan.MaxChunks
                + ". Уменьшите диапазон или добавьте --allow-over-limit."
            });
        }

        var request = new GenerationRequest
        {
            Span = span,
            Mode = mode,
            Seed = seed,
            BaseHeight = baseHeight,
            Amplitude = amplitude,
            Frequency = frequency,
            FadeWidth = fade,
            FlatHeight = flatHeight,
            WaterLevel = waterLevel,
            RiverDepth = riverDepth,
            CoalPercent = coal,
            IronPercent = iron,
            GoldPercent = gold,
            Waterfalls = waterfalls,
            SunLevel = sun,
            OverwriteExisting = f.Has("--overwrite"),
            DeleteExisting = f.Has("--rebuild")
        };

        GeneratePlan preview = GenerateOperation.BuildPlan(world, request);
        if (!preview.Ok)
            return Fail(json, "generate", world, 1, preview.Errors, preview.Warnings);

        int threads = 0;
        string? threadsError = ReadInt(f, "--threads", ref threads);
        if (threadsError != null)
            return ArgError(threadsError);
        if (threads is < 0 || threads > GenerateOperation.MaxThreads)
            return ArgError("--threads должно быть 0 (все ядра) или 1.."
                + GenerateOperation.MaxThreads.ToString(CultureInfo.InvariantCulture) + ".");
        OperationPlan operation = GenerateOperation.BuildOperation(world, request, preview, threads, Shutdown.Token);
        bool write = yes && !dryRun;

        DataPaths paths = ResolveDataPaths(f);
        var runner = new OperationRunner(paths);
        OperationResult result = runner.Run(operation, new OperationOptions
        {
            DryRun = !write,
            CancellationToken = Shutdown.Token,
            Progress = json || !write ? null : new ConsoleProgress()
        });

        if (!json && write)
            Console.Error.WriteLine();

        sw.Stop();
        int exitCode = ExitCodeFor(result);

        int skipped = preview.Skip.Count + (int)Math.Max(0, preview.Planned - preview.Processed);

        if (json)
        {
            var planJson = new
            {
                type = "generate",
                worldPath = world,
                worldName = WorldPaths.WorldName(world),
                description = preview.Description,
                needsBackup = preview.NeedsBackup,
                chunkCount = preview.ChunkCount,
                create = preview.Create,
                overwrite = preview.Overwrite,
                delete = preview.Delete,
                skip = preview.Skip,
                actionableCount = preview.Create.Count + preview.Overwrite.Count + preview.Delete.Count,
                limited = preview.Limited,
                limit = preview.Limited ? preview.Limit : (long?)null,
                planned = preview.Planned,
                processed = preview.Processed,
                warnings = preview.Warnings,
                errors = preview.Errors
            };

            object resultJson = request.DeleteExisting
                ? new
                {
                    written = result.Written,
                    skipped,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    deleted = result.Deleted,
                    notWritten = result.NotWritten
                }
                : new
                {
                    written = result.Written,
                    skipped,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    notWritten = result.NotWritten
                };

            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command = "generate",
                exitCode,
                world,
                plan = planJson,
                result = resultJson,
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = result.Warnings,
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = result.OpId,
                durationMs = sw.ElapsedMilliseconds
            }, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Режим: " + modeText + ", сид: " + seed + ", солнце: " + sun
                              + (mode == GenerationMode.Fields ? ", амплитуда 0" : ", амплитуда " + amplitude));
            Console.WriteLine("Чанков в области: " + preview.Planned + ", к обработке: " + preview.Processed
                              + (preview.Limited ? " (ограничено " + preview.Limit + ")" : ""));
            Console.WriteLine("  создать:   " + preview.Create.Count);
            Console.WriteLine("  заменить:  " + preview.Overwrite.Count);
            Console.WriteLine("  удалить:   " + preview.Delete.Count);
            Console.WriteLine("  пропустить:" + preview.Skip.Count);
            foreach (string warning in result.Warnings)
                Console.WriteLine("warning: " + warning);
            if (write)
            {
                Console.WriteLine("Записано: " + result.Written + ", удалено: " + result.Deleted
                                  + ", ошибок: " + result.Failed + ", отменено: " + result.Cancelled
                                  + ", статус: " + result.Status);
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

    // ---------------------------------------------------------------- relight

    static int RunRelight(string[] args)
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
            return ArgError("Нужен --from \"(X, Z, Y)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);

        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText))
        {
            if (!HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
        }

        string? sunText = f.Single("--sun");
        if (string.IsNullOrWhiteSpace(sunText))
            return ArgError("Нужен --sun 0..15.");
        if (!int.TryParse(sunText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sun))
            return ArgError("--sun должно быть 0..15.");
        if (sun < 0 || sun > 15)
            return ArgError("--sun должно быть 0..15.");

        if (!Directory.Exists(world))
            return Fail(json, "relight", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan span = ChunkSpan.Between(from, to);
        bool allowOverLimit = f.Has("--allow-over-limit");
        if (GenerateOperation.ExceedsSoftLimit(span) && !allowOverLimit)
        {
            return Fail(json, "relight", world, 1, new[]
            {
                "Диапазон " + span.Count + " чанков больше мягкого лимита " + ChunkSpan.MaxChunks
                + ". Уменьшите диапазон или добавьте --allow-over-limit."
            });
        }

        RelightPlan preview = RelightOperation.BuildPlan(world, span, sun);
        if (!preview.Ok)
            return Fail(json, "relight", world, 1, preview.Errors, preview.Warnings);

        OperationPlan operation = RelightOperation.BuildOperation(world, span, sun, preview);
        bool write = yes && !dryRun;

        DataPaths paths = ResolveDataPaths(f);
        var runner = new OperationRunner(paths);
        OperationResult result = runner.Run(operation, new OperationOptions
        {
            DryRun = !write,
            CancellationToken = Shutdown.Token,
            Progress = json || !write ? null : new ConsoleProgress()
        });

        if (!json && write)
            Console.Error.WriteLine();

        sw.Stop();
        int exitCode = ExitCodeFor(result);
        int skipped = preview.Skip.Count + (int)Math.Max(0, preview.Planned - preview.Processed);

        if (json)
        {
            var planJson = new
            {
                type = "relight",
                worldPath = world,
                worldName = WorldPaths.WorldName(world),
                description = preview.Description,
                needsBackup = preview.NeedsBackup,
                chunkCount = preview.ChunkCount,
                create = Array.Empty<string>(),
                overwrite = preview.Overwrite,
                delete = Array.Empty<string>(),
                skip = preview.Skip,
                actionableCount = preview.Overwrite.Count,
                limited = preview.Limited,
                limit = preview.Limited ? preview.Limit : (long?)null,
                planned = preview.Planned,
                processed = preview.Processed,
                warnings = preview.Warnings,
                errors = preview.Errors
            };

            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command = "relight",
                exitCode,
                world,
                plan = planJson,
                result = new
                {
                    written = result.Written,
                    skipped,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    notWritten = result.NotWritten
                },
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = result.Warnings,
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = result.OpId,
                durationMs = sw.ElapsedMilliseconds
            }, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Освещение: data = Water ? 0 : " + sun);
            Console.WriteLine("Чанков в области: " + preview.Planned + ", к обработке: " + preview.Processed
                              + (preview.Limited ? " (ограничено " + preview.Limit + ")" : ""));
            Console.WriteLine("  заменить:  " + preview.Overwrite.Count);
            Console.WriteLine("  пропустить:" + preview.Skip.Count);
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
            return ArgError("Нужен --from \"(X, Z, Y)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);

        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText))
        {
            if (!HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
        }

        DataPaths paths = ResolveDataPaths(f);
        string outPath;
        try
        {
            outPath = WorldArtifactPaths.Resolve(paths, f.Single("--out"), f.Single("--name"), world, cut: false);
        }
        catch (ArgumentException ex)
        {
            return ArgError(ex.Message);
        }

        if (!Directory.Exists(world))
            return Fail(json, "export", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan span = ChunkSpan.Between(from, to);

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
            return ArgError("Нужен --from \"(X, Z, Y)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);

        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText))
        {
            if (!HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
        }

        DataPaths paths = ResolveDataPaths(f);
        string outPath;
        try
        {
            outPath = WorldArtifactPaths.ResolveCutFolder(paths, f.Single("--out"));
        }
        catch (ArgumentException ex)
        {
            return ArgError(ex.Message);
        }

        CutMode mode = CutMode.Delete; // по умолчанию чанки удаляются из мира
        string? modeText = f.Single("--cut-mode");
        string? lightText = f.Single("--light");
        bool modeSpecified = !string.IsNullOrEmpty(modeText) || f.Has("--copy");
        if (!string.IsNullOrEmpty(modeText))
        {
            switch (modeText.Trim().ToLowerInvariant())
            {
                case "delete": mode = CutMode.Delete; break;
                case "copy": mode = CutMode.Copy; break;
                case "air": mode = CutMode.Air; break;
                default: return ArgError("--cut-mode: только delete, copy или air.");
            }
        }

        if (f.Has("--copy"))
        {
            if (!string.IsNullOrEmpty(modeText) && mode != CutMode.Copy)
                return ArgError("--copy несовместим с --cut-mode " + modeText + ".");
            mode = CutMode.Copy;
        }

        // Старые скрипты с --light сохраняют legacy-поведение: замена чанков на Air.
        if (!string.IsNullOrEmpty(lightText) && !modeSpecified)
            mode = CutMode.Air;

        byte light = CutOperation.DefaultLight;
        if (!string.IsNullOrEmpty(lightText))
        {
            if (mode != CutMode.Air)
                return ArgError("--light можно указывать только с --cut-mode air.");
            if (!byte.TryParse(lightText, NumberStyles.Integer, CultureInfo.InvariantCulture, out light) || light > 12)
                return ArgError("--light должно быть 0..12.");
        }

        if (!Directory.Exists(world))
            return Fail(json, "cut", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan span = ChunkSpan.Between(from, to);
        bool write = yes && !dryRun;
        CutResult outcome = CutOperation.Run(world, span, outPath, light, mode, paths,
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
                cutMode = mode.ToString().ToLowerInvariant(),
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
                cutFolder = new
                {
                    path = outcome.ArchivePath,
                    worldName = WorldPaths.WorldName(world),
                    verified = outcome.Verify?.Ok == true,
                    files = outcome.Export?.Files.Select(f => f.Path).ToList() ?? new List<string>(),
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
            Console.WriteLine("Папка Cut: " + outcome.ArchivePath);
            Console.WriteLine("Режим: " + mode.ToString().ToLowerInvariant());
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
                Console.WriteLine("Копия в Cut проверена: " + (outcome.Verify?.Ok == true));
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
        if (!BsBuildConflictOptions.IsStoredPolicy(chunkPolicy))
        {
            error = "--chunk-conflict: только replace, skip или ask.";
            return false;
        }

        if (!BsBuildConflictOptions.IsStoredPolicy(chestPolicy))
        {
            error = "--chest-conflict: только skip, replace или ask.";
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
                plan = plan.ToDto(),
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
            return ArgError("Нужен --from \"(X, Z, Y)\".");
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

        var conflictReport = new
        {
            chunk = (outcome.Conflicts?.Chunk ?? Array.Empty<string>()).ToList(),
            chest = (outcome.Conflicts?.Chest ?? Array.Empty<string>()).ToList(),
            chunkPolicy = outcome.Conflicts?.ChunkPolicy ?? "replace",
            chestPolicy = outcome.Conflicts?.ChestPolicy ?? "skip"
        };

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
                conflicts = conflictReport,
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
                Console.WriteLine("  конфликты: чанков " + conflictReport.chunk.Count + ", сундуков " + conflictReport.chest.Count);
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
        if (args.Length == 0 || string.Equals(args[0], "list", StringComparison.OrdinalIgnoreCase))
            return RunBackupList(args.Length == 0 ? args : args[1..]);
        if (string.Equals(args[0], "create", StringComparison.OrdinalIgnoreCase))
            return RunBackupCreate(args[1..]);
        return ArgError("Использование: backup list|create [flags]");
    }

    static int RunBackupCreate(string[] args)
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
        if (!Directory.Exists(world))
            return Fail(json, "backup/create", world, 2, new[] { "Папка мира не найдена: " + world });

        var scope = BackupScope.WholeWorld;
        string? scopeText = f.Single("--scope");
        if (!string.IsNullOrEmpty(scopeText))
        {
            if (string.Equals(scopeText, "chunks", StringComparison.OrdinalIgnoreCase))
                scope = BackupScope.CurrentRange;
            else if (string.Equals(scopeText, "world", StringComparison.OrdinalIgnoreCase))
                scope = BackupScope.WholeWorld;
            else
                return ArgError("--scope должно быть world или chunks.");
        }

        ChunkSpan? span = null;
        if (scope == BackupScope.CurrentRange)
        {
            string? fromText = f.Single("--from");
            if (string.IsNullOrEmpty(fromText))
                return ArgError("Для --scope chunks нужен --from \"(X, Z, Y)\".");
            if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
                return ArgError(hudError);
            HudPoint to = from;
            string? toText = f.Single("--to");
            if (!string.IsNullOrEmpty(toText) && !HudPoint.TryParse(toText, out to, out hudError))
                return ArgError(hudError);
            span = ChunkSpan.Between(from, to);
        }

        DataPaths paths = ResolveDataPaths(f);
        var service = new BackupService(paths);
        BackupPlan plan = service.BuildPlan(world, scope, span);
        if (!plan.Ok)
            return Fail(json, "backup/create", world, 1, plan.Errors, plan.Warnings);

        bool write = yes && !dryRun;
        BackupInfo? info = null;
        if (write)
        {
            string opId = "manual-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            info = service.CreateBackup(plan, opId, "manual");
        }

        sw.Stop();
        string scopeName = scope == BackupScope.WholeWorld ? "world" : "chunks";
        int exitCode = 0;
        if (json)
        {
            var output = new
            {
                ok = true,
                command = "backup/create",
                exitCode,
                world,
                scope = scopeName,
                plan = new
                {
                    files = plan.Files,
                    chunkCount = plan.ChunkCount,
                    chestCount = plan.ChestCount,
                    bytes = plan.Bytes
                },
                result = new
                {
                    written = info?.FileCount ?? 0,
                    skipped = 0,
                    failed = 0,
                    cancelled = 0
                },
                errors = Array.Empty<string>(),
                warnings = plan.Warnings,
                backupPath = info?.BackupPath,
                operationId = info?.OpId,
                durationMs = sw.ElapsedMilliseconds
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Объём: " + scopeName + "; файлов: " + plan.Files.Count
                              + "; чанков: " + plan.ChunkCount + "; сундуков: " + plan.ChestCount
                              + "; байт: " + plan.Bytes.ToString(CultureInfo.InvariantCulture));
            foreach (string warning in plan.Warnings)
                Console.WriteLine("warning: " + warning);
            if (write)
                Console.WriteLine("Бэкап: " + info!.BackupPath + " (" + info.FileCount + " файлов)");
            else
                Console.WriteLine(dryRun ? "dry-run: записей нет." : "Без --yes: только план, записей нет.");
        }

        return exitCode;
    }

    static int RunBackupList(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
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

    // ---------------------------------------------------------------- chest

    static int RunChest(string[] args)
    {
        if (args.Length == 0)
            return ArgError("Использование: chest <list|show|create|set|add|remove|verify> ...");
        string sub = args[0];
        string[] rest = args[1..];
        return sub switch
        {
            "list" => RunChestList(rest),
            "show" => RunChestShow(rest),
            "create" => RunChestMutate("chest/create", ChestEditKind.Create, rest),
            "set" => RunChestMutate("chest/set", ChestEditKind.Set, rest),
            "add" => RunChestMutate("chest/add", ChestEditKind.Add, rest),
            "remove" => RunChestMutate("chest/remove", ChestEditKind.Remove, rest),
            "verify" => RunChestVerify(rest),
            _ => ArgError("Неизвестная подкоманда chest: " + sub)
        };
    }

    static int RunChestList(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;
        bool json = f.Has("--json");
        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world)) return Fail(json, "chest/list", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan? filter = null;
        string? fromText = f.Single("--from");
        if (!string.IsNullOrEmpty(fromText))
        {
            if (!HudPoint.TryParse(fromText, out HudPoint from, out string err)) return ArgError(err);
            HudPoint to = from;
            string? toText = f.Single("--to");
            if (!string.IsNullOrEmpty(toText) && !HudPoint.TryParse(toText, out to, out err)) return ArgError(err);
            filter = ChunkSpan.Between(from, to);
        }

        List<ChestInfo> chests = ChestService.ListChests(world, filter);
        if (json)
        {
            var output = new
            {
                ok = true,
                command = "chest/list",
                exitCode = 0,
                world,
                count = chests.Count,
                chests = chests.Select(c => new
                {
                    file = c.FilePath, x = c.GlobalX, y = c.GlobalY, z = c.GlobalZ,
                    itemCount = c.ItemCount, valid = c.Valid
                }).ToList()
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Сундуков: " + chests.Count);
            foreach (ChestInfo c in chests)
                Console.WriteLine(c.FilePath + ": " + c.GlobalX + "," + c.GlobalY + "," + c.GlobalZ
                                  + ", предметов " + c.ItemCount + ", valid " + c.Valid);
        }

        return 0;
    }

    static int RunChestShow(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;
        bool json = f.Has("--json");
        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world)) return Fail(json, "chest/show", world, 2, new[] { "Папка мира не найдена: " + world });
        if (!TryChestPoint(f, out HudPoint point, out string? coordError)) return ArgError(coordError ?? "Нужны координаты HUD.");

        ChestDetail detail = ChestService.ShowChest(world, point);
        int exitCode = detail.Valid ? 0 : 1;
        if (json)
        {
            var output = new
            {
                ok = detail.Valid,
                command = "chest/show",
                exitCode,
                world,
                file = detail.FilePath,
                x = detail.GlobalX, y = detail.GlobalY, z = detail.GlobalZ,
                valid = detail.Valid,
                items = detail.Items.Select(i => new { name = i.Name, data = i.Data, count = i.Count }).ToList(),
                warnings = detail.Warnings,
                error = detail.Error
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Сундук: " + detail.FilePath + ", valid " + detail.Valid);
            Console.WriteLine("Предметов: " + detail.Items.Count);
            for (int i = 0; i < detail.Items.Count; i++)
                Console.WriteLine("  " + i + ": " + detail.Items[i].Name + ", data " + detail.Items[i].Data
                                  + ", count " + detail.Items[i].Count);
            foreach (string warning in detail.Warnings)
                Console.WriteLine("warning: " + warning);
            if (!string.IsNullOrEmpty(detail.Error))
                Console.WriteLine("error: " + detail.Error);
        }

        return exitCode;
    }

    static bool TryChestPoint(Flags f, out HudPoint point, out string? error)
    {
        point = default;
        error = null;
        string? at = f.Single("--at");
        if (!string.IsNullOrEmpty(at))
            return HudPoint.TryParse(at, out point, out error);

        if (!TryIntFlag(f, "--x", 0, out int x, out error) || string.IsNullOrEmpty(f.Single("--x")))
        {
            error ??= "Нужен --x (координата HUD X).";
            return false;
        }
        if (!TryIntFlag(f, "--y", 0, out int y, out error) || string.IsNullOrEmpty(f.Single("--y")))
        {
            error ??= "Нужен --y (координата HUD Y).";
            return false;
        }
        if (!TryIntFlag(f, "--z", 0, out int z, out error) || string.IsNullOrEmpty(f.Single("--z")))
        {
            error ??= "Нужен --z (координата HUD Z).";
            return false;
        }

        point = new HudPoint(x, y, z);
        return true;
    }

    static int RunChestMutate(string command, ChestEditKind kind, string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;
        bool json = f.Has("--json");
        bool dryRun = f.Has("--dry-run");
        bool yes = f.Has("--yes");
        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world)) return Fail(json, command, world, 2, new[] { "Папка мира не найдена: " + world });
        if (!TryChestPoint(f, out HudPoint point, out string? coordError)) return ArgError(coordError ?? "Нужны координаты HUD.");

        int slot = 0;
        if (kind is ChestEditKind.Set or ChestEditKind.Remove)
        {
            if (!TryIntFlag(f, "--slot", 0, out slot, out string? slotError))
                return ArgError(slotError ?? "--slot должно быть целым числом.");
            if (slot < 0) return ArgError("--slot должен быть неотрицательным (индекс с нуля).");
        }

        ChestItem? item = null;
        if (kind != ChestEditKind.Remove)
        {
            string? name = f.Single("--name");
            if (kind != ChestEditKind.Create && string.IsNullOrEmpty(name))
                return ArgError("Нужен --name <text>.");
            if (!string.IsNullOrEmpty(name))
            {
                byte data = 0;
                string? dataText = f.Single("--data");
                if (!string.IsNullOrEmpty(dataText)
                    && !byte.TryParse(dataText, NumberStyles.Integer, CultureInfo.InvariantCulture, out data))
                    return ArgError("--data должно быть 0..255.");
                uint count = 1;
                string? countText = f.Single("--count");
                if (!string.IsNullOrEmpty(countText)
                    && !uint.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                    return ArgError("--count должно быть 0..4294967295.");
                item = new ChestItem(name, data, count);
            }
        }

        ChestEditPlan plan = ChestService.BuildEdit(world, point, kind, slot, item);
        if (!plan.Ok)
            return Fail(json, command, world, 1, new[] { plan.Error ?? "Ошибка плана сундука." }, plan.Warnings);

        bool write = yes && !dryRun;
        ChestEditResult edit = ChestService.RunEdit(plan, ResolveDataPaths(f), new OperationOptions
        {
            DryRun = !write,
            CancellationToken = Shutdown.Token,
            Progress = json || !write ? null : new ConsoleProgress()
        });
        OperationResult result = edit.Operation!;
        sw.Stop();
        int exitCode = ExitCodeFor(result);

        if (json)
        {
            OperationPlan preview = plan.Operation!;
            var output = new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command,
                exitCode,
                world,
                point = new { x = point.ScreenX, y = point.ScreenY, z = point.ScreenZ },
                file = plan.FilePath,
                rawCopy = plan.RawCopy,
                plan = new
                {
                    create = preview.Create,
                    overwrite = preview.Overwrite,
                    delete = preview.Delete,
                    skip = preview.Skip
                },
                result = new
                {
                    written = result.Written,
                    skipped = preview.Skip.Count,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    notWritten = result.NotWritten
                },
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToArray(),
                warnings = edit.Warnings,
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = result.OpId,
                durationMs = sw.ElapsedMilliseconds
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            OperationPlan preview = plan.Operation!;
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Сундук: " + plan.FilePath + ", координаты HUD " + point.ScreenX + "," + point.ScreenY + "," + point.ScreenZ);
            Console.WriteLine("  создать: " + preview.Create.Count + ", заменить: " + preview.Overwrite.Count
                              + ", пропустить: " + preview.Skip.Count);
            foreach (string warning in edit.Warnings)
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

    // ---------------------------------------------------------------- sign

    static int RunSign(string[] args)
    {
        if (args.Length == 0)
            return ArgError("Использование: sign <list|verify|add|set|remove> ...");
        string sub = args[0];
        string[] rest = args[1..];
        return sub switch
        {
            "list" => RunSignList(rest),
            "verify" => RunSignVerify(rest),
            "add" => RunSignAdd(rest),
            "set" => RunSignSet(rest),
            "remove" => RunSignRemove(rest),
            _ => ArgError("Неизвестная подкоманда sign: " + sub)
        };
    }

    static int RunSignList(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;
        bool json = f.Has("--json");
        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world)) return Fail(json, "sign/list", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan? filter = null;
        string? fromText = f.Single("--from");
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(fromText))
        {
            if (!HudPoint.TryParse(fromText, out HudPoint from, out string err)) return ArgError(err);
            HudPoint to = from;
            if (!string.IsNullOrEmpty(toText) && !HudPoint.TryParse(toText, out to, out err)) return ArgError(err);
            filter = ChunkSpan.Between(from, to);
        }

        List<SignInfo> signs = SignService.ListSigns(world, filter);
        if (json)
        {
            var output = new
            {
                ok = true,
                command = "sign/list",
                exitCode = 0,
                world,
                count = signs.Count,
                signs = signs.Select(s => new { x = s.WorldX, y = s.WorldY, z = s.WorldZ, text = s.Text }).ToList()
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Табличек: " + signs.Count);
            foreach (SignInfo s in signs)
                Console.WriteLine(s.WorldX + "," + s.WorldY + "," + s.WorldZ + ": " + s.Text);
        }
        return 0;
    }

    static bool TrySignCoord(Flags f, out int x, out int y, out int z, out string? error)
    {
        x = y = z = 0; error = null;
        if (!TryIntFlag(f, "--x", 0, out x, out error) || string.IsNullOrEmpty(f.Single("--x"))) { error ??= "Нужен --x."; return false; }
        if (!TryIntFlag(f, "--y", 0, out y, out error) || string.IsNullOrEmpty(f.Single("--y"))) { error ??= "Нужен --y."; return false; }
        if (!TryIntFlag(f, "--z", 0, out z, out error) || string.IsNullOrEmpty(f.Single("--z"))) { error ??= "Нужен --z."; return false; }
        return true;
    }

    static int RunSignAdd(string[] args) => RunSignMutate("sign/add", args, (signs, x, y, z, text) =>
    {
        if (signs.Any(s => s.X == x && s.Y == y && s.Z == z))
            return (false, "Табличка уже существует: " + x + "," + y + "," + z);
        signs.Add(new SignEntry(x, y, z, text ?? ""));
        return (true, null);
    }, requireText: true);

    static int RunSignSet(string[] args) => RunSignMutate("sign/set", args, (signs, x, y, z, text) =>
    {
        int idx = signs.FindIndex(s => s.X == x && s.Y == y && s.Z == z);
        if (idx < 0)
            return (false, "Табличка не найдена: " + x + "," + y + "," + z);
        signs[idx] = new SignEntry(x, y, z, text ?? "");
        return (true, null);
    }, requireText: true);

    static int RunSignRemove(string[] args) => RunSignMutate("sign/remove", args, (signs, x, y, z, _) =>
    {
        int removed = signs.RemoveAll(s => s.X == x && s.Y == y && s.Z == z);
        if (removed == 0)
            return (false, "Табличка не найдена: " + x + "," + y + "," + z);
        return (true, null);
    }, requireText: false);

    static int RunSignMutate(string command, string[] args,
        Func<List<SignEntry>, int, int, int, string?, (bool ok, string? error)> mutate, bool requireText)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;
        bool json = f.Has("--json");
        bool dryRun = f.Has("--dry-run");
        bool yes = f.Has("--yes");
        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world)) return Fail(json, command, world, 2, new[] { "Папка мира не найдена: " + world });
        if (!TrySignCoord(f, out int x, out int y, out int z, out string? coordError)) return ArgError(coordError ?? "Нужны --x --y --z.");
        string? text = f.Single("--text");
        if (requireText && text == null) return ArgError("Нужен --text <text>.");

        SignEditKind kind = command switch
        {
            "sign/add" => SignEditKind.Add,
            "sign/set" => SignEditKind.SetText,
            "sign/remove" => SignEditKind.Remove,
            _ => SignEditKind.SetText
        };

        SignEditPlan plan = kind switch
        {
            SignEditKind.Add => SignService.BuildAdd(world, x, y, z, text ?? ""),
            SignEditKind.SetText => SignService.BuildSetText(world, x, y, z, text ?? ""),
            SignEditKind.Remove => SignService.BuildRemove(world, x, y, z),
            _ => SignService.BuildSetText(world, x, y, z, text ?? "")
        };

        if (!plan.Ok)
        {
            var errs = new[] { plan.Error ?? "Ошибка изменения Sign." };
            if (json)
            {
                var errOut = new
                {
                    ok = false, command, exitCode = 1, world,
                    rawCopy = plan.RawCopy,
                    firstDiff = plan.FirstDiff == null ? null : new { offset = plan.FirstDiff.Offset, expected = plan.FirstDiff.Expected, actual = plan.FirstDiff.Actual, windowHex = plan.FirstDiff.WindowHex },
                    errors = errs.Select(e => new { file = "Sign", message = e }).ToArray(),
                    warnings = plan.Warnings
                };
                Console.WriteLine(JsonSerializer.Serialize(errOut, JsonOptions));
                return 1;
            }
            foreach (string e in errs) Console.WriteLine("error: " + e);
            return 1;
        }

        bool write = yes && !dryRun;
        SignEditResult result = SignService.RunEdit(plan, ResolveDataPaths(f), new OperationOptions { DryRun = !write, CancellationToken = Shutdown.Token });
        sw.Stop();
        int exitCode = ExitCodeFor(result.Operation ?? new OperationResult(result.OperationId, result.Status, result.BackupPath, new List<string>(), new List<string>(result.Warnings)));
        if (json)
        {
            var output = new
            {
                ok = result.Ok,
                command,
                exitCode,
                world,
                dryRun = !write,
                rawCopy = result.RawCopy,
                entries = result.Ok ? SignService.ListSigns(world).Count : 0,
                warnings = result.Warnings,
                errors = string.IsNullOrEmpty(result.Error) ? Array.Empty<object>() : new object[] { new { file = "Sign", message = result.Error } },
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = string.IsNullOrEmpty(result.OperationId) ? null : result.OperationId,
                firstDiff = result.FirstDiff == null ? null : new { offset = result.FirstDiff.Offset, expected = result.FirstDiff.Expected, actual = result.FirstDiff.Actual, windowHex = result.FirstDiff.WindowHex },
                durationMs = sw.ElapsedMilliseconds
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            foreach (string w in result.Warnings) Console.WriteLine("warning: " + w);
            if (!string.IsNullOrEmpty(result.Error)) Console.WriteLine("error: " + result.Error);
            Console.WriteLine(write ? "OK: " + command : (dryRun ? "dry-run: записей нет." : "Без --yes: только план, записей нет."));
            if (!string.IsNullOrEmpty(result.BackupPath)) Console.WriteLine("Бэкап: " + result.BackupPath);
        }
        return exitCode;
    }

    static int RunSignVerify(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;
        bool json = f.Has("--json");
        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world)) return Fail(json, "sign/verify", world, 2, new[] { "Папка мира не найдена: " + world });

        SignReadResult read = SignService.Verify(world);
        bool ok = read.CanRewrite;
        int exitCode = ok ? 0 : 1;
        object? firstDiff = read.FirstDiff == null ? null : new
        {
            offset = read.FirstDiff.Offset,
            expected = read.FirstDiff.Expected,
            actual = read.FirstDiff.Actual,
            windowHex = read.FirstDiff.WindowHex
        };
        if (json)
        {
            var output = new
            {
                ok,
                command = "sign/verify",
                exitCode,
                world,
                entries = read.Signs.Count,
                canRewrite = read.CanRewrite,
                firstDiff,
                error = read.Error
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Sign: entries " + read.Signs.Count + ", canRewrite " + read.CanRewrite);
            if (read.FirstDiff != null)
                Console.WriteLine("firstDiff: offset=" + read.FirstDiff.Offset + " expected=" + read.FirstDiff.Expected + " actual=" + read.FirstDiff.Actual + " windowHex=" + read.FirstDiff.WindowHex);
            if (!string.IsNullOrEmpty(read.Error)) Console.WriteLine("error: " + read.Error);
        }
        return exitCode;
    }

    static int RunChestVerify(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;
        bool json = f.Has("--json");
        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world)) return Fail(json, "chest/verify", world, 2, new[] { "Папка мира не найдена: " + world });

        var failed = new List<object>();
        int files = 0;
        foreach (string dir in Directory.Exists(world) ? Directory.EnumerateDirectories(world) : Array.Empty<string>())
        {
            foreach (string full in Directory.EnumerateFiles(dir, "*.chest", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(full);
                if (!ChestFile.TryParseChestName(name, out _, out _, out _)) continue;
                files++;
                ChestReadResult read = ChestFile.ReadFile(full);
                if (read.CanRewrite) continue;
                failed.Add(new
                {
                    file = Path.GetFileName(Path.GetDirectoryName(full)) + "/" + name,
                    reason = read.Error ?? "round-trip не сошёлся",
                    offset = read.FirstDiff?.Offset ?? -1,
                    windowHex = read.FirstDiff?.WindowHex ?? ""
                });
            }
        }

        bool ok = failed.Count == 0;
        int exitCode = ok ? 0 : 1;
        if (json)
        {
            var output = new { ok, command = "chest/verify", exitCode, world, files, failed };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Chest files: " + files + ", failed " + failed.Count);
        }
        return exitCode;
    }

    // ---------------------------------------------------------------- world meta

    static int RunWorld(string[] args)
    {
        if (args.Length == 0)
            return ArgError("Использование: world <meta> ...");
        string sub = args[0];
        if (!string.Equals(sub, "meta", StringComparison.OrdinalIgnoreCase))
            return ArgError("Неизвестная подкоманда world: " + sub);
        string[] rest = args[1..];
        if (rest.Length == 0)
            return ArgError("Использование: world meta <show|set> ...");

        string action = rest[0];
        return action switch
        {
            "show" => RunWorldMetaShow(rest[1..]),
            "set" => RunWorldMetaSet(rest[1..]),
            _ => ArgError("Неизвестная подкоманда world meta: " + action)
        };
    }

    static int RunWorldMetaShow(string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;

        string? worldArg = f.Single("--world");
        if (string.IsNullOrWhiteSpace(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world))
            return Fail(f.Has("--json"), "world/meta/show", world, 2, new[] { "Папка мира не найдена: " + world });

        WorldMetaReadResult read = WorldMetaReader.Read(world);
        WorldMetaInfo meta = read.Info;
        sw.Stop();

        if (f.Has("--json"))
        {
            var output = new
            {
                schemaVersion = 1,
                ok = true,
                command = "world/meta/show",
                exitCode = 0,
                world,
                meta = new
                {
                    version = meta.Version,
                    mode = meta.Mode,
                    seed = meta.Seed,
                    time = meta.Time,
                    spawnWorldX = meta.SpawnWorldX,
                    spawnWorldY = meta.SpawnWorldY,
                    spawnWorldZ = meta.SpawnWorldZ,
                    beds = meta.Beds,
                    plants = meta.Plants,
                    warnings = meta.Warnings,
                    invalidFields = meta.InvalidFields
                },
                files = read.Files.Select(item => new
                {
                    field = item.Field,
                    path = item.Path,
                    size = item.Size,
                    exists = item.Exists,
                    valid = item.Valid,
                    invalidSize = item.InvalidSize,
                    value = item.Value,
                    error = item.Error
                }).ToList(),
                durationMs = sw.ElapsedMilliseconds
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("version: " + meta.Version);
            Console.WriteLine("mode: " + meta.Mode);
            Console.WriteLine("seed: " + meta.Seed);
            Console.WriteLine("time: " + meta.Time.ToString("R", CultureInfo.InvariantCulture));
            Console.WriteLine("last.pos (мир XYZ): " + meta.SpawnWorldX + ", " + meta.SpawnWorldY + ", " + meta.SpawnWorldZ);
            Console.WriteLine("beds: " + meta.Beds.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine("Plants: " + meta.Plants.ToString(CultureInfo.InvariantCulture));
            foreach (WorldMetaFileState item in read.Files)
                Console.WriteLine("  " + item.Field + ": " + item.Size.ToString(CultureInfo.InvariantCulture)
                                  + " байт, valid " + item.Valid);
            foreach (string warning in meta.Warnings)
                Console.WriteLine("warning: " + warning);
            foreach (string invalid in meta.InvalidFields)
                Console.WriteLine("invalid: " + invalid);
        }

        return 0;
    }

    static bool TryWorldMetaEdit(Flags f, out WorldMetaEdit edit, out string? error)
    {
        edit = new WorldMetaEdit();
        error = null;

        string? mode = f.Single("--mode");
        if (mode != null)
        {
            if (!WorldMetaReader.IsValidMode(mode))
            {
                error = "--mode: только Story | Survival | Hardcore | Exploring.";
                return false;
            }
            edit = edit with { Mode = mode };
        }

        string? seed = f.Single("--seed");
        if (seed != null)
            edit = edit with { Seed = seed };

        string? spawnX = f.Single("--spawn-x");
        string? spawnY = f.Single("--spawn-y");
        string? spawnZ = f.Single("--spawn-z");
        if (spawnX != null || spawnY != null || spawnZ != null)
        {
            if (!TryIntFlag(f, "--spawn-x", 0, out int x, out error)
                || !TryIntFlag(f, "--spawn-y", 0, out int y, out error)
                || !TryIntFlag(f, "--spawn-z", 0, out int z, out error))
            {
                error ??= "--spawn-x/y/z должны быть целыми числами.";
                return false;
            }
            if (spawnX == null || spawnY == null || spawnZ == null)
            {
                error = "Нужны все три координаты --spawn-x --spawn-y --spawn-z в порядке HUD (X, Z, Y): второе — глубина Z, третье — высота Y.";
                return false;
            }
            edit = edit with { SpawnHud = new HudPoint(x, y, z) };
        }

        if (f.Has("--force-unknown-meta"))
            edit = edit with { ForceUnknownMeta = true };

        return true;
    }

    static int RunWorldMetaSet(string[] args)
    {
        var sw = Stopwatch.StartNew();
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null) return ArgError(parseError);
        Flags f = flags!;

        bool json = f.Has("--json");
        bool dryRun = f.Has("--dry-run");
        bool yes = f.Has("--yes");

        string? worldArg = f.Single("--world");
        if (string.IsNullOrWhiteSpace(worldArg)) return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);
        if (!Directory.Exists(world))
            return Fail(json, "world/meta/set", world, 2, new[] { "Папка мира не найдена: " + world });

        if (!TryWorldMetaEdit(f, out WorldMetaEdit edit, out string? editError))
            return ArgError(editError ?? "Неверные параметры мета-файлов.");

        var service = new WorldMetaService(ResolveDataPaths(f));
        OperationPlan plan = service.PlanMetaEdit(world, edit);
        if (plan.Errors.Count > 0)
            return Fail(json, "world/meta/set", world, 1, plan.Errors, plan.Warnings);

        bool write = yes && !dryRun;
        OperationResult result = service.ApplyMetaEdit(world, edit, Shutdown.Token,
            json || !write ? null : new ConsoleProgress(), dryRun: !write);
        if (!json && write)
            Console.Error.WriteLine();
        sw.Stop();

        int exitCode = ExitCodeFor(result);
        if (json)
        {
            WorldMetaInfo after = service.ReadMeta(world);
            var output = new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command = "world/meta/set",
                exitCode,
                world,
                plan = plan.ToDto(),
                result = new
                {
                    written = result.Written,
                    skipped = plan.Skip.Count,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    notWritten = result.NotWritten
                },
                metaAfter = new
                {
                    version = after.Version,
                    mode = after.Mode,
                    seed = after.Seed,
                    time = after.Time,
                    spawnWorldX = after.SpawnWorldX,
                    spawnWorldY = after.SpawnWorldY,
                    spawnWorldZ = after.SpawnWorldZ,
                    beds = after.Beds,
                    plants = after.Plants,
                    invalidFields = after.InvalidFields
                },
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = result.Warnings,
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = result.OpId,
                durationMs = sw.ElapsedMilliseconds,
                status = result.Status
            };
            Console.WriteLine(JsonSerializer.Serialize(output, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine(plan.Description);
            foreach (string error in result.Errors)
                Console.WriteLine("error: " + error);
            foreach (string warning in result.Warnings)
                Console.WriteLine("warning: " + warning);
            if (write)
            {
                Console.WriteLine("Записано: " + result.Written + ", ошибок: " + result.Failed
                                  + ", отменено: " + result.Cancelled + ", статус: " + result.Status);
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

    // ---------------------------------------------------------------- config / recent

    static readonly string[] ConfigKeys =
    {
        "recentWorlds", "lastWorld", "backupRoot", "backupLimitPerWorld", "defaultLighting",
        "defaultChunkConflict", "defaultChestConflict", "bufferChunks", "killLayerEnabled",
        "lastBlockId", "lastData", "language"
    };

    static string? ResolveConfigKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;
        string normalized = key.Trim().ToLowerInvariant();
        normalized = normalized switch
        {
            "recent-worlds" => "recentworlds",
            "world" => "lastworld",
            "backup-root" => "backuproot",
            "backup-limit" => "backuplimitperworld",
            "lighting" => "defaultlighting",
            "chunk-conflict" => "defaultchunkconflict",
            "chest-conflict" => "defaultchestconflict",
            "buffer" => "bufferchunks",
            "kill-layer" => "killlayerenabled",
            "block" => "lastblockid",
            "data" => "lastdata",
            "lang" => "language",
            _ => normalized
        };
        return Array.Find(ConfigKeys, k => string.Equals(k, normalized, StringComparison.OrdinalIgnoreCase));
    }

    static string ConfigText(Settings settings, string key)
    {
        if (string.Equals(key, "recentWorlds", StringComparison.Ordinal))
            return JsonSerializer.Serialize(settings.RecentWorlds, JsonOptions);
        if (string.Equals(key, "lastWorld", StringComparison.Ordinal))
            return settings.LastWorld ?? "";
        if (string.Equals(key, "backupRoot", StringComparison.Ordinal))
            return settings.BackupRoot ?? "";
        if (string.Equals(key, "backupLimitPerWorld", StringComparison.Ordinal))
            return settings.BackupLimitPerWorld.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(key, "defaultLighting", StringComparison.Ordinal))
            return settings.DefaultLighting;
        if (string.Equals(key, "defaultChunkConflict", StringComparison.Ordinal))
            return settings.DefaultChunkConflict;
        if (string.Equals(key, "defaultChestConflict", StringComparison.Ordinal))
            return settings.DefaultChestConflict;
        if (string.Equals(key, "bufferChunks", StringComparison.Ordinal))
            return settings.BufferChunks.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(key, "killLayerEnabled", StringComparison.Ordinal))
            return settings.KillLayerEnabled ? "true" : "false";
        if (string.Equals(key, "lastBlockId", StringComparison.Ordinal))
            return settings.LastBlockId?.ToString(CultureInfo.InvariantCulture) ?? "";
        if (string.Equals(key, "lastData", StringComparison.Ordinal))
            return settings.LastData?.ToString(CultureInfo.InvariantCulture) ?? "";
        return settings.Language;
    }

    static bool TryApplyConfig(Settings source, string key, string raw, out Settings updated, out string? error)
    {
        updated = source;
        error = null;
        if (string.Equals(key, "recentWorlds", StringComparison.Ordinal))
        {
            error = "Список недавних миров меняется командами recent add/remove.";
            return false;
        }

        switch (key)
        {
            case "lastWorld":
                updated = source with { LastWorld = NullOrTrim(raw) };
                return true;
            case "backupRoot":
                updated = source with { BackupRoot = NullOrTrim(raw) };
                return true;
            case "backupLimitPerWorld":
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int limit) || limit < 0)
                {
                    error = "--value должно быть неотрицательным целым числом.";
                    return false;
                }
                updated = source with { BackupLimitPerWorld = limit };
                return true;
            case "defaultLighting":
                updated = source with { DefaultLighting = raw.Trim() };
                return true;
            case "defaultChunkConflict":
                if (!BsBuildConflictOptions.IsStoredPolicy(raw))
                {
                    error = "--value: только replace, skip или ask.";
                    return false;
                }
                updated = source with { DefaultChunkConflict = raw.Trim() };
                return true;
            case "defaultChestConflict":
                if (!BsBuildConflictOptions.IsStoredPolicy(raw))
                {
                    error = "--value: только skip, replace или ask.";
                    return false;
                }
                updated = source with { DefaultChestConflict = raw.Trim() };
                return true;
            case "bufferChunks":
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int buffer) || buffer < 0)
                {
                    error = "--value должно быть неотрицательным целым числом.";
                    return false;
                }
                updated = source with { BufferChunks = buffer };
                return true;
            case "killLayerEnabled":
                if (!bool.TryParse(raw, out bool enabled))
                {
                    error = "--value должно быть true или false.";
                    return false;
                }
                updated = source with { KillLayerEnabled = enabled };
                return true;
            case "lastBlockId":
                if (string.IsNullOrWhiteSpace(raw))
                {
                    updated = source with { LastBlockId = null };
                    return true;
                }
                if (!ushort.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id))
                {
                    error = "--value должно быть id блока (0..65535).";
                    return false;
                }
                updated = source with { LastBlockId = id };
                return true;
            case "lastData":
                if (string.IsNullOrWhiteSpace(raw))
                {
                    updated = source with { LastData = null };
                    return true;
                }
                if (!byte.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte data))
                {
                    error = "--value должно быть 0..255.";
                    return false;
                }
                updated = source with { LastData = data };
                return true;
            case "language":
                updated = source with { Language = raw.Trim() };
                return true;
            default:
                error = "Неизвестный ключ настройки: " + key;
                return false;
        }
    }

    static string? NullOrTrim(string value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    static int RunConfig(string[] args)
    {
        if (args.Length == 0)
            return ArgError("Использование: config <get|set|list> ...");
        string sub = args[0].ToLowerInvariant();
        var flags = ParseFlags(args[1..], out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;
        bool json = f.Has("--json");

        string? rawKey = f.Single("--key");
        string? key = ResolveConfigKey(rawKey);
        var settingsService = new SettingsService();
        Settings settings = settingsService.GetCurrent();

        if ((sub is "get" or "set") && key == null)
            return ArgError("Нужен --key <name>.");

        if (sub == "get")
        {
            string value = ConfigText(settings, key!);
            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    ok = true,
                    command = "config/get",
                    exitCode = 0,
                    key,
                    value
                }, JsonOptions));
            }
            else
            {
                Console.WriteLine(key + " = " + value);
            }
            return 0;
        }

        if (sub == "set")
        {
            string? rawValue = f.Single("--value");
            if (rawValue == null)
                return ArgError("Нужен --value <text>.");
            if (!TryApplyConfig(settings, key!, rawValue, out _, out string? error))
                return ArgError(error ?? "Неверное значение настройки.");

            settingsService.Update(current =>
                TryApplyConfig(current, key!, rawValue, out Settings next, out _) ? next : current);
            string applied = ConfigText(settingsService.GetCurrent(), key!);
            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    ok = true,
                    command = "config/set",
                    exitCode = 0,
                    key,
                    value = applied
                }, JsonOptions));
            }
            else
            {
                Console.WriteLine(key + " = " + applied);
            }
            return 0;
        }

        if (sub == "list")
        {
            if (json)
            {
                var items = ConfigKeys.Select(k => new { key = k, value = ConfigText(settings, k) }).ToList();
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    ok = true,
                    command = "config/list",
                    exitCode = 0,
                    count = items.Count,
                    settings = items
                }, JsonOptions));
            }
            else
            {
                foreach (string k in ConfigKeys)
                    Console.WriteLine(k + " = " + ConfigText(settings, k));
            }
            return 0;
        }

        return ArgError("Неизвестная подкоманда config: " + sub);
    }

    static int RunRecent(string[] args)
    {
        if (args.Length == 0)
            return ArgError("Использование: recent <list|add|remove> ...");
        string sub = args[0].ToLowerInvariant();
        var flags = ParseFlags(args[1..], out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;
        bool json = f.Has("--json");

        string? worldArg = f.Single("--world");
        if (sub != "list" && string.IsNullOrWhiteSpace(worldArg))
            return ArgError("Нужен --world <dir>.");

        var settings = new SettingsService();
        var service = new RecentWorldsService(settings: settings);
        List<WorldInfo> list;
        if (sub == "add")
            list = service.Add(BlockResolver.CleanPath(worldArg!));
        else if (sub == "remove")
            list = service.Remove(BlockResolver.CleanPath(worldArg!));
        else if (sub == "list")
            list = service.GetRecentWorlds();
        else
            return ArgError("Неизвестная подкоманда recent: " + sub);

        if (json)
        {
            var items = list.Select(w => new
            {
                name = w.Name,
                fullPath = w.FullPath,
                lastOpenedUtc = w.LastOpenedUtc.ToString("o", CultureInfo.InvariantCulture),
                exists = w.Exists
            }).ToList();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = true,
                command = "recent/" + sub,
                exitCode = 0,
                count = list.Count,
                worlds = items
            }, JsonOptions));
        }
        else
        {
            Console.WriteLine("Недавних миров: " + list.Count);
            foreach (WorldInfo info in list)
            {
                Console.WriteLine((info.Exists ? "  " : "! ") + info.LastOpenedUtc.ToString("o", CultureInfo.InvariantCulture)
                                  + "  " + info.FullPath + "  " + info.Name);
            }
        }
        return 0;
    }

    // ---------------------------------------------------------------- cubic

    const string CubicUsage =
        "cubic check --scripts <файл|папка> [--recipe <файл>] [--json]\n" +
        "cubic run --scripts <файл|папка> --world <путь> --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"] --seed N\n" +
        "    [--recipe <файл>] [--overwrite] [--backup touched|none] [--default-light 0..15] [--threads N]\n" +
        "    [--dry-run] [--yes] [--json]";

    static int RunCubic(string[] args)
    {
        if (args.Length == 0)
            return ArgError("Нужна подкоманда: cubic check --scripts <файл|папка>.");

        string command = args[0];
        string[] rest = args[1..];
        return command switch
        {
            "check" => RunCubicCheck(rest),
            "run" => RunCubicRun(rest),
            "-h" or "--help" or "help" => PrintCubicHelp(),
            _ => ArgError("Неизвестная подкоманда cubic: " + command)
        };
    }

    static int PrintCubicHelp()
    {
        Console.WriteLine(CubicUsage);
        return 0;
    }

    static int RunCubicCheck(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");

        string? scripts = f.Single("--scripts");
        if (string.IsNullOrWhiteSpace(scripts))
            return ArgError("Нужен --scripts <файл|папка>.");
        scripts = BlockResolver.CleanPath(scripts);

        string? recipe = f.Single("--recipe");
        if (!string.IsNullOrWhiteSpace(recipe))
            recipe = BlockResolver.CleanPath(recipe);

        ScriptCompileOptions options;
        if (File.Exists(scripts))
        {
            options = new ScriptCompileOptions
            {
                ScriptRoot = Path.GetDirectoryName(Path.GetFullPath(scripts)) ?? "",
                EntryFile = scripts,
                RecipePath = recipe
            };
        }
        else
        {
            options = new ScriptCompileOptions { ScriptRoot = scripts, RecipePath = recipe };
        }

        ScriptCompileResult result = ScriptCompiler.Compile(options);
        int exitCode = result.Ok ? 0 : 1;

        if (json)
        {
            object[] diagnostics = result.Diagnostics.Select(d => (object)new
            {
                file = d.File,
                line = d.Line,
                column = d.Column,
                code = d.Code,
                severity = d.Severity == ScriptSeverity.Error ? "error" : "warning",
                message = d.Message
            }).ToArray();

            string[] layers = result.Program?.Layers.ToArray() ?? Array.Empty<string>();
            object[] generators = result.Program is { } program
                ? program.Generators.Select(g => (object)new
                {
                    qualifiedName = g.QualifiedName,
                    name = g.Name,
                    layer = g.Layer,
                    order = g.Order,
                    radius = g.Radius,
                    isolated = g.Isolated,
                    stateMode = g.StateMode,
                    parameters = g.Parameters
                }).ToArray()
                : Array.Empty<object>();

            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                ok = result.Ok,
                command = "cubic check",
                exitCode,
                scripts,
                recipe,
                diagnostics,
                layers,
                generators,
                instances = result.Program?.Instances ?? Array.Empty<ScriptInstance>(),
                recipeIsManual = result.Program?.RecipeIsManual ?? false
            }, JsonOptions));
            return exitCode;
        }

        Console.WriteLine("Скрипты: " + scripts);
        if (!string.IsNullOrWhiteSpace(recipe))
            Console.WriteLine("Рецепт: " + recipe);
        foreach (ScriptDiagnostic diagnostic in result.Diagnostics)
            Console.WriteLine(diagnostic.ToString());

        if (result.Program is { } compiled)
        {
            Console.WriteLine("Слоёв: " + compiled.Layers.Count
                              + ", экземпляров: " + compiled.Instances.Count
                              + ", генераторов: " + compiled.Generators.Count
                              + (compiled.RecipeIsManual ? " (рецепт ручной)" : ""));
            foreach (string layer in compiled.Layers)
            {
                Console.WriteLine("Слой: " + layer);
                foreach (ScriptInstance instance in compiled.Instances.Where(i => i.Layer == layer))
                {
                    string parameters = instance.Parameters.Count == 0
                        ? ""
                        : " {" + string.Join(", ", instance.Parameters.Select(
                              p => p.Key + ": " + FormatValue(p.Value))) + "}";
                    Console.WriteLine("  " + instance.Name + " = " + instance.Generator + parameters);
                }
            }
        }

        return exitCode;
    }

    static string FormatValue(object? value) => value switch
    {
        null => "ничто",
        bool flag => flag ? "истина" : "ложь",
        string text => "\"" + text + "\"",
        System.Collections.IEnumerable list and not string =>
            "[" + string.Join(", ", list.Cast<object?>().Select(FormatValue)) + "]",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };

    static int RunCubicRun(string[] args)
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

        string? scripts = f.Single("--scripts");
        if (string.IsNullOrWhiteSpace(scripts))
            return ArgError("Нужен --scripts <файл|папка>.");
        scripts = BlockResolver.CleanPath(scripts);

        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg))
            return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);

        string? fromText = f.Single("--from");
        if (string.IsNullOrEmpty(fromText))
            return ArgError("Нужен --from \"(X, Z, Y)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);
        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText) && !HudPoint.TryParse(toText, out to, out hudError))
            return ArgError(hudError);

        int seed = 0;
        string? seedError = ReadInt(f, "--seed", ref seed);
        if (seedError != null)
            return ArgError(seedError);

        int defaultLight = 1;
        string? lightText = f.Single("--default-light");
        if (!string.IsNullOrEmpty(lightText))
        {
            if (!int.TryParse(lightText, NumberStyles.Integer, CultureInfo.InvariantCulture, out defaultLight)
                || defaultLight is < 0 or > 15)
                return ArgError("--default-light должно быть 0..15.");
        }

        int threads = 0;
        string? threadsError = ReadInt(f, "--threads", ref threads);
        if (threadsError != null)
            return ArgError(threadsError);
        if (threads is < 0 || threads > GenerateOperation.MaxThreads)
            return ArgError("--threads должно быть 0 (все ядра) или 1.."
                + GenerateOperation.MaxThreads.ToString(CultureInfo.InvariantCulture) + ".");

        ScriptBackupMode backup = ScriptBackupMode.Touched;
        string? backupText = f.Single("--backup");
        if (!string.IsNullOrWhiteSpace(backupText))
        {
            switch (backupText.Trim().ToLowerInvariant())
            {
                case "touched":
                    backup = ScriptBackupMode.Touched;
                    break;
                case "none":
                    backup = ScriptBackupMode.None;
                    break;
                default:
                    return ArgError("--backup: только touched или none.");
            }
        }

        string? recipe = f.Single("--recipe");
        if (!string.IsNullOrWhiteSpace(recipe))
            recipe = BlockResolver.CleanPath(recipe);

        if (!Directory.Exists(world))
            return Fail(json, "cubic run", world, 2, new[] { "Папка мира не найдена: " + world });

        ChunkSpan span = ChunkSpan.Between(from, to);
        var options = new ScriptRunOptions
        {
            ScriptRoot = File.Exists(scripts) ? Path.GetDirectoryName(Path.GetFullPath(scripts)) ?? "" : scripts,
            EntryFile = File.Exists(scripts) ? scripts : null,
            RecipePath = recipe,
            WorldPath = world,
            Span = span,
            Seed = seed,
            OverwriteExisting = f.Has("--overwrite"),
            Backup = backup,
            DefaultLight = defaultLight,
            Threads = threads,
            CancellationToken = Shutdown.Token,
            DryRun = dryRun || !yes,
            Print = json ? null : Console.WriteLine,
            DataPaths = ResolveDataPaths(f)
        };

        OperationResult result = ScriptOperation.Run(options);
        sw.Stop();
        int exitCode = ExitCodeFor(result);

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command = "cubic run",
                exitCode,
                world,
                scripts,
                recipe,
                seed,
                span = new { from = new[] { span.OriginX, span.OriginZ, span.OriginY },
                             to = new[] { span.LastX, span.LastZ, span.LastY }, chunks = span.Count },
                result = new
                {
                    status = result.Status,
                    written = result.Written,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    deleted = result.Deleted,
                    notWritten = result.NotWritten
                },
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = result.Warnings,
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = string.IsNullOrEmpty(result.OpId) ? null : result.OpId,
                durationMs = sw.ElapsedMilliseconds
            }, JsonOptions));
        }
        else
        {
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Чанков в области: " + span.Count + ", сид: " + seed);
            foreach (string warning in result.Warnings)
                Console.WriteLine("warning: " + warning);
            Console.WriteLine("Записано: " + result.Written + ", ошибок: " + result.Failed
                              + ", отменено: " + result.Cancelled + ", статус: " + result.Status);
            foreach (string error in result.Errors)
                Console.WriteLine("error: " + error);
            if (!string.IsNullOrEmpty(result.BackupPath))
                Console.WriteLine("Бэкап: " + result.BackupPath);
            if (!string.IsNullOrEmpty(result.OpId))
                Console.WriteLine("Операция: " + result.OpId);
            if (dryRun || !yes)
                Console.WriteLine("Записей нет: добавьте --yes, чтобы выполнить прогон.");
        }

        return exitCode;
    }

    // ---------------------------------------------------------------- preset

    const string PresetUsage =
        "preset list [--root <dir>] [--json]\n" +
        "preset check --preset \"<папка>\" [--json]\n" +
        "preset run --preset \"<папка>\" --world \"<мир>\" --from \"(X, Z, Y)\" [--to \"(X, Z, Y)\"]\n" +
        "    [--seed N] [--default-light 0..15] [--overwrite] [--backup touched|none] [--threads N]\n" +
        "    [--allow-over-limit] [--rebuild] [--dry-run] [--yes] [--json]";

    static int RunPreset(string[] args)
    {
        if (args.Length == 0)
            return ArgError("Нужна подкоманда: preset list|check|run.");

        string command = args[0];
        string[] rest = args[1..];
        return command switch
        {
            "list" => RunPresetList(rest),
            "check" => RunPresetCheck(rest),
            "run" => RunPresetRun(rest),
            "-h" or "--help" or "help" => PrintPresetHelp(),
            _ => ArgError("Неизвестная подкоманда preset: " + command)
        };
    }

    static int PrintPresetHelp()
    {
        Console.WriteLine(PresetUsage);
        return 0;
    }

    static object PresetDiagnosticJson(PresetDiagnostic diagnostic) => new
    {
        code = diagnostic.Code,
        severity = diagnostic.Severity == PresetSeverity.Error ? "error" : "warning",
        message = diagnostic.Message,
        path = diagnostic.Path,
        line = diagnostic.Line,
        column = diagnostic.Column
    };

    static string PresetRuntimeName(PresetRuntime runtime)
        => runtime == PresetRuntime.Terrain ? "terrain" : "scripts";

    static int RunPresetList(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");
        string? rootArg = f.Single("--root");
        PresetCatalog catalog;
        IReadOnlyList<string> roots;
        if (!string.IsNullOrWhiteSpace(rootArg))
        {
            string root = BlockResolver.CleanPath(rootArg);
            roots = new[] { root };
            catalog = new PresetCatalog(roots);
        }
        else
        {
            PresetPaths paths = PresetPaths.FromEnvironment();
            roots = new[] { paths.BuiltInRoot, paths.UserRoot };
            catalog = new PresetCatalog(roots);
        }

        bool ok = !catalog.Entries.Any(e => e.IsBroken && e.ShadowedBy == null);
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                ok,
                command = "preset list",
                exitCode = 0,
                roots,
                count = catalog.Entries.Count,
                entries = catalog.Entries.Select(e => (object)new
                {
                    id = e.Id,
                    name = e.Name,
                    description = e.Description,
                    tags = e.Tags,
                    runtime = PresetRuntimeName(e.Runtime),
                    source = e.Source == PresetSource.User ? "user" : "builtin",
                    folder = e.FolderPath,
                    schemaVersion = e.SchemaVersion,
                    shadowedBy = e.ShadowedBy,
                    isBroken = e.IsBroken,
                    diagnostics = e.Diagnostics.Select(PresetDiagnosticJson).ToArray()
                }).ToArray(),
                diagnostics = catalog.Diagnostics.Select(PresetDiagnosticJson).ToArray()
            }, JsonOptions));
            return 0;
        }

        foreach (string root in roots)
            Console.WriteLine("Корень: " + root);
        Console.WriteLine("Пресетов: " + catalog.Entries.Count);
        foreach (PresetEntry entry in catalog.Entries)
        {
            string state = entry.ShadowedBy != null
                ? " (скрыт: " + entry.ShadowedBy + ")"
                : entry.IsBroken ? " (битый)" : "";
            Console.WriteLine("  [" + PresetRuntimeName(entry.Runtime) + "] " + entry.Id
                              + " «" + entry.Name + "» "
                              + (entry.Source == PresetSource.User ? "user" : "builtin")
                              + state + " " + entry.FolderPath);
            foreach (PresetDiagnostic diagnostic in entry.Diagnostics)
                Console.WriteLine("    " + diagnostic);
        }

        foreach (PresetDiagnostic diagnostic in catalog.Diagnostics)
            Console.WriteLine(diagnostic.ToString());
        return 0;
    }

    static int RunPresetCheck(string[] args)
    {
        var flags = ParseFlags(args, out string? parseError);
        if (parseError != null)
            return ArgError(parseError);
        if (flags == null)
            return 5;
        Flags f = flags;

        bool json = f.Has("--json");
        string? presetArg = f.Single("--preset");
        if (string.IsNullOrWhiteSpace(presetArg))
            return ArgError("Нужен --preset <папка>.");
        string folder = BlockResolver.CleanPath(presetArg);
        if (!Directory.Exists(folder))
            return Fail(json, "preset check", "", 2, new[] { "Папка пресета не найдена: " + folder });

        var service = new PresetService(PresetPaths.FromEnvironment());
        PresetLoadResult load = service.Load(folder);
        var diagnostics = new List<PresetDiagnostic>(load.Diagnostics);
        PresetCompileResult? compiled = null;
        if (load.Manifest != null && !load.ReadOnly && load.Manifest.Runtime == PresetRuntime.Scripts)
        {
            compiled = PresetCompiler.Compile(load.Manifest, folder);
            diagnostics.AddRange(compiled.Diagnostics);
        }

        bool ok = !diagnostics.Any(d => d.Severity == PresetSeverity.Error);
        int exitCode = ok ? 0 : 1;
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                ok,
                command = "preset check",
                exitCode,
                preset = folder,
                id = load.Entry.Id,
                name = load.Entry.Name,
                runtime = PresetRuntimeName(load.Manifest?.Runtime ?? load.Entry.Runtime),
                readOnly = load.ReadOnly,
                diagnostics = diagnostics.Select(PresetDiagnosticJson).ToArray(),
                layers = compiled?.Layers ?? Array.Empty<string>(),
                instances = compiled?.Instances ?? Array.Empty<ScriptInstance>()
            }, JsonOptions));
            return exitCode;
        }

        Console.WriteLine("Пресет: " + folder);
        Console.WriteLine("id: " + load.Entry.Id + ", имя: «" + load.Entry.Name + "», runtime: "
                          + PresetRuntimeName(load.Manifest?.Runtime ?? load.Entry.Runtime)
                          + (load.ReadOnly ? ", только чтение" : ""));
        foreach (PresetDiagnostic diagnostic in diagnostics)
            Console.WriteLine(diagnostic.ToString());
        if (compiled?.Program is { } program)
        {
            Console.WriteLine("Слоёв: " + program.Layers.Count + ", экземпляров: " + program.Instances.Count
                              + ", генераторов: " + program.Generators.Count
                              + (program.RecipeIsManual ? " (рецепт ручной)" : ""));
            foreach (string layer in program.Layers)
            {
                Console.WriteLine("Слой: " + layer);
                foreach (ScriptInstance instance in program.Instances.Where(i => i.Layer == layer))
                {
                    string parameters = instance.Parameters.Count == 0
                        ? ""
                        : " {" + string.Join(", ", instance.Parameters.Select(
                              p => p.Key + ": " + FormatValue(p.Value))) + "}";
                    Console.WriteLine("  " + instance.Name + " = " + instance.Generator + parameters);
                }
            }
        }

        return exitCode;
    }

    static int RunPresetRun(string[] args)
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

        string? presetArg = f.Single("--preset");
        if (string.IsNullOrWhiteSpace(presetArg))
            return ArgError("Нужен --preset <папка>.");
        string folder = BlockResolver.CleanPath(presetArg);

        string? worldArg = f.Single("--world");
        if (string.IsNullOrEmpty(worldArg))
            return ArgError("Нужен --world <dir>.");
        string world = BlockResolver.CleanPath(worldArg);

        string? fromText = f.Single("--from");
        if (string.IsNullOrEmpty(fromText))
            return ArgError("Нужен --from \"(X, Z, Y)\".");
        if (!HudPoint.TryParse(fromText, out HudPoint from, out string hudError))
            return ArgError(hudError);
        HudPoint to = from;
        string? toText = f.Single("--to");
        if (!string.IsNullOrEmpty(toText) && !HudPoint.TryParse(toText, out to, out hudError))
            return ArgError(hudError);

        if (!Directory.Exists(folder))
            return Fail(json, "preset run", world, 2, new[] { "Папка пресета не найдена: " + folder });
        if (!Directory.Exists(world))
            return Fail(json, "preset run", world, 2, new[] { "Папка мира не найдена: " + world });

        PresetLoadResult load = new PresetService(PresetPaths.FromEnvironment()).Load(folder);
        if (load.Manifest == null || load.Diagnostics.Any(d => d.Severity == PresetSeverity.Error))
        {
            return Fail(json, "preset run", world, 1,
                load.Diagnostics.Where(d => d.Severity == PresetSeverity.Error).Select(d => d.ToString()),
                load.Diagnostics.Where(d => d.Severity == PresetSeverity.Warning).Select(d => d.ToString()));
        }

        if (load.ReadOnly)
            return Fail(json, "preset run", world, 1, new[] { "Пресет только для чтения: обновите приложение." });

        PresetManifest manifest = load.Manifest;
        int? seed = null;
        string? seedText = f.Single("--seed");
        if (!string.IsNullOrWhiteSpace(seedText))
        {
            if (!int.TryParse(seedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSeed))
                return ArgError("--seed должно быть целым числом.");
            seed = parsedSeed;
        }

        int? defaultLight = null;
        string? lightText = f.Single("--default-light");
        if (!string.IsNullOrWhiteSpace(lightText))
        {
            if (!int.TryParse(lightText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLight)
                || parsedLight is < 0 or > 15)
                return ArgError("--default-light должно быть 0..15.");
            defaultLight = parsedLight;
        }

        int threads = 0;
        string? threadsError = ReadInt(f, "--threads", ref threads);
        if (threadsError != null)
            return ArgError(threadsError);
        if (threads is < 0 || threads > GenerateOperation.MaxThreads)
            return ArgError("--threads должно быть 0 (все ядра) или 1.."
                + GenerateOperation.MaxThreads.ToString(CultureInfo.InvariantCulture) + ".");

        ScriptBackupMode backup = manifest.Run.Backup == PresetBackupMode.None
            ? ScriptBackupMode.None
            : ScriptBackupMode.Touched;
        string? backupText = f.Single("--backup");
        if (!string.IsNullOrWhiteSpace(backupText))
        {
            switch (backupText.Trim().ToLowerInvariant())
            {
                case "touched":
                    backup = ScriptBackupMode.Touched;
                    break;
                case "none":
                    backup = ScriptBackupMode.None;
                    break;
                default:
                    return ArgError("--backup: только touched или none.");
            }
        }

        ChunkSpan span = ChunkSpan.Between(from, to);
        if (manifest.Runtime == PresetRuntime.Terrain
            && GenerateOperation.ExceedsSoftLimit(span) && !f.Has("--allow-over-limit"))
        {
            return Fail(json, "preset run", world, 1, new[]
            {
                "Диапазон " + span.Count + " чанков больше мягкого лимита " + ChunkSpan.MaxChunks
                + ". Уменьшите диапазон или добавьте --allow-over-limit."
            });
        }

        var options = new PresetRunOptions
        {
            PresetRoot = folder,
            Manifest = manifest,
            WorldPath = world,
            Span = span,
            Seed = seed,
            DefaultLight = defaultLight,
            Threads = threads,
            OverwriteExisting = f.Has("--overwrite") || manifest.Run.Overwrite,
            DeleteExisting = f.Has("--rebuild"),
            Backup = backup,
            CancellationToken = Shutdown.Token,
            DryRun = dryRun || !yes,
            DataPaths = ResolveDataPaths(f)
        };

        OperationResult result = PresetOperation.Run(options);
        sw.Stop();
        int exitCode = ExitCodeFor(result);
        int effectiveSeed = PresetOperation.EffectiveSeed(manifest, seed);
        int effectiveLight = PresetOperation.EffectiveLight(manifest, defaultLight);

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                ok = exitCode == 0,
                command = "preset run",
                exitCode,
                preset = folder,
                presetId = manifest.Id,
                runtime = PresetRuntimeName(manifest.Runtime),
                world,
                seed = effectiveSeed,
                defaultLight = effectiveLight,
                span = new
                {
                    from = new[] { span.OriginX, span.OriginZ, span.OriginY },
                    to = new[] { span.LastX, span.LastZ, span.LastY },
                    chunks = span.Count
                },
                result = new
                {
                    status = result.Status,
                    written = result.Written,
                    failed = result.Failed,
                    cancelled = result.Cancelled,
                    deleted = result.Deleted,
                    notWritten = result.NotWritten
                },
                errors = result.Errors.Select(e => (object)new { file = "", message = e }).ToList(),
                warnings = result.Warnings,
                backupPath = string.IsNullOrEmpty(result.BackupPath) ? null : result.BackupPath,
                operationId = string.IsNullOrEmpty(result.OpId) ? null : result.OpId,
                durationMs = sw.ElapsedMilliseconds
            }, JsonOptions));
        }
        else
        {
            Console.WriteLine("Пресет: " + folder + " («" + manifest.Id + "», " + PresetRuntimeName(manifest.Runtime) + ")");
            Console.WriteLine("Мир: " + world);
            Console.WriteLine("Чанков в области: " + span.Count + ", сид: " + effectiveSeed + ", свет: " + effectiveLight);
            foreach (string warning in result.Warnings)
                Console.WriteLine("warning: " + warning);
            Console.WriteLine("Записано: " + result.Written + ", ошибок: " + result.Failed
                              + ", отменено: " + result.Cancelled + ", статус: " + result.Status);
            foreach (string error in result.Errors)
                Console.WriteLine("error: " + error);
            if (!string.IsNullOrEmpty(result.BackupPath))
                Console.WriteLine("Бэкап: " + result.BackupPath);
            if (!string.IsNullOrEmpty(result.OpId))
                Console.WriteLine("Операция: " + result.OpId);
            if (dryRun || !yes)
                Console.WriteLine("Записей нет: добавьте --yes, чтобы выполнить прогон.");
        }

        return exitCode;
    }

    /// <summary>Headless check of the preset CLI: list, check, run plan and run --yes.</summary>
    static string PresetCliSelfTest()
    {
        using TestWorld root = TestWorld.Create("preset-cli", seed: null);
        string presets = Path.Combine(root.Root, "Presets");
        string folder = Path.Combine(presets, "p");
        string world = Path.Combine(root.Root, "world");
        string data = Path.Combine(root.Root, "data");
        Directory.CreateDirectory(Path.Combine(folder, "scripts"));
        Directory.CreateDirectory(world);
        File.WriteAllText(Path.Combine(folder, PresetJson.FileName),
            "{ \"schemaVersion\": 1, \"id\": \"p\", \"name\": \"П\", \"runtime\": \"scripts\", "
            + "\"layers\": [ { \"id\": \"l\", \"name\": \"Слой\", \"nodes\": [ { \"id\": \"n\", "
            + "\"kind\": \"script\", \"script\": \"scripts/г.cubic\", \"generator\": \"г\" } ] } ] }");
        File.WriteAllText(Path.Combine(folder, "scripts", "г.cubic"),
            "@генератор(\"г\")\nфункция г(чанк):\n    чанк.поставить(\"stone\", 0, 0, 0)\n");

        int Run(string[] args, out string output)
        {
            var writer = new StringWriter();
            TextWriter originalOut = Console.Out;
            TextWriter originalError = Console.Error;
            int code;
            try
            {
                Console.SetOut(writer);
                Console.SetError(writer);
                code = RunPreset(args);
            }
            finally
            {
                Console.SetOut(originalOut);
                Console.SetError(originalError);
            }

            output = writer.ToString();
            return code;
        }

        int code = Run(new[] { "list", "--root", presets, "--json" }, out string list);
        if (code != 0 || !list.Contains("\"count\":1", StringComparison.Ordinal))
            return "preset cli: list: " + list;

        code = Run(new[] { "check", "--preset", folder }, out string check);
        if (code != 0 || !check.Contains("Слоёв: 1", StringComparison.Ordinal))
            return "preset cli: check: " + check;

        string chunk = ChunkFiles.ChunkPath(world, 0, 0, 0);
        code = Run(new[] { "run", "--preset", folder, "--world", world, "--from", "0,0,0", "--backup-root", data },
            out string plan);
        if (code != 0 || File.Exists(chunk))
            return "preset cli: run без --yes записал чанк: " + plan;

        code = Run(new[] { "run", "--preset", folder, "--world", world, "--from", "0,0,0",
            "--backup-root", data, "--yes" }, out string run);
        if (code != 0 || !File.Exists(chunk))
            return "preset cli: run --yes не записал: " + run;

        return "ok";
    }

    static int ArgError(string message)
    {
        Console.Error.WriteLine(message);
        return 5;
    }

    static string? ReadInt(Flags flags, string name, ref int value)
    {
        string? text = flags.Single(name);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            return name + " должно быть целым числом.";
        value = parsed;
        return null;
    }

    static string? ReadDouble(Flags flags, string name, ref double value)
    {
        string? text = flags.Single(name);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            return name + " должно быть числом.";
        value = parsed;
        return null;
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

            if (token is "--yes" or "--dry-run" or "--json" or "--force-unknown-meta" or "--copy"
                or "--overwrite" or "--rebuild" or "--allow-over-limit")
            {
                flags.AddSwitch(token);
                i++;
                continue;
            }

            if (token is not ("--world" or "--from" or "--to" or "--block" or "--data" or "--light" or "--file"
                or "--backup" or "--backup-root" or "--out" or "--source-world" or "--target-world"
                or "--offset-cx" or "--offset-cy" or "--offset-cz" or "--chunk-conflict" or "--chest-conflict"
                or "--x" or "--y" or "--z" or "--text" or "--at" or "--name" or "--count" or "--slot"
                or "--mode" or "--cut-mode" or "--seed" or "--spawn-x" or "--spawn-y" or "--spawn-z"
                or "--scope" or "--key" or "--value" or "--scripts" or "--recipe"
                or "--preset" or "--root" or "--default-light" or "--threads" or "--base-height" or "--amplitude" or "--frequency" or "--fade"
                or "--flat-height" or "--water-level" or "--river-depth" or "--coal" or "--iron"
                or "--gold" or "--waterfalls" or "--sun"))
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
