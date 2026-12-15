# Инструкция для новых сессий: рефакторинг ChunkBuilder (Avalonia UI + Core)

> Используется агентом для старта/продолжения работ над рефакторингом.
> Актуально на 2026-12-06. Просьба пользователя (решено): UI оставлять визуально как сейчас,
> существующие разделы включая «Редактор» сохранять; внешний вид не менять; эталон — текущий
> UI. Генератор рельефа нужен: отдельный раздел «Генерация» (stage13 — Core/CLI,
> stage14 — UI); «Заполнить» в «Мирах» остаётся прежним solid fill.

## 0. Подготовка в начале сессии

1. Прочитать `/home/user/repo/AGENTS.md` (правила проекта).
2. Прочитать планы:
   - `/home/user/repo/.opencode/plan/chunkbuilder-refactoring.md`
   - `/home/user/repo/.opencode/plan/coder-refactoring-skill.md`
   - `/home/user/repo/.opencode/plan/designer-refactoring-skill.md`
   - `/home/user/repo/.opencode/plan/chunkbuilder-review.md` (баги C1/C2/U1 — уже частично закрыты)
   - `/home/user/repo/.opencode/command/stage13.md`, `stage14.md`
   - `/home/user/repo/.opencode/skill/chunk-generator/SKILL.md`
3. `git -C /home/user/repo/ChunkBuilder status --short`, `git log --oneline -3` — убедиться,
   что работа не в процессе чужых правок.
4. Определить режим: **plan** (обсуждать, писать только в `/home/user/.opencode/plan` или
   `/home/user/repo/.opencode/plan`, код не трогать) или **build** (реализовывать этап).

## 1. Текущий статус (заметки 2026-12-05)

- **R0 (Core-часть) — DONE:** добавлен `ChunkBuilder.Core.Tests` (xunit, хост net11.0, Core net8.0 BCL,
  `InternalsVisibleTo` для `BsBuildReader.Read(stream, sourcePath, max)`). Тестов: 21 (OperationRunner, BsBuildReader, ChunkFiles, WorldPaths, FillOperation). Все зелёные.
- **R1 — DONE:** C1 (`OperationRunner` — cancelled-счёт, missing/locked → 0) и C2 (`BsBuildReader` — байты считаются один раз) исправлены и закрыты тестами.
- **Следующий этап: R2** — Core-контракты без файловой логики в UI: `WorldTemplatesService.IsInsideCatalog/ResolveFolder`,
  `WorldTemplateCopyService.BuildDraftPlan/CreateDraft` (через `OperationRunner`).
- **Генерация (R7):** запланирована. stage13 — `SimpleNoise`/`WorldGenerator`/`GenerateOperation`/
  `RelightOperation`/`Heightmap`/CLI; stage14 — раздел «Генерация» в UI. Skill `chunk-generator`.
  Решения: Iron=57, 5-байтовый формат, свет в data, skip/overwrite/rebuild, мягкий лимит 8192,
  превью через Core heightmap, F3/F4/vox/облака не портируются.

## 2. Порядок проведения

- Один этап за раз, по возможности отдельный коммит в ветку `slop` (НЕ `main`).
- Гейты каждого этапа: `dotnet build` без ошибок → `CHUNK_EDITOR_SELFTEST=1` → `ok`, exit 0 →
  `dotnet test` (Core.Tests + Ui.Tests) зелёный → headless-критерии этапа.
- После этапа: отчёт в чат по формату AGENTS.md (0. этап; 1. файлы; 2. что не сделано; 3. статус).

## 3. Жёсткие инварианты (не нарушать)

- Форматы `.chunk/.chest/Sign/.bsbuild/мета` и координаты — заморожены.
- Никакой поблочной логики в операциях редактирования; массивов 32768 нет. Исключение —
  `WorldGenerator`/`relight` (R7). `FillOperation` — только solid fill для «Заполнить».
- Core — net8.0, только BCL, без UI и сторонних NuGet; UI — только Avalonia, без файловых операций.
- `CultureInfo.InvariantCulture`; русские строки из `MainForm.cs` дословно; `dummy-touch`, `ResolveWorldFolder` — без изменений.
- SelfTest не ослаблять; «done» ставит пользователь после игры.

## 4. Остановки

- Неясность/противоречие → задать вопросы пользователю, не выдумывать.
- Нет данных → «Недостаточно данных», остановиться.
