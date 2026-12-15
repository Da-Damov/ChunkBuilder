# Пресет генерации v2 — формат, компиляция, каталог, миграция

Документ описывает script-first формат раздела «Генерация» (редакция 2026-12-13).
Язык скриптов и модель исполнения — skill `cubic-script` (`spec.md`,
`architecture.md`); операции над файлами мира — skill `ops`; координаты и формат
`.chunk` — `AGENTS.md` и `world-files`; экран — `ui-flow.md`; этапы — `roadmap.md`.

> **Целевое состояние.** Документ описывает v2 после этапов SF1..SF6. На
> 2026-12-13 реализация в коде не начата; фактическая база — v1 (inline-слои,
> terrain-узел). Решения и порядок работ — `.opencode/plan/script-first-redesign.md`.

## 1. Назначение и границы

Пресет — **программа из слоёв**. Пресет — папка с тонким `preset.json`,
упорядоченными папками-слоями и необязательной папкой `shared/`. Каждый слой —
папка со своим `layer.json`, `.cubic`-скриптами и `.bsbuild`-постройками.

- Раздел «Генерация» исполняет `PresetProgram` (список `LayerProgram`) через
  `ScriptRunner` → `OperationPlan` → `OperationRunner`.
- Встроенного terrain-runtime в пресетах нет: рельеф описывается `.cubic`.
- `WorldGenerator` остаётся для «Миров» и CLI `generate` (цельные чанки, legacy),
  но НЕ вызывается из пресетов.
- Скрипты не читают существующие чанки; пишутся только новые/перезаписываемые.
- Не входит: вложенные слои, скрытые обёртки, гибрид «WorldGenerator + скрипты»,
  сеть, время, секреты, чтение чанков мира.

## 2. Корни пресетов и черновики

| Корень | Кто пишет | Где |
|---|---|---|
| Встроенные (`BuiltInRoot`) | только поставка | Десктоп: папка `Presets` рядом с исполняемым файлом. Android: приватный каталог, куда приложение распаковывает assets при первом запуске. |
| Пользовательские (`UserRoot`) | пользователь и редактор | `<data-root>/Presets` (`CHUNK_BUILDER_DATA` переопределяет). |
| Черновики (`DraftDir`) | только редактор | `<data-root>/.draft/<id>/` — полная папка пресета с ассетами. |

Правила:

- Источник истины репозитория: `ChunkBuilder/Presets/`.
- Один и тот же `id` в двух корнях: пользовательский побеждает; встроенный
  получает `shadowedBy` и по умолчанию скрыт в списке.
- Каталог не рекурсирует: пресет = непосредственная подпапка корня с `preset.json`.
- Служебные папки с точкой (`.trash`, `.backups`, `.draft`) не индексируются.
- `PresetCatalog` не следит за диском: `Refresh()` при входе в раздел, после
  сохранения/импорта/удаления и по кнопке «Обновить».
- Каждый черновик — отдельная папка `.draft/<id>/`; несколько одновременно.
- Legacy: одиночный `<data-root>/.draft/preset.json` мигрирует в `.draft/<id>/`
  при первом чтении.

## 3. Структура папки пресета (v2)

```
Presets/Поверхность/
  preset.json                # тонкий индекс
  layers/
    01-рельеф/
      layer.json             # паспорт слоя и шаги
      scripts/
        рельеф.cubic
    02-пещеры/
      layer.json
      scripts/пещеры.cubic
    03-постройки/
      layer.json
      scripts/разместить-деревню.cubic
      builds/деревня.bsbuild
  shared/
    scripts/утилиты.cubic
    builds/дерево.bsbuild
  schemas/
    preset.schema.json
    layer.schema.json
  icon.png
```

- Имена папок слоёв свободные; для читаемости — `NN-<id>`.
- Внутри слоя допустимы только его `scripts/` и `builds/`. Слой не читает файлы
  другого слоя; доступны своя папка и `shared/` (read-only).
- Все пути в манифестах относительные, `/`, внутри пресета. `..`, абсолютные
  пути и выход через symlink запрещены.
