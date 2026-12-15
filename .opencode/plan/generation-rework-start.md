# Старт: script-first переделка раздела «Генерация» (редакция 2026-12-13)

> Инструкция для новой сессии агента (coder или designer).
> Сначала прочитать `AGENTS.md`, затем этот файл и нужные skill.
> Статус: SF0 (документы) выполнено; SF1..SF6 в коде **не начаты**.
> Актуальный статус — `generation-presets/roadmap.md` §Статус; решения —
> `.opencode/plan/script-first-redesign.md`. Старый план
> `generation-rework-plan.md` — история (v1, gen01..gen06).

## 0. Подготовка

1. Прочитать `AGENTS.md` (оба: корневой и `ChunkBuilder/`).
2. Прочитать:
   - `.opencode/plan/script-first-redesign.md` — зафиксированные решения;
   - `.opencode/skill/generation-presets/SKILL.md`;
   - по роли: `preset-format.md` (coder), `ui-flow.md` (designer);
   - `generation-presets/roadmap.md` — этапы SF0..SF6;
   - `ui-contracts` (designer), `cubic-script` + `chunk-generator` (coder).
3. Роль:
   - **coder** → `ChunkBuilder.Core`, `ChunkBuilder.Scripting`, `ChunkBuilder.Cli`;
   - **designer** → `ChunkBuilder.Ui` (Avalonia).
4. Состояние репозитория:
   ```bash
   git -C /home/user/Проекты/repo/ChunkBuilder status --short
   git -C /home/user/Проекты/repo/ChunkBuilder log --oneline -3
   git -C /home/user/Проекты/repo/ChunkBuilder branch --show-current
   ```
   Ветка — `slop`, не `main`.
5. **Не откатывать правки.** Никаких `git reset`, `git checkout --`, `git clean`.
6. Базовая линия (v1):
   ```bash
   dotnet build
   dotnet test
   CHUNK_EDITOR_SELFTEST=1 dotnet run --project src/ChunkBuilder.Cli
   ```
   Если красная — зафиксировать в отчёте, не «лечить» откатом.

## 1. Что меняется

v1 (сейчас): `preset.json` с inline `layers/nodes`, terrain-узел, скрытые
`_preset/auto`-обёртки, аккордеон в UI, `WorldGenerator` из пресетов.

v2 (цель): пресет — программа из слоёв-папок.

- `preset.json` — тонкий индекс: `schemaVersion=2`, `layers: string[]`, seed,
  свет, `run`.
- `layers/NN-имя/` — папка слоя: `layer.json` + `scripts/` + `builds/`.
- `layer.json` — `id/name/enabled/group/color/steps/disabledBuilds`.
- `shared/` — общие скрипты/постройки, read-only для слоёв.
- `schemas/` — JSON Schema для внешних редакторов.
- Рельеф — на чистом cubic (шум, высота, bulk-примитивы); `WorldGenerator`
  только для «Миров»/CLI.
- Постройки — видимый `scripts/разместить-*.cubic` (вариант A) или «только файл
  в слой».
- UI — мастер-деталь в «Генерации» (слева слои, справа инспектор).
- Внешние редакторы — только «Показать файл»; watcher + «Перечитать/Оставить моё».
- v1 читается как legacy и мигрирует в черновик.

## 2. Порядок работ

```
SF0. Документы и решения            (оба)             сделано
        ↓
SF1. Модель v2 + каталог/миграция   (coder)           команда sf01
        ↓
SF2. Песочница слоя + bulk + бенч   (coder)           команда sf02
        ↓
SF3. Мастер-деталь редактора        (designer)        команда sf03
        ↓
SF4. Превью/диагностика/план/запуск (designer)        команда sf04
        ↓
SF5. Встроенные пресеты + миграция  (coder + designer) команда sf05
        ↓
SF6. Тесты, Android, приёмка        (оба)             команда sf06
```

Не начинать UI (SF3), пока нет контрактов SF1/SF2. Бенчмарк SF2 обязателен до
UI-работы.

## 3. SF1 (coder): первые файлы

Прочитать: `PresetManifest.cs`, `PresetJson.cs`, `PresetCatalog.cs`,
`PresetService.cs`, `PresetCompiler.cs`, `PresetOperation.cs`,
`PresetValidator.cs`, `PresetPaths.cs`, `ScriptPreview.cs`.

Сделать:

1. `PresetManifest` v2 + `PresetLayerFile` + `PresetLayerStep`.
2. `PresetLoader.Load(presetRoot)`: `preset.json` → папки → `layer.json`.
3. `PresetCatalog`: v2 индексируется, v1 → `IsLegacyV1` + `preset-v1-legacy`.
4. `PresetPaths.ResolveInside`; `shared/` отдельный корень.
5. Черновики: `ListDrafts/LoadDraft(id)/SaveDraft/DeleteDraft/ForkToDraft/
   PromoteDraft`.
6. Схемы `preset.schema.json`/`layer.schema.json`.
7. Миграция v1→v2 только в черновик.
8. CLI `preset list/check/run` для v2.
9. Тесты round-trip, путей, черновиков, миграции.

Подробно: `generation-presets/preset-format.md` §3–§14.

## 4. SF2 (coder): слои и bulk

