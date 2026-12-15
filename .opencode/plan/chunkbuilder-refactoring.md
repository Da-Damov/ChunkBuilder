# ChunkBuilder — план рефакторинга (Avalonia UI + Core)

> Режим: **только план**, код не изменялся. Основано на статическом чтении
> `ChunkBuilder/src/**`. Форматы и координаты не пересматривались
> (они заморожены в `AGENTS.md` и `FormsOldChunkBuilder/`).
>
> Дополняет, а не заменяет `chunkbuilder-review.md` (там C1/C2/U1 — баги).
> Здесь — **структурный** рефакторинг.
>
> **Визуальный эталон — текущий UI приложения.** Внешний вид, существующие разделы
> (включая «Редактор»), темы, переключатели и стиль **не меняются**; новый раздел
> «Генерация» добавляется отдельно (R7).

---

## 0. Вердикт

Рефакторинг нужен, но это **не переписывание**. Базовая архитектура верная:

- Core (`net8.0`, BCL) — форматы, планы, исполнение, бэкапы, журнал, блокировки.
- UI (Avalonia) — экраны, диалоги, прогресс.
- `FillOperation` — только сплошная заливка (1 run × 32768) для «Заполнить».
  Генератор рельефа — отдельный этап R7 (skill `chunk-generator`); `FillOperation`
  не расширять и не заменять.

Проблемы — структурные:

| # | Проблема | Масштаб |
|---|----------|---------|
| S1 | `WorldPickerViewModel` и `EditorViewModel` — почти дословные копии | ≈400 строк VM + ≈100 строк XAML |
| S2 | `HomeViewModel`: два параллельных switch (`RefreshPlan` / `BuildForExecutionAsync`) | 1115 строк, тексты уже разошлись |
| S3 | Файловые операции в UI в обход `OperationRunner` | `CreateViewModel` ≈70 строк |
| S4 | Три разных способа обёртки экрана | `ImportViewModel`, `WorldCreatorViewModel`, `BackupViewModel` |
| S5 | Shell-хаб знает про все VM; смена мира пишется в 4 VM + событие назад | `MainWindowViewModel` 432 строки |
| S6 | Тестов почти нет; C1/C2 не ловятся SelfTest | 1 headless-тест |
| S7 | `AppServices` пересоздаёт сервисы при смене backup-root | хрупкая lifetime-схема |

Цель: убрать дубли, зафиксировать границу Core/UI, получить минимальную
страховочную сетку тестов. Поведение, форматы, русские строки и внешний вид — **не менять**.

---

## 1. Инварианты (жёсткие)

1. `.chunk`, `.chest`, `Sign`, `.bsbuild`, мета-файлы, HUD/мир-координаты — заморожены.
2. Никакой поблочной логики в операциях редактирования: нет массива 32768,
   нет merge/carve/diff/baseline. Разрешено: solid fill, raw-copy, replace, delete,
   чтение заголовков runs, фиксированный kill-layer.
   Исключение: `WorldGenerator` и `relight` (R7) — локальный массив 32768 и 5-байтовый RLE.
3. Core — `net8.0`, только BCL, без UI и без сторонних NuGet.
4. UI — только Avalonia-стек; никакой файловой логики, кроме выбора пути/потока.
5. Служебные файлы (бэкапы, журнал, lock, настройки) — вне папки мира.
6. `dummy-touch` перед записью в существующий регион сохраняется.
7. `ResolveWorldFolder` не портируется, автопоиск не добавляется.
8. Русские строки — дословно; внешний вид — без изменений.
9. `CultureInfo.InvariantCulture` для чисел/JSON.
10. SelfTest не ослаблять; «done» ставит пользователь после игры.

---

## 2. Карта проблем (file:line)

### S1. Дублирование редактора контейнеров
- `ViewModels/WorldPickerViewModel.cs:15-35` и `ViewModels/EditorViewModel.cs:15-35` —
  одинаковые поля (`MaxChestSlots`, `chestSlots`, `chestSaveDebounce`, `suppressChestSave`, …).
- Тела методов `OpenEditor` / `UpdateChestEditorAfterWrite` / `ScheduleChestSave` /
  `SaveSignAsync` / `ApplyChestPlanAsync` совпадают почти построчно.
- `Views/WorldPickerView.axaml:131-300` и `Views/EditorView.axaml:60-165` —
  одинаковый блок «Контейнеры в диапазоне».