- Резервированные имена в пресете: `рецепт.cubic` / `recipe.cubic`,
  `_preset/` (остатки v1) — ошибка `preset-reserved-name`.

## 4. `preset.json` — тонкий индекс

Строгий JSON с послаблениями для ручного редактирования: комментарии `//` и
`/* */`, завершающие запятые, регистронезависимые имена свойств, лишние поля
сохраняются. Запись: camelCase, отступ 2, `CultureInfo.InvariantCulture`.

```json
{
  "schemaVersion": 2,
  "id": "surface-village",
  "name": "Поверхность с деревней",
  "description": "",
  "author": "",
  "tags": [],
  "icon": "icon.png",
  "seed": 12345,
  "defaultLight": 1,
  "layers": [
    "layers/01-рельеф",
    "layers/02-пещеры",
    "layers/03-постройки"
  ],
  "run": { "overwrite": true, "backup": "touched" }
}
```

| Поле | Тип | Обяз. | По умолчанию | Правила |
|---|---|---|---|---|
| `schemaVersion` | int | да | — | Сейчас `2`. Больше поддерживаемой → read-only ошибка. |
| `id` | string | да | — | `^[a-z0-9][a-z0-9._-]{0,63}$`, уникален между корнями. |
| `name` | string | да | — | 1..80. Редактируется в UI. |
| `description` | string | нет | `""` | ≤ 500. В UI не виден, сохраняется. |
| `author` | string | нет | `""` | ≤ 80. В UI не виден. |
| `tags` | string[] | нет | `[]` | ≤ 20 × ≤ 32. В UI не видны. |
| `icon` | string | нет | null | Относительный `.png` внутри пресета. |
| `seed` | int | нет | `12345` | Стартовое значение Seed в UI. |
| `defaultLight` | int | нет | `1` | 0..15. |
| `layers` | string[] | да | `[]` | **Порядок исполнения**. Относительные пути к папкам слоёв. |
| `run` | RunSettings | нет | `overwrite=true`, `backup=touched` | См. ниже. |

- Нет `runtime`, `terrain`, `nodes`, `builds`, `buildPool` — они переехали в
  `layer.json` и папки.
- `layers` задаёт только порядок; содержимое — в `layer.json`.
- Пустой `layers` валиден: запуск недоступен, пока нет включённых шагов.

### RunSettings

| Поле | Тип | По умолчанию | Правила |
|---|---|---|---|
| `overwrite` | bool | `true` | Перезапись существующих чанков. В UI — тумблер «Перезаписывать/Пропускать». |
| `backup` | string | `touched` | Всегда `touched`. `none` допустим только в старом JSON/CLI. |

## 5. `layer.json` — паспорт слоя

```json
{
  "schemaVersion": 1,
  "id": "caves",
  "name": "Пещеры",
  "enabled": true,
  "group": "Подземелье",
  "color": "#7a6cff",
  "steps": [
    {
      "id": "caves",
      "name": "Пещеры",
      "enabled": true,
      "script": "scripts/пещеры.cubic",
      "generator": "пещеры",
      "parameters": { "плотность": 0.55 }
    }
  ],
  "disabledBuilds": []
}
```

| Поле | Тип | Обяз. | По умолчанию | Правила |
|---|---|---|---|---|
| `schemaVersion` | int | да | `1` | Сейчас `1`. |
| `id` | string | да | — | Тот же шаблон; уникален внутри пресета. |
| `name` | string | да | — | 1..80. |
| `enabled` | bool | нет | `true` | Выключенный слой не компилируется. |
| `group` | string | нет | `""` | Визуальная группа (заголовок), не вложенность. |
| `color` | string | нет | null | `#rrggbb`, только для вида. |
| `steps` | Step[] | да | `[]` | **Порядок исполнения** внутри слоя. |
| `disabledBuilds` | string[] | нет | `[]` | Пути из `builds/`, отключённые в UI. Файлы не удаляются. |

### Step

