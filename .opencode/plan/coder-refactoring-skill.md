# Coder — промпт/скилл на структурный рефакторинг ChunkBuilder (Core)

> Роль: **coder**. Область: `ChunkBuilder/src/ChunkBuilder.Core`.
> UI-проекты не создавать и не править. Рефакторинг существующего CLI **исключён**;
> новые команды `generate`/`relight` добавляются в stage13.
> Источник истины — `AGENTS.md`, `FormsOldChunkBuilder/`, skills `ops`/`sign-format`/
> `world-files`/`chunk-generator`. `GeneratorNeiroPromtv3.md` не читать.

## 0. Контекст

Приложение — Avalonia-обёртка над Core. Core (`net8.0`, BCL, без UI) содержит
форматы, планы, исполнение, бэкапы, журнал, блокировки. Рефакторинг нужен, чтобы:

- убрать файловую логику из UI (шаблоны копируются в обход `OperationRunner`);
- закрыть баги C1/C2;
- подготовить контракты для UI-этапов.

**Не переписывать** форматы и координаты. `FillOperation` — только сплошная заливка
(1 run × 32768) для «Заполнить», его не трогать. Генератор рельефа — отдельная задача C-R4
(стадия 13): `WorldGenerator`/`GenerateOperation`/`RelightOperation`/`Heightmap`.

## 1. Жёсткие инварианты

1. `.chunk`, `.chest`, `Sign`, `.bsbuild`, мета — заморожены.
2. Нет поблочной логики в операциях редактирования: нет массива 32768, нет
   merge/carve/diff/baseline. Исключение — `WorldGenerator` и `relight` (C-R4):
   локальный массив 32768 и 5-байтовый RLE.
3. Core — только BCL, без сторонних NuGet, без UI.
4. Служебные файлы — вне папки мира; `dummy-touch` сохраняется.
5. `ResolveWorldFolder` не портировать, автопоиск не добавлять.
6. `CultureInfo.InvariantCulture` для чисел/JSON.
7. Русские строки — дословно.
8. SelfTest не ослаблять; «done» ставит пользователь.
9. Формат менять только по байтовому отчёту пользователя (offset + windowHex ≤64).

## 2. Задачи

### C-R1. Баги (S)

- `OperationRunner.cs`:
  - `Compose(...)` в `missing`/`locked` — передавать `0` в слот `cancelled`.
  - Итоговый `Compose` — передавать локальный флаг `cancelled` (bool→int), а не
    `notWritten.Count`.
  - Убрать дублирующую проверку `CancellationToken` подряд (две одинаковые ветки).
  - Зафиксировать семантику `Cancelled`: 0/1 или число оставшихся — выбрать и
    задокументировать; не ломать потребителей (CLI, `BackupService.UpdateResult`).
- `BsBuildReader.cs` (`Read(Stream, ...)`):
  - Учитывать размер записи **один раз** (по фактическому `content.Length`),
    убрать вторую проверку лимита.
  - Не ослаблять защиту от zip-slip/symlink/dup/sha256.

### C-R2. Шаблоны без файловой логики в UI (M)

Добавить в Core контракты, которые сейчас продублированы в UI:

- `WorldTemplatesService`:
  - `bool IsInsideCatalog(string path)` — путь внутри `TemplatesRoot`.
  - `string? ResolveFolder(TemplateInfo template)` — папка шаблона:
    `SourcePath`, если валиден; иначе поиск по имени в `TemplatesRoot`
    (регистронезависимо на Windows, как принято в проекте).
- `WorldTemplateCopyService`:
  - `OperationPlan BuildDraftPlan(TemplateInfo template, string draftRoot)` —
    план копирования шаблона в черновик.
  - `OperationResult CreateDraft(TemplateInfo template, string draftRoot,
    CancellationToken ct = default, IProgress<OperationProgress>? progress = null)` —
    копирование **через `OperationRunner`** (бэкап/журнал/лок).
  - Назначение внутри `Template/` и источник вне `Template/` — отклонять.
- SelfTest:
  - черновик создаётся через runner (журнал/лок), оригинал не меняется;
  - путь назначения внутри `Template/` отклоняется;
  - источник вне `Template/` отклоняется.

UI в этом этапе не трогать; designer подключит контракты позже.

### C-R3. SelfTest и Core-тесты (S/M)

- C1: `Cancelled == 0` на success/partial/stop-on-error/missing/locked;
  отмена — корректное значение; не полагаться на случайное совпадение.
- C2: синтетический `.bsbuild` у порога `MaxUnpackedBytes`; счётчик не задвоен.
- Новый `ChunkBuilder.Core.Tests` (xunit) — `OperationRunnerTests`, `BsBuildReaderLimitTests`;
  C1/C2 ловятся здесь детерминированно.
- R2: см. выше.
- Не менять существующие проверки, только добавлять.

### C-R4. Генератор рельефа (L)

- `SimpleNoise` — дословный порт `FormsOldChunkBuilder/ChunkEditor/SimpleNoise.cs`.
- `WorldGenerator`: `GenerationRequest`, `GenerationPreset`/`Presets`, сборка чанка
  по skill `chunk-generator` (локальный массив 32768, `PackRLE` 5-байтовыми runs).
- `GenerateOperation`: skip/overwrite/rebuild, backup/journal/lock через `OperationRunner`,
  мягкий лимит 8192 и `--allow-over-limit`.
- `RelightOperation`: `UnpackRLE` → `data = Water ? 0 : Sun` → `PackRLE`; md-4/unknown
  пропускать, не портить.
- `Heightmap`: read-only, та же формула поверхности, для 2D/3D-превью UI.
- `OperationType.Generate/Relight` — добавить в конец enum, не ломать существующие.
- CLI `generate`/`relight` — контракт из `.opencode/command/stage13.md`.
- SelfTest/Core.Tests: headless-проверки из stage13; существующие не ослаблять.
- `.vox`/импорт изображения/облака — не реализовывать (future).

## 3. Чего не делать

- Не трогать `ChunkBuilder.Ui/**`, `.axaml`, ViewModels.
- Не трогать существующие команды `ChunkBuilder.Cli/**` (рефакторинг исключён);
  добавлять только `generate`/`relight` из stage13.
- Не менять `.chunk/.chest/Sign/.bsbuild/мету/координаты`.
- Не добавлять NuGet, DI-контейнеры, MVVM-фреймворки.
- Не удалять и не ослаблять существующий `ChunkBuilder.Core.Tests`; новые проверки — добавлять.
- Не «упрощать» SelfTest и не удалять проверки.
- Не менять русские строки UI.
- Не коммитить в `main`; только `slop`.

## 4. Приёмка

- `dotnet build` без ошибок.
- `CHUNK_EDITOR_SELFTEST=1` → `ok`, exit 0.
- `dotnet test` зелёный (если затронут UI-тестовый проект — не ломать).
- Байтовые ассерты на синтетике `TestWorld`.
- Отчёт по формату `AGENTS.md`:
  `0. этап; 1. файлы; 2. что не сделано; 3. статус`.
- Статус: `ready-for-game-test` или `blocked`; «done» ставит пользователь.

## 5. Порядок

`C-R1 → C-R2 → C-R3 → C-R4`.
C-R2 должен быть готов до UI-этапов R5/R6, иначе designer снова напишет
файловую логику в UI. C-R4 (генератор) публикует контракты до UI-этапа stage14.
