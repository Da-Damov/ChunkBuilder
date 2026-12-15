# cubic script — C# API и интеграция

Черновой контракт. Реализация: `ChunkBuilder.Scripting` (net8.0, BCL).
Только BCL, без сторонних NuGet.

## 1. Раскладка проекта

```
ChunkBuilder/src/ChunkBuilder.Scripting/
  ChunkBuilder.Scripting.csproj      # ссылается на ChunkBuilder.Core
  Tokens.cs                         # токены, SourceSpan
  Lexer.cs                          # ru/en алиасы, INDENT/DEDENT
  Ast.cs                            # узлы AST
  Parser.cs                         # парсер языка и рецепта
  Diagnostics.cs                    # ScriptDiagnostic, коды ошибок
  Resolver.cs                       # модули, импорты, генераторы, экземпляры
  Values.cs                         # значения и типы
  Interpreter.cs                    # вычисление AST
  Builtins.cs                       # встроенные функции
  ScriptNoise.cs                    # FNV-1a64, xorshift64*, value noise
  ChunkWindow.cs                    # окно чанков и буферизация записей
  ChunkHost.cs                      # ICubicHost поверх окна
  Builds.cs                         # мост к BsBuildReader/BsBuildArchive
  ScriptRunner.cs                   # прогон, батчи OperationPlan, прогресс/отмена
  ScriptOperation.cs                # интеграция с OperationRunner
  Presets/PresetModel.cs            # PresetManifest, PresetLayerFile, Step
  Presets/PresetCompiler.cs         # preset.json + layer.json + shared/ → PresetProgram
  Presets/PresetRunner.cs           # линейный прогон слоёв
  Presets/PresetCatalog.cs          # каталог, черновики, миграция, пути
  Presets/PresetPreview.cs          # превью в памяти
  Presets/BsBuildPreview.cs         # предпросмотр .bsbuild по верхним блокам

ChunkBuilder/src/ChunkBuilder.Scripting.Tests/
  ...                               # BCL-only тесты, как в Core.Tests
```

CLI и UI ссылаются на `ChunkBuilder.Scripting`; `ChunkBuilder.Core` на него не ссылается.

## 2. Компиляция

```csharp
namespace ChunkBuilder.Scripting;

public enum ScriptSeverity { Error, Warning }

public sealed record ScriptDiagnostic(
    string File, int Line, int Column, string Code,
    ScriptSeverity Severity, string Message);

public sealed class ScriptCompileOptions
{
    public string LayerRoot { get; init; } = "";    // папка слоя (sandbox)
    public string? SharedRoot { get; init; }        // <preset>/shared, read-only
    public string? EntryFile { get; init; }         // отдельный скрипт (CLI)
    public string? RecipePath { get; init; }        // null → рецепт ищется в корне
    public Recipe? Recipe { get; init; }            // готовый AST (пресет/CLI)
    public IReadOnlyDictionary<string, string>? ExtraModules { get; init; }
}

public sealed class ScriptProgram
{
    public IReadOnlyList<GeneratorDescriptor> Generators { get; init; }
    public IReadOnlyList<ScriptInstance> Instances { get; init; }
    public IReadOnlyList<string> Layers { get; init; }
    public IReadOnlyDictionary<string, object?> GlobalParameters { get; init; }
    public bool RecipeIsManual { get; init; }
}

public static class ScriptCompiler
{
    public static ScriptCompileResult Compile(ScriptCompileOptions options);
}

public sealed class ScriptCompileResult
{
    public ScriptProgram? Program { get; init; }
    public IReadOnlyList<ScriptDiagnostic> Diagnostics { get; init; }
    public bool Ok => Program is not null && !Diagnostics.Any(d => d.Severity == ScriptSeverity.Error);
}

// --- Пресеты (v2, слой = папка) ---

public sealed class PresetProgram
{
    public IReadOnlyList<LayerProgram> Layers { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; }
}

public sealed class LayerProgram
{
    public string LayerId { get; init; } = "";
    public string LayerName { get; init; } = "";
    public string FolderPath { get; init; } = "";
    public ScriptProgram Script { get; init; } // один слой = LayerId
}

public static class PresetCompiler
{
    public static PresetCompileResult Compile(string presetRoot, PresetManifest manifest);
}
```