| Поле | Тип | Обяз. | По умолчанию | Правила |
|---|---|---|---|---|
| `id` | string | да | — | Уникален внутри слоя. Входит в имя экземпляра и поток случайности. |
| `name` | string | нет | имя генератора | Отображаемое имя. |
| `enabled` | bool | нет | `true` | Выключенный шаг не компилируется, но остаётся в JSON. |
| `script` | string | да | — | `scripts/...` слоя или `shared/scripts/...`. |
| `generator` | string | нет | единственный в файле | Имя `@генератор`. Обязательно, если генераторов несколько. |
| `parameters` | object | нет | `{}` | Литералы; ключи сортируются ordinal при компиляции. |

- `.cubic` в `scripts/`, не указанный ни в одном `steps`, — «доступен, но не
  подключён» (UI показывает в «Доступные скрипты»).
- `radius`, `isolated`, `state` задаются декоратором `@генератор` и в
  `layer.json` не переопределяются; UI показывает их read-only.
- Удаление шага НЕ удаляет `.cubic`/`.bsbuild`; удаление файла — отдельное
  подтверждённое действие.

## 6. `shared/`

```
shared/
  scripts/утилиты.cubic
  builds/дерево.bsbuild
```

- Общие скрипты и постройки пресета. Слой импортирует `shared/scripts/...` и
  вызывает `постройка("shared/builds/...")`.
- `shared/` доступен слоям только на чтение; слои не импортируют файлы друг
  друга.
- Слой, использующий `shared/`, помечается в UI «зависит от общих». Для переноса
  есть «Скопировать общие в слой» (копирует нужные файлы внутрь слоя).
- Компилятор считает `shared/` отдельным корнем; побег из `shared/` или слоя —
  `preset-shared-path-invalid`.

## 7. `schemas/`

- `preset.schema.json` и `layer.schema.json` — JSON Schema для автодополнения во
  внешних редакторах. Копируются в пресет при создании; read-only для UI.
- В JSON можно указать `$schema`; если схемы нет, приложение работает, но
  автодополнение в редакторе может отсутствовать.
- Схемы версионируются вместе с форматом; поле `schemaVersion` в них описано.

## 8. Компиляция в PresetProgram

```
PresetCatalog.Scan()
  → PresetLoader.Load(presetRoot)
      preset.json → список папок слоёв (порядок)
      layer.json  → шаги слоя
  → PresetCompiler.Compile(presetRoot, manifest)
      для каждого слоя в порядке manifest.layers:
        ScriptCompiler.Compile(new ScriptCompileOptions {
          LayerRoot  = <папка слоя>,
          SharedRoot = <preset>/shared,
          Recipe     = <рецепт из steps слоя>
        })
      → PresetProgram { Layers[], Diagnostics[] }
  → PresetPreview.Run(...)     (в памяти, без записи)
  → PresetOperation.Run(...)   → ScriptRunner → OperationRunner
```

Целевые контракты:

```csharp
public sealed class ScriptCompileOptions
{
    public string LayerRoot { get; init; } = "";
    public string? SharedRoot { get; init; }     // null → shared/ недоступен
    public string? EntryFile { get; init; }      // одиночный .cubic (CLI)
    public Recipe? Recipe { get; init; }         // шаги слоя (preset-режим)
    public IReadOnlyDictionary<string, string>? ExtraModules { get; init; }
}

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
    public ScriptProgram Script { get; init; } // один именованный слой = LayerId
}

public static class PresetCompiler
{
    public static PresetCompileResult Compile(string presetRoot, PresetManifest manifest);
}
```

Правила:

- Каждый слой компилируется со своим `LayerRoot`; `SharedRoot` общий.
- Имя экземпляра: `<layer.id>.<step.id>`; входит в поток случайности
  `FNV-1a64(seed, имя, cx, cy, cz)`.
- `порядок` из декоратора в preset-режиме игнорируется: порядок шагов — массив
  `steps`; порядок слоёв — `preset.json.layers`.
- `слой` из декоратора не переопределяет слой: слой задаёт папка; расхождение —
  warning `preset-layer-mismatch`.
- Отключённый слой/шаг не компилируется, но остаётся в JSON.
- Ошибка одного слоя не мешает показать остальные; запуск блокируется, пока
  есть error.