### S2. Два switch в `HomeViewModel`
- `RefreshPlan()` — `HomeViewModel.cs:647-740`.
- `BuildForExecutionAsync()` — `HomeViewModel.cs:825-969`.
- Уже разошлись:
  - Cut: `«удаление чанков из мира»` (preview) vs `«удаление чанков»` (execution).
  - Export: preview добавляет `FormatList("Предупреждения", plan.Warnings)`,
    execution — нет.
- Любая правка операции требует синхронной правки в двух местах.

### S3. Файловая логика в UI
- `CreateViewModel.cs:625-638` — `IsTemplateSourcePath`.
- `CreateViewModel.cs:640-667` — `FindTemplateFolder` (поиск по имени).
- `CreateViewModel.cs:669-684` — `CopyDirectoryTree` (прямой `File.Copy`, без
  `OperationRunner` → без бэкапа/журнала/лока).
- `CreateViewModel.cs:218-264` — `ApplyTemplate` создаёт черновик этим копированием.
- Core уже умеет `WorldTemplateCopyService.BuildPlan/CopyTo/CopyToStream` — UI
  дублирует часть этой логики.

### S4. Непоследовательные обёртки экранов
- `BackupViewModel` (`BackupViewModel.cs:8-37`) — тонкая обёртка над `BackupsViewModel`.
- `WorldCreatorViewModel` (`WorldCreatorViewModel.cs:12-160`) — обёртка над `CreateViewModel`.
- `ImportViewModel` (`ImportViewModel.cs:12-154`) — обёртка над `HomeViewModel`.
- Три разных паттерна для одной задачи «логика + экран».

### S5. Shell-хаб
- `MainWindowViewModel.cs:34-120` — конструктор создаёт все VM и подписывается на всё.
- `MainWindowViewModel.cs:283-303` — `SetWorldPath` пишет в `HomePage`, `backupCore`,
  `createCore`, `WorldPath`, затем `RefreshAfterOperation`.
- `WorldPickerViewModel.WorldPath` setter → `WorldPathChangeRequested` → shell →
  обратно в VM. Круговой маршрут.
- `ShellEventWiring.cs:11-23` — ещё один слой событий.

### S6. Тесты
- `ChunkBuilder.Ui.Tests` — один файл `BackupScopeDialogHeadlessTests.cs`.
- Core-проверки — `SelfTest*.cs`; C1 проходит случайно, C2 не покрыт.
- Нет характеризующих тестов на превью операций и контейнеры.

### S7. `AppServices`
- `AppServices.cs:45-51` — `UseBackupRoot` пересоздаёт `DataPaths` и все data-сервисы.
- `AppServices.cs:59-67` — `ApplyDataPaths` создаёт новые экземпляры.
- Сейчас работает, потому что VM берут `services.Runner` в момент вызова, а
  `CreateViewModel.AttachRunner` переподписывается. Но это хрупко.

---

## 3. Целевая структура

### Core (без смены форматов)

Новые/расширенные контракты (нужны UI):

- `WorldTemplatesService`
  - `bool IsInsideCatalog(string path)` — замена `IsTemplateSourcePath`.
  - `string? ResolveFolder(TemplateInfo template)` — замена `FindTemplateFolder`.
- `WorldTemplateCopyService`
  - `OperationPlan BuildDraftPlan(TemplateInfo template, string draftRoot)`.
  - `OperationResult CreateDraft(TemplateInfo template, string draftRoot, CancellationToken, IProgress<OperationProgress>?)`
    — копирование **через** `OperationRunner` (бэкап/журнал/лок).

Планирование операций остаётся в Core (`FillOperation`, `BsBuildWriter`, `CutOperation`,
`BsBuildCopier`). UI получает **координатор**, а не новую бизнес-логику.

### UI

- `Services/WorldSession` — единственный источник «текущий мир»:
  `CurrentPath`, `Open(path)`, `Clear()`, `Changed`, `IsOpen`.
  Внутри: `BlockResolver.CleanPath`, проверка `Directory.Exists`, `RecentWorlds.Add`,
  `Settings.Update(LastWorld)`. Все VM читают сессию, а не получают путь из shell.
- `Services/OperationCoordinator` — один switch на операцию:
  `Preview(request)` и `PrepareAsync(request, ct)`. Внутри — вызовы Core-планов,
  dry-run, диалоги конфликтов. Текст превью — из одного места.