`LayerRoot` задаёт папку слоя; `SharedRoot` — общий корень. Резолвер разрешает
импорт и `постройка("...")` только внутри этих двух корней. `Recipe` строит
`PresetCompiler` из `layer.json.steps`; `Recipe` и `RecipePath` взаимоисключающие.
`ExtraModules` (путь → исходник) парсятся как обычные файлы; совпадение с реальным
файлом — ошибка.

## 3. Описатели

```csharp
public sealed class GeneratorDescriptor
{
    public string QualifiedName { get; init; } = ""; // "путь/файл::имя"
    public string Name { get; init; } = "";
    public string Layer { get; init; } = "";
    public int Order { get; init; }
    public int Radius { get; init; }
    public bool Isolated { get; init; }
    public string StateMode { get; init; } = "chunk"; // "chunk" | "run"
    public IReadOnlyList<ParameterDescriptor> Parameters { get; init; }
}

public sealed record ParameterDescriptor(string Name, string Type, object? Default);

public sealed record ScriptInstance(
    string Name,
    string Generator,
    string Layer,
    IReadOnlyDictionary<string, object?> Parameters);
```

`ParameterDescriptor.Type` — `"number" | "string" | "bool" | "list" | "dict" |
"build"` по литералу значения по умолчанию. UI строит форму по этим данным;
`build` — файловый пикер `.bsbuild`.

## 4. Прогон

```csharp
public enum ScriptBackupMode { Touched, None }

public sealed class ScriptRunOptions
{
    public string LayerRoot { get; init; } = "";
    public string? SharedRoot { get; init; }
    public string WorldPath { get; init; } = "";
    public ChunkSpan Span { get; init; }
    public int Seed { get; init; }
    public bool OverwriteExisting { get; init; }
    public ScriptBackupMode Backup { get; init; } = ScriptBackupMode.Touched;
    public int DefaultLight { get; init; } = 1;
    public int Threads { get; init; }                 // 0 = «Все»
    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
    public bool DryRun { get; init; }
}

public sealed record ScriptProgress(
    int TotalChunks, int DoneChunks,
    string CurrentLayer, string CurrentInstance);

public static class ScriptOperation
{
    public static OperationResult Run(ScriptRunOptions options);
}
```

Внутри: компиляция → резолв → `WorldLock` → журнал → потоковые батчи
`OperationPlan` → бэкап → запись через `OperationRunner` → итог `OperationResult`.

`OperationType.Script` добавляется в `ChunkBuilder.Operations.cs`. UI обязан
обработать новый тип (задача designer).

## 5. Хостовый интерфейс языка

`ChunkHost` реализует методы, вызываемые интерпретатором. Контракт уровня языка:

```csharp
public interface ICubicHost
{
    int ChunkX { get; }
    int ChunkY { get; }
    int ChunkZ { get; }
    int Size { get; } // 32

    string GetBlock(int x, int y, int z);
    void SetBlock(int x, int y, int z, string block, int? light = null);
    int GetLight(int x, int y, int z);
    void SetLight(int x, int y, int z, int level);
    int GetHeight(int x, int z);
    void Fill(string block, int y0, int y1);

    // Bulk-примитивы (свет по умолчанию как у SetBlock; вода = 0)
    void FillColumn(int x, int z, int y0, int y1, string block, int? light = null);
    void FillBox(int x0, int y0, int z0, int x1, int y1, int z1, string block, int? light = null);
    void Replace(string oldBlock, string newBlock,
        int x0 = 0, int y0 = 0, int z0 = 0,
        int x1 = 31, int y1 = 31, int z1 = 31);

    void PlaceBuild(BuildValue build, int x, int y, int z);
    void SetChest(int x, int y, int z, IReadOnlyDictionary<string, int> items);
    void SetSign(int x, int y, int z, string text);

    int Random(int from, int to);
}
```

`BuildValue` оборачивает `BsBuildArchive` из Core и отдаёт блоки/сундуки/таблички
лениво по чанкам. Разбор `.bsbuild` остаётся в `BsBuildReader`.

## 6. CLI