## 9. Постройки: видимый скрипт размещения

`.bsbuild` лежит в `builds/` слоя или `shared/builds/`. Постройка подключается
двумя способами.

### A. Скрипт размещения (по умолчанию)

1. Пользователь: «+ Постройка» → выбор `.bsbuild` (локальный, общий, импорт).
2. UI копирует файл в `layers/<layer>/builds/` (или оставляет ссылку на
   `shared/builds/`).
3. Мастер: режим `random/fixed`, шанс, привязка `surface/origin`, смещение X/Y/Z,
   MinY/MaxY, радиус.
4. UI создаёт `scripts/разместить-<имя>.cubic` из шаблона; параметры объявлены в
   скрипте, значения — в `layer.json`.
5. Карточка постройки: предпросмотр 2D/3D, параметры, «Показать файл».
6. Правка формы меняет параметры в `layer.json`, а не код.
7. Пользователь может открыть скрипт в VS Code/Zed и дописать логику.

Шаблон размещения (концептуально):

```
@генератор("разместить", радиус=1)
функция разместить(чанк):
    параметр постройка = постройка("builds/деревня.bsbuild")
    параметр режим = "random"
    параметр шанс = 2
    параметр привязка = "surface"
    параметр смещение = [16, 0, 16]
    параметр минимум_y = 0
    параметр максимум_y = 31

    если режим == "random" и чанк.случайно(0, 99) >= шанс:
        вернуть
    x = смещение[0]
    z = смещение[2]
    y = смещение[1]
    если привязка == "surface":
        h = чанк.высота(x, z)
        если h >= 32:
            вернуть
        y = y + h
    если y < минимум_y или y > максимум_y:
        вернуть
    чанк.вставить(постройка, x, y, z)
    # сундуки/таблички — перебор постройка.сундуки / постройка.таблички
```

- Параметр типа `постройка` объявляется значением `постройка("путь")`; UI
  показывает файловый пикер, значение хранится строкой пути в `layer.json`.
- Шаблон версионируется (`BuildPlacementTemplateV2`), покрывается тестом на
  компиляцию и размещение.
- **Скрытых `_preset/auto`-обёрток нет**: файл виден и редактируется.

### B. «Только файл в слой»

Копирует/подключает `.bsbuild` в `builds/` без шага размещения — для ручных
скриптов, которые сами вызывают `постройка("...")` и `чанк.вставить(...)`.

## 10. Превью и предпросмотр .bsbuild

```csharp
public sealed class PresetPreviewOptions
{
    public string PresetRoot { get; init; } = "";
    public PresetManifest Manifest { get; init; }
    public ChunkSpan Span { get; init; }
    public int? Seed { get; init; }
    public int? DefaultLight { get; init; }
    public int Step { get; init; } = 0;      // 0 = «Авто»; иначе 1..1024
    public CancellationToken CancellationToken { get; init; }
    public IProgress<ScriptProgress>? Progress { get; init; }
}

public static class PresetPreview
{
    public static Heightmap Run(PresetPreviewOptions options);
}
```

- «Авто» = шаг, при котором сторона карты ≤ 256 точек; явный шаг 1..1024.
- Область: квадрат N×N чанков (2/4/8/16/32), центрированный в диапазоне и
  ограниченный им; Y — из запуска.
- Скриптовые слои: пробный прогон `PresetProgram` в памяти, без мира и записи.
  `SurfaceY` — первая свободная Y, `TopBlockId` — блок под ней,
  `WaterLevelTint = false`.
- `.bsbuild`: `BsBuildPreview.Run` по верхним блокам архива, без распаковки на
  диск; лимит `MaxChunks`, отмена между чанками.
- Превью ничего не пишет на диск.

## 11. Каталог, черновики, имена