- `Services/ShellStatus` — progress/toast/busy (вынести из `MainWindowViewModel`).
- `ViewModels/Shared/ContainerEditorViewModel` + `Views/Controls/ContainerEditorView.axaml`
  — один редактор сундуков/табличек для «Миров» и «Редактора».
- Экраны сохраняются все: «Миры», «Создать», «Редактор», «Бэкапы», «Импорт», «Настройки».

### Shell

`MainWindowViewModel` = навигация + `ActiveDialog` + композиция. Всё остальное —
в `ShellStatus`, `WorldSession`, `OperationCoordinator`.

### AppServices

Стабильный `DataServices` (Backups/Restore/Runner/Meta/WorldRename/TemplateCopy),
который умеет `Reset(DataPaths)` и сообщает `Changed`. Потребители держат
`DataServices`, а не отдельные экземпляры.

---

## 4. Этапы

Обозначения объёма: **S** — до ~0.5 дня, **M** — 1–2 дня, **L** — 2–3 дня.
Каждый этап — отдельный коммит в `slop`, зелёный build + selftest + тесты.

### R0. Минимальная страховочная сетка — **M** (designer + coder)

**Цель:** зафиксировать поведение, которое нельзя проверить глазами в каждом прогоне.

Тесты берём **только там, где рефакторинг реально двигает код**:

- UI (designer), 5–7 тестов:
  - навигация: каждый раздел даёт правильный `CurrentPage`/`PageTitle`;
  - открытие мира через текущий shell (валидный/невалидный путь, recent+settings);
  - превью Fill/Export/Cut/Copy/Import: непустой текст, ошибки при пустом мире;
  - контейнеры: открыть сундук, изменить слот, очистить, сохранить текст таблички
    (fake `IDialogService` + `TestWorld`).
- Core (coder), SelfTest + новый `ChunkBuilder.Core.Tests`:
  - C1: `Cancelled == 0` на success/partial/stop-on-error/missing/locked; отмена — корректно.
  - C2: архив у порога `MaxUnpackedBytes` не задваивает счётчик (лимит считает байты один раз).
  - Новые Core-тесты: `OperationRunnerTests`, `BsBuildReaderLimitTests` (21 тест, все зелёные).

**Чего не тестируем:** пиксели/вёрстку, игровое поведение, приватные методы,
каждое свойство каждого VM. Это дорого и хрупко.

**Приёмка:** build + selftest `ok` + `dotnet test` зелёный.
**Риск:** низкий. Дальше без R0 нельзя утверждать «поведение не изменилось».

### R1. Точечные баги — **S** (coder + designer)

- Core: `OperationRunner` — передавать `cancelled` (bool→int), убрать двойную
  проверку токена, `missing`/`locked` → `0`.
- Core: `BsBuildReader` — учитывать размер один раз, одна проверка лимита.
- UI: `AsyncRelayCommand.Execute` — `try/catch` + `Action<Exception>? Failed`;
  `MainWindowViewModel.ConfirmClearHistoryAsync`/`ShowToast`,
  `MainWindow.OnWindowDrop`, `ImportView.OnCopyFullSha256Click` — `try/catch`.

**Приёмка:** тесты R0 не падают; SelfTest не ослаблен.
**Риск:** низкий. Детали — в `chunkbuilder-review.md` (C1/C2/U1).

### R2. Core: шаблоны без файловой логики в UI — **M** (coder)

- Добавить `IsInsideCatalog` / `ResolveFolder` в `WorldTemplatesService`.
- Добавить `BuildDraftPlan` / `CreateDraft` в `WorldTemplateCopyService`
  (через `OperationRunner`).
- SelfTest: черновик создаётся через runner (журнал/лок), оригинал не меняется,
  путь вне `Template/` отклоняется, назначение внутри `Template/` отклоняется.
- UI пока не трогать.

**Приёмка:** build + selftest; существующие вызовы `BuildPlan/CopyTo` не сломаны.
**Риск:** средний (новый путь копирования). Форматы не затрагиваются.

### R3. UI: `WorldSession` — **M** (designer)

- Ввести `WorldSession`; внедрить в `HomeViewModel`, `CreateViewModel`,
  `BackupsViewModel`, `WorldPickerViewModel`, `EditorViewModel`, `SettingsViewModel`.