```
cubic check --scripts <файл|папка> [--recipe <файл>] [--json]

cubic run --scripts <файл|папка> --world <путь>
  --from "<X,Z,Y>" --to "<X,Z,Y>" --seed N
  [--recipe <файл>] [--overwrite] [--backup touched|none]
  [--default-light 0..15] [--threads 0..CPU] [--dry-run] [--yes] [--json]
```

- Флага `--allow-over-limit` нет: у scripting нет жёсткого лимита 8192.
- Без `--yes` выполняется только план (0 записей).
- `cubic check` печатает диагностику и, при успехе, слои/экземпляры.
- Числа и JSON — `CultureInfo.InvariantCulture`.
- Пресеты запускаются командами `preset list/check/run` (skill
  `generation-presets`, `preset-format.md` §16), не через `cubic run`.

## 7. UI-контракты (designer)

Раздел «Генерация» (пресеты; подробно — `generation-presets/ui-flow.md`):

- Выбор пресета в «Мире» (выпадающий список «Свой / Черновики / готовые»,
  меню «…»).
- **Мастер-деталь**: слева плоский список слоёв-папок, справа инспектор слоя и
  шагов; фиксированная высота, внутренний скролл. Без `ListBox`.
- «+ Скрипт» (в слое/shared/импорт/шаблон), «+ Постройка» (видимый `.cubic`
  размещения), «Только файл в слой», «Показать файл».
- «Общие»: `shared/scripts`, `shared/builds`, бейдж «зависит от общих»,
  «Скопировать общие в слой».
- «Что выполнится»: фактический порядок и перекрытие.
- File watcher для `.cubic`/`.bsbuild`; диалог «Перечитать/Оставить моё» для
  внешних правок JSON. Android — без watcher.
- Кнопок «Открыть в VS Code/Zed» нет.
- Порог предупреждения о чанках — `ScriptChunkWarningThreshold` (8192).
- Бэкап — всегда «Затронутые файлы»; выбор бэкапа убран.
- Прогресс и отмена; диагностика компиляции отображается, но не пересчитывается.

UI не содержит логики генерации и не дублирует Core/Scripting.

## 8. Настройки

| Ключ | По умолчанию | Смысл |
|---|---|---|
| `ScriptChunkWarningThreshold` | 8192 | Порог предупреждения UI |
| `ScriptBackupMode` | `touched` | Политика бэкапа по умолчанию |
| `ScriptDefaultLight` | 1 | Свет по умолчанию |

## 9. Приёмка API

- `dotnet build` без ошибок; `ChunkBuilder.Scripting` не ссылается на UI.
- Нет сторонних пакетов.
- Все пользовательские сообщения на русском.
- Детерминизм: два прогона с одним seed → побайтово одинаковые чанки.
- Детерминизм многопоточности: 1, 2 и 4 потока дают одинаковые байты.
- Отмена останавливает прогон; частичный результат журналируется.
- Bulk-примитивы эквивалентны поэлементной записи (тест на синтетике).
- Песочница: импорт/`постройка()` вне `LayerRoot`/`SharedRoot` — ошибка.
- `OperationPlan` содержит только существующие операции над файлами; формат
  `.chunk` не меняется.

## 10. Интеграция пресетов

Контракты пресета, каталога, компиляции и превью описаны в skill
`generation-presets`, `preset-format.md`:

```csharp
PresetManifest (v2, layers: string[]), PresetLayerFile (layer.json),
PresetLayerStep, PresetRunSettings
PresetCatalog, PresetService, PresetValidator, PresetPaths
PresetCompiler.Compile(presetRoot, manifest) → PresetProgram
ScriptCompileOptions { LayerRoot, SharedRoot, Recipe }
PresetPreview.Run(...), BsBuildPreview.Run(...) → Heightmap
PresetOperation.BuildPlan/Run, PresetRunOptions
```

- `PresetProgram` — список `LayerProgram`; каждый слой = свой `ScriptProgram`.
- `shared/` — общий read-only корень; межслойные ссылки запрещены.
- Черновики — `.draft/<id>/`, несколько одновременно; `ForkToDraft`/`PromoteDraft`.
- Многопоточность — `GenerationThreads` (`0` = «Все», иначе 1..CPU; Android ≤ 4);
  параллель по чанкам только при `радиус=0` и `состояние="чанк"`.
- `WorldGenerator`/`GenerateOperation` пресетами не вызываются; остаются для
  «Миров»/CLI.