```csharp
public enum PresetSource { BuiltIn, User }

public sealed class PresetEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public PresetSource Source { get; init; }
    public string FolderPath { get; init; } = "";
    public int SchemaVersion { get; init; }
    public string? ShadowedBy { get; init; }
    public bool IsBroken { get; init; }
    public bool IsLegacyV1 { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
}

public sealed class PresetDraftInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string FolderPath { get; init; } = "";
    public DateTime LastWriteUtc { get; init; }
    public bool IsEmpty { get; init; }
    public bool IsBroken { get; init; }
    public IReadOnlyList<PresetDiagnostic> Diagnostics { get; init; } = Array.Empty<PresetDiagnostic>();
}
```

`PresetService` (целевые методы):

```csharp
IReadOnlyList<PresetDraftInfo> ListDrafts();
PresetLoadResult? LoadDraft(string id);
PresetSaveResult SaveDraft(PresetManifest manifest, string id);
void DeleteDraft(string id);
PresetEntry? ForkToDraft(PresetEntry source, string draftId, string? newName,
    out IReadOnlyList<PresetDiagnostic> diagnostics);
PresetEntry? PromoteDraft(string draftId, string newId, string newName,
    bool overwrite, out IReadOnlyList<PresetDiagnostic> diagnostics);
bool NameExists(string name, string? exceptId = null);
string FreeName(string name);      // {Имя}-0001, {Имя}-0002, …
string FreeId(string id);
string FreeDraftId(string id);
```

- `ForkToDraft` копирует всю папку пресета (включая `layers/`, `shared/`,
  `schemas/`, иконку) в `.draft/<id>/`.
- `PromoteDraft` переносит папку `.draft/<id>` в `<UserRoot>/<id>`; при `overwrite`
  старый пользовательский пресет уходит в `.trash`; после успеха черновик
  удаляется.
- Конфликт имени — не ошибка формата, а повод для диалога «Переименовать/Отмена».
- `FreeName("Дом")` → `Дом-0001`; суффикс четырёхзначный.

## 12. Валидация и диагностика

```csharp
public enum PresetSeverity { Warning, Error }

public sealed record PresetDiagnostic(
    string Code, PresetSeverity Severity, string Message,
    string Path = "", int Line = 0, int Column = 0);
```

| Код | Уровень | Когда |
|---|---|---|
| `preset-manifest-missing` | Error | Нет `preset.json`. |
| `preset-json-invalid` | Error | JSON не парсится / неверный тип. |
| `preset-schema-unsupported` | Error | `schemaVersion` больше поддерживаемой (read-only). |
| `preset-field-invalid` | Error | Длина/диапазон/шаблон поля. |
| `preset-id-invalid` | Error | `id` не по шаблону. |
| `preset-id-duplicate` | Warning | Тот же `id` в другом корне; пользовательский побеждает. |
| `preset-name-duplicate` | Warning | То же имя без учёта регистра. |
| `preset-layer-missing` | Error | Папка слоя из `layers` не существует. |
| `preset-layer-invalid` | Error | `layer.json` не парсится / неверный тип. |
| `preset-layer-duplicate` | Error | Повтор пути слоя в `layers`. |
| `preset-layer-id-duplicate` | Error | Повтор `layer.id`. |
| `preset-step-duplicate` | Error | Повтор `step.id` в слое. |
| `preset-path-invalid` | Error | Абсолютный путь, `..`, выход через symlink. |
| `preset-file-missing` | Error | Нет `.cubic`/`.bsbuild`/иконки. |
| `preset-shared-path-invalid` | Error | Выход за `shared/` или попытка записи в него. |
| `preset-shared-file-missing` | Error | Нет файла в `shared/` по ссылке. |
| `preset-script-invalid` | Error | Ошибка `ScriptCompiler` (код/координаты). |
| `preset-generator-missing` | Error | Нет генератора с таким именем / имя неоднозначно. |
| `preset-parameter-unknown` | Error | Параметр не объявлен дескриптором. |
| `preset-build-invalid` | Error | `.bsbuild` не читается/невалиден. |
| `preset-reserved-name` | Error | `рецепт.cubic`/`recipe.cubic`/`_preset/` в пресете. |
| `preset-empty` | Warning | Нет включённых слоёв/шагов: запуск недоступен. |
| `preset-v1-legacy` | Warning | Пресет в старом формате v1; только чтение/миграция. |
| `preset-migration` | Warning | Миграция v1→v2 с замечанием. |