- Удалить `WorldPathChangeRequested` и fan-out в `MainWindowViewModel.SetWorldPath`.
- `SelectWorldCommand`, `OpenWorldRequested`, `LastWorld` — через сессию.

**Приёмка:** тесты R0; Desktop и Android вручную (открытие мира, recent, смена мира).
**Риск:** средний — затрагивает все экраны. Делать после R0.

### R4. UI: общий `ContainerEditor` — **M** (designer)

- «Редактор» **сохраняется** как отдельный раздел; внешний вид не меняется.
- Вынести из `WorldPickerViewModel`/`EditorViewModel` общий
  `ContainerEditorViewModel` (поля, debounce, drafts, команды, статусы).
- Вынести XAML-блок в `ContainerEditorView.axaml`; подключить в обоих экранах
  без изменения разметки/стилей.
- Удалить дубли (≈400 строк VM, ≈100 строк XAML).

**Приёмка:** тесты контейнеров R0; визуальная сверка «до/после» — идентична.
**Риск:** средний.

### R5. UI: `OperationCoordinator` + разбор `HomeViewModel` — **L** (designer)

- `OperationCoordinator`: один switch, `Preview` и `PrepareAsync`.
- `HomeViewModel` → `OperationWorkspace` (операция, блок, диапазон, файлы, busy,
  `LastReport`) + `ArchivePreviewViewModel`.
- `ImportViewModel` забирает импортное состояние; `WorldPickerViewModel` —
  fill/export/cut/copy.
- Удалить `RefreshPlan`/`BuildForExecutionAsync` дубли.

**Приёмка:** тесты превью для всех операций; тексты совпадают между превью и запуском.
**Риск:** высокий — ядро экранов. Только после R3/R4 и R2.

### R6. UI: оболочка и обёртки — **M** (designer)

- `ShellStatus` (progress/toast/busy), `NavigationViewModel`.
- Удалить `BackupViewModel` (страница = `BackupsViewModel`).
- `WorldCreatorViewModel` — либо удалить (страница = `CreateViewModel`), либо
  оставить, но зафиксировать один паттерн для всех экранов.
- `ImportViewModel` — либо страница, либо часть `OperationWorkspace`.
- `ShellEventWiring` → `ShellInteractions` (интерфейс) или оставить, но без знания
  о `HomePage`.
- `AppServices` → стабильный `DataServices` + `Changed`.

**Приёмка:** тесты навигации/мира; Desktop/Android.
**Риск:** средний.

### R7. Генерация рельефа — **L** (coder + designer)

> **Устарело для UI.** Базовая реализация R7 выполнена. Новая переделка раздела
> «Генерация» — `.opencode/plan/generation-rework-plan.md`, команды `gen01..gen06`,
> skill `generation-presets`. Ниже — историческая запись.

Новый раздел «Генерация» (отдельно от «Миров»), перенос возможностей
`FormsOldChunkBuilder/ChunkEditor/MainForm.cs`.

- Core (coder): `SimpleNoise`, `WorldGenerator`, `GenerateOperation`, `RelightOperation`,
  `Heightmap`, `OperationType.Generate/Relight`, CLI `generate`/`relight`.
  Поблочная логика — только здесь (исключение из инварианта 2).
- UI (designer): режимы «Рельеф/Поля/Красивый мир», пресеты, параметры, 2D/3D-превью
  через Core heightmap, план/skip/overwrite/rebuild, relight, лимит 8192 с
  «Пропустить»/«Ограничить».
- Формат не меняется: 5-байтовые runs, свет в `data`. Iron=57 (не 13).
- `.vox`/импорт изображения/облака — future.
- Подробности: `.opencode/command/stage13.md`, `stage14.md`, skill `chunk-generator`.
- **Приёмка:** build + selftest + Core.Tests + headless; игровой чеклист.
- **Риск:** средний; генератор изолирован, остальные операции не затрагиваются.

---

## 5. Порядок и зависимости

```
R0 → R1 → R2 → R3 → R4 → R5 → R6 → R7
```

- R2 должен быть готов **до** R5/R6, иначе designer снова напишет файловую логику.
- R4 не зависит от R2 и может идти параллельно после R3.
- CLI-рефакторинг **исключён** по решению пользователя.

---

## 6. Тестовая стратегия (ответ на вопрос «зачем»)