1. `ScriptCompileOptions.LayerRoot/SharedRoot`; `PresetCompiler` →
   `PresetProgram{Layers[]}`.
2. `PresetRunner`: линейный порядок слоёв/шагов.
3. Песочница: импорт/`постройка()` только в `LayerRoot`/`SharedRoot`.
4. Bulk: `заполнить_колонку`, `заполнить_бокс`, `заменить`, кэш `высота`.
5. Параметр `постройка` (`постройка("...")` → тип `build`).
6. Шаблоны: `BuildPlacementTemplateV2`, минимальный скрипт.
7. Параллель по чанкам при `радиус=0`/`состояние="чанк"`.
8. Бенчмарк 32×32: 1 слой, 3 слоя, «Красивый мир».

Подробно: `cubic-script/spec.md` §5.1/§8, `architecture.md` §5/§11,
`host-api.md` §2/§5.

## 5. SF3–SF4 (designer): ключевые файлы

- `Views/GenerationView.axaml` — 7 секций.
- `ViewModels/PresetEditorViewModel.cs` + `PresetEditorRows.cs` — мастер-деталь
  (слои + инспектор), без `ListBox`.
- `ViewModels/GenerationViewModel.cs` — выбор пресета/черновика, автосейв,
  конфликт имени.
- `ViewModels/ScriptPreviewViewModel.cs` — 2..32, шаг.
- `Views/ChunkRangePicker.axaml` / `IChunkRangeEditor.cs` — режимы, без сброса.
- `UiPreferencesService.cs` — `PreviewChunkSize`, `PreviewStep`, `Preview3D`.
- `IDialogService` — `RenamePresetAsync`, `ConfirmExternalChangeAsync`,
  импорт/экспорт.
- Watcher + «Показать файл» (проводник ОС); **никаких** VS Code/Zed.
- Android: read-only код, одна колонка, потоки ≤ 4.

Подробно: `generation-presets/ui-flow.md`.

## 6. Гейты и отчёт

После каждого этапа:

```bash
cd /home/user/Проекты/repo/ChunkBuilder
dotnet build
CHUNK_EDITOR_SELFTEST=1 dotnet run --project src/ChunkBuilder.Cli
dotnet test
```

Отчёт в чат по форме `AGENTS.md`:

```
0. Номер текущего этапа
1. файлы: создано/изменено/удалено
2. что НЕ сделано (отложено)
3. статус этапа
```

Финал этапа: коммит + push в `slop` (не `main`). Статус `ready-for-game-test`
или `blocked`; `done` ставит пользователь.

## 7. Жёсткие инварианты (кратко)

- Формат `.chunk` заморожен: 5-байтовые runs, `2+5N`, свет в `data`.
- Поблочная логика только в `WorldGenerator`, `RelightOperation` и
  `ChunkBuilder.Scripting` (включая bulk-примитивы).
- UI не читает/не пишет `.chunk`/`.cubic`/`.bsbuild`; JSON — только через
  сервисы Core.
- Запись в мир только через `OperationRunner`.
- Пути не выходят за `LayerRoot`/`SharedRoot`/пресет.
- Слой = папка; порядок — массивы `layers`/`steps`; межслойные ссылки запрещены.
- Детерминизм: один пресет + seed + диапазон → одинаковые байты; потоки не
  влияют.
- Core: net8.0, только BCL. UI: только Avalonia-стек.
- Русские строки UI; числа/JSON — InvariantCulture.
- Не ломать SelfTest; не выходить за scope этапа.
- «Проверено в игре» не писать; `done` — только пользователь.
- Не откатывать чужие правки; не делать reset/checkout/clean.
- Не менять `main`: коммит и push только в `slop`.

## 8. Когда остановиться и спросить

- Нужно изменить замороженный формат/координаты.
- Нужно смешать `WorldGenerator` и скрипты в одном пресете.
- Непонятно, как трактовать конфликт имён/черновиков.
- Бенчмарк показывает недопустимую производительность, а оптимизация меняет
  семантику.
- Требуются сторонние NuGet.
- Требуется читать существующий чанк скриптами.
- Приёмочный тест расходится с ожиданием, причина не ясна.

## 9. Полезные команды

```bash
dotnet build
dotnet test
CHUNK_EDITOR_SELFTEST=1 dotnet run --project src/ChunkBuilder.Cli

git status --short
git diff --stat

dotnet run --project src/ChunkBuilder.Cli -- preset list --json
dotnet run --project src/ChunkBuilder.Cli -- preset check <папка-пресета>
dotnet run --project src/ChunkBuilder.Cli -- preset run <папка-пресета> \
  --world "/путь/к/миру" --from "0,0,0" --to "3,3,3" --dry-run
```

Пути к мирам задаёт пользователь; автопоиска нет.

## 10. Быстрые ссылки

- Решения: `.opencode/plan/script-first-redesign.md`.
- Формат: `generation-presets/preset-format.md`.
- UI: `generation-presets/ui-flow.md`.
- Этапы: `generation-presets/roadmap.md`.
- DTO: `ui-contracts/SKILL.md`.
- Язык: `cubic-script/spec.md`, `architecture.md`, `host-api.md`.
- Legacy-рельеф: `chunk-generator/SKILL.md`.