Ошибки одного пресета не мешают индексировать остальные; ошибки слоя — показывать
остальные слои.

## 13. Версионирование и миграция v1 → v2

- `schemaVersion = 2`. Более новая версия — read-only, «Обновите приложение».
- Неизвестные поля сохраняются (`JsonExtensionData`), показываются предупреждением.

Миграция (только в черновик, исходный пресет не меняется):

1. `preset.json` v1 с inline `layers[]`/`nodes[]` → папки `layers/NN-<id>/` +
   `layer.json` (шаги из `nodes`).
2. `scripts/`, `builds/` копируются в соответствующие слои; общие файлы — в
   `shared/`.
3. `kind=build` + `placement` → `builds/` слоя + видимый placement-скрипт.
4. `runtime=terrain` / `manifest.terrain` / `kind=terrain` → слой `01-рельеф` с
   cubic-скриптом из шаблона (после появления шаблонов). До этого — legacy
   read-only (`preset-v1-legacy`), запуск через старый terrain-runtime не
   поддерживается новым компилятором.
5. Миграция пишет только в черновик; при ошибке — диагностика, а не падение.
6. Миграция покрыта тестом на старом JSON.

## 14. Безопасность путей

- `PresetPaths.ResolveInside(root, relative)`:
  1. отклонить `Path.IsPathRooted(relative)` и пустую строку;
  2. `full = Path.GetFullPath(Path.Combine(root, relative))`;
  3. потребовать `full == root` или `full.StartsWith(root + sep, ordinal)`;
  4. для существующего symlink разрешить конечную цель и повторить проверку 3.
- Скан каталога пропускает симлинки-папки наружу с диагностикой.
- Sandbox скриптов: импорты и `постройка()` только внутри `LayerRoot` или
  `SharedRoot`; `..` за пределы корня запрещён.
- Встроенные пресеты никогда не пишутся; сохранение — в `UserRoot` (для
  встроенного — через черновик).
- Импорт архива пресета: ≤ 512 МБ распакованных данных (считаются фактически
  прочитанные байты) и ≤ 10000 файлов.
- Служебные файлы (`.draft`, `.trash`, бэкапы, журнал, lock) — вне папки мира.

## 15. Детерминизм

- Порядок слоёв — `preset.json.layers`; шагов — `layer.json.steps`.
- Параметры в рецепте сортируются по ключу ordinal.
- Имена экземпляров — `<layer.id>.<step.id>`.
- Два прогона с одним seed и диапазоном дают побайтово одинаковые `.chunk`.
- Число потоков не влияет на результат (1/2/4/«Все»).
- Перемешивание файлов на диске не меняет порядок (порядок берётся из JSON).

## 16. CLI

```
preset list   [--json]
preset check  <папка-пресета> [--json]
preset run    <папка-пресета> --world <путь>
              --from "<X,Z,Y>" --to "<X,Z,Y>"
              [--seed N] [--default-light 0..15]
              [--threads 0..CPU] [--overwrite] [--rebuild]
              [--allow-over-limit] [--dry-run] [--yes] [--json]
```

- `--threads 0` = «Все» = `Environment.ProcessorCount`; на Android ≤ 4.
- `--rebuild` (delete+create) в script-first не поддерживается: только
  `--overwrite`; для legacy/`generate` — как в skill `ops`.
- Мягкий лимит 8192: без `--allow-over-limit` — exit 1; с флагом — как
  «Пропустить».
- Без `--yes` — только план, 0 записей.

## 17. Что не входит в v2

- Вложенные слои и новая семантика исполнения.
- Скрытые сгенерированные модули размещения построек.
- Кнопки запуска VS Code/Zed из приложения (только «Показать файл»).
- Встроенный текстовый редактор `.cubic`.
- Гибрид «WorldGenerator + скрипты» в одном пресете.
- Чтение существующих чанков скриптами.
- Сеть, время, секреты.
- Автоудаление `.cubic`/`.bsbuild` при удалении шага.
- Браузер/поиск/теги/избранное пресетов.