**Зачем:**
- Рефакторинг перемещает 400+ строк и меняет проводку событий. Без тестов
  «поведение не изменилось» — это утверждение, которое нечем проверить:
  у агента нет GUI/игры, а ручной прогон всех экранов после каждого шага дорог.
- Headless-тесты — исполняемая спецификация: агент запускает `dotnet test` и
  получает обратную связь, вместо «кажется, работает».
- Они ловят тихие поломки привязок (`OnPropertyChanged` забыт, подписка потеряна),
  которые не видны при сборке и не всегда видны при ручном клике.

**Чего они не дают:** не проверяют пиксели и игровое поведение. Это остаётся
за пользователем/игрой.

**Цена:** 5–7 UI-тестов (≈200–300 строк) на уже существующем headless-xunit +
2 SelfTest-регрессии. Прогон — секунды. Поддержка дешёвая, если проверять
поведение, а не внутренности.

**Решение по Core-тестам:** отдельный `ChunkBuilder.Core.Tests` (xunit, хост net11.0,
BCL Core; `InternalsVisibleTo` для `BsBuildReader.Read` с параметром лимита) —
**добавлен** (июль–август 2026). Содержимое:
- `OperationRunnerTests` (7): dry-run / fill-ok / missing / locked / stop-on-error /
  continue-on-error / cancel-before-start — C1 (`Cancelled == 0` вне отмены, `Cancelled`
  = оставшиеся при отмене).
- `BsBuildReaderLimitTests` (4): лимит == фактические байты → принимает; лимит − 1 → отклоняет;
  public overload → production limit; константа `MaxUnpackedBytes`.
- `ChunkFilesTests` (5) + `WorldPathsTests` (3) + `FillOperationTests` (2) — контракты
  формата, пути, solid-fill.

Итого: 21 Core-тест, SelfTest `ok`, UI headless 9 — все зелёные.

---

## 7. Разделение по агентам

### Coder (Core)
- R1 (Core-часть), R2, R7 (Core/CLI), SelfTest.
- Не трогает `.axaml`, ViewModels, `Views/**`.
- Не меняет форматы, координаты, русские строки UI.
- Контракты для UI (R2, R7) публикует первым.

### Designer (UI)
- R0 (UI-тесты), R3–R7 (UI).
- Не дублирует бизнес-логику; вызывает Core-контракты из R2/R7.
- Не пишет файловые операции, координатную математику и шум генератора.
- Сохраняет текущий внешний вид и существующие разделы; новый «Генерация» — R7.

### Совместные точки
- R0: coder — SelfTest, designer — headless.
- R1: coder — Core, designer — `AsyncRelayCommand`/`async void`.
- R5: designer вызывает Core-планы; coder не меняет их сигнатуры без согласования.
- R7: coder — `WorldGenerator`/`GenerateOperation`/`RelightOperation`/`Heightmap`/CLI;
  designer — раздел «Генерация» и превью; контракты фиксируются до UI.

---

## 8. Решения пользователя (зафиксировано)

1. UI — визуально **как сейчас**, существующие разделы, включая «Редактор»; новый
   раздел «Генерация» добавляется отдельно (R7).
2. Тесты — **минимальные и только там, где рефакторинг двигает код** (см. §6).
3. CLI-рефакторинг существующих команд — **исключён**; новые `generate`/`relight`
   добавляются в stage13.
4. Приоритет — не важен; главное — меньше багов. Поэтому порядок: тесты → баги →
   структура.
5. Генерация: id из BlockCatalog (Iron=57), формат 5-байтовый, свет в `data`,
   по умолчанию skip, `--overwrite`/`--rebuild`, мягкий лимит 8192 с
   «Пропустить»/«Ограничить» и `--allow-over-limit`; превью — Core heightmap;
   `.vox`/картинки/облака — future.
6. План больше не дублируется в `ChunkBuilder/.opencode/plan/` (каталога нет);
   актуальные файлы — в корневом `.opencode/plan/`.

---

## 9. Definition of Done (для каждого этапа)

- `dotnet build` без ошибок.
- `CHUNK_EDITOR_SELFTEST=1` → `ok`, exit 0.
- `dotnet test` зелёный.
- Headless-критерии этапа выполнены.
- Форматы/координаты/русские строки/внешний вид не изменены (если этап не про это).
- Коммит в `slop` (не `main`), отчёт по формату `AGENTS.md`.
- Статус: `ready-for-game-test` или `blocked`; `done` ставит пользователь.
