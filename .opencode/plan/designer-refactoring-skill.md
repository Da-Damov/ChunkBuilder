# Designer — промпт/скилл на структурный рефакторинг ChunkBuilder (Avalonia UI)

> Роль: **designer**. Область: `ChunkBuilder/src/ChunkBuilder.Ui` (+ `ChunkBuilder.Ui.Tests`).
> Core и CLI не править. Бизнес-логику не дублировать.
> Источник истины — `AGENTS.md` и **текущий UI приложения**.
> Дизайн перенесён и доработан; эталон — текущий UI.
> Форматы/координаты — из Core, не пересчитывать в UI.

## 0. Контекст

UI уже работает, но структура «поплыла»:

- `WorldPickerViewModel` (845) и `EditorViewModel` (578) — почти дословные копии
  редактора контейнеров (≈400 строк VM + ≈100 строк XAML).
- `HomeViewModel` (1115) смешивает операции, превью архива, состояние мира/диапазона
  и содержит два параллельных switch (`RefreshPlan` / `BuildForExecutionAsync`).
- `CreateViewModel` (878) содержит файловые операции (`CopyDirectoryTree`,
  `FindTemplateFolder`, `IsTemplateSourcePath`) — это должно уйти в Core.
- `MainWindowViewModel` (432) — хаб, знающий про все VM; смена мира пишется в 4 VM.
- Три разных обёртки экрана: `BackupViewModel`, `WorldCreatorViewModel`,
  `ImportViewModel`.

Цель — убрать дубли, развязать оболочку, **не меняя внешний вид**.
`FillOperation` остаётся для «Заполнить» в «Мирах»; генератор рельефа — отдельный
раздел «Генерация» (D-R6, stage14, skill `chunk-generator`).

## 1. Жёсткие инварианты

1. UI — только Avalonia-стек; никаких сторонних MVVM/DI-пакетов.
2. В UI нет файловых операций (кроме выбора пути/потока через `IDialogService`).
3. В UI нет координатной математики: HUD/мир — через Core (`HudPoint`, `ChunkSpan`).
4. В UI нет поблочной логики и массивов 32768; генератор/relight — только Core.
5. Русские строки сохранять дословно.
6. `CultureInfo.InvariantCulture` для чисел.
7. **Внешний вид, разделы (включая «Редактор»), темы, переключатели и стиль
   не меняются.** Текущий UI — визуальный эталон.
8. Не ломать `SelfTest` и существующие headless-тесты.

## 2. Задачи

### D-R0. Минимальные headless-тесты (M)

Тесты берём **только там, где рефакторинг реально двигает код**:

- навигация: каждый раздел даёт правильный `CurrentPage`/`PageTitle`;
- открытие мира через текущий shell (валидный/невалидный путь, recent+settings);
  после D-R2 эти же тесты переводятся на `WorldSession`;
- превью Fill/Export/Cut/Copy/Import: непустой текст, ошибки при пустом мире;
- контейнеры: открыть сундук, изменить слот, очистить, сохранить текст таблички
  (fake `IDialogService` + `TestWorld`).

Не тестируем: пиксели/вёрстку, игровое поведение, приватные методы,
каждое свойство каждого VM.

### D-R1. `AsyncRelayCommand` / `async void` (S)

- `Infrastructure/RelayCommand.cs`: `AsyncRelayCommand.Execute` и
  `AsyncRelayCommand<T>.Execute` — `try/catch` + `Action<Exception>? Failed`.
- `MainWindowViewModel.ConfirmClearHistoryAsync`, `ShowToast`;
  `MainWindow.OnWindowDrop`; `ImportView.OnCopyFullSha256Click` — `try/catch`.
- Не менять тексты и поведение, только защита от необработанных исключений.

### D-R2. `WorldSession` (M)

- Ввести `Services/WorldSession`:
  `CurrentPath`, `Open(path)`, `Clear()`, `Changed`, `IsOpen`.
  Внутри: `BlockResolver.CleanPath`, `Directory.Exists`, `RecentWorlds.Add`,
  `Settings.Update(LastWorld)`.
- Внедрить в `HomeViewModel`, `CreateViewModel`, `BackupsViewModel`,
  `WorldPickerViewModel`, `EditorViewModel`, `SettingsViewModel`.
- Удалить `WorldPathChangeRequested` и fan-out в `MainWindowViewModel.SetWorldPath`.
- `SelectWorldCommand`, `OpenWorldRequested`, `LastWorld` — через сессию.

### D-R3. Общий `ContainerEditor` (M)

- «Редактор» **сохраняется** как отдельный раздел; внешний вид не меняется.
- Вынести из `WorldPickerViewModel`/`EditorViewModel` общий
  `ViewModels/Shared/ContainerEditorViewModel` (поля, debounce, drafts, команды, статусы).
- Вынести XAML-блок «Контейнеры в диапазоне» в
  `Views/Controls/ContainerEditorView.axaml`; подключить в обоих экранах
  без изменения разметки/стилей.
- Удалить дубли (≈400 строк VM, ≈100 строк XAML).

### D-R4. `OperationCoordinator` + разбор `HomeViewModel` (L)

- `Services/OperationCoordinator`: **один** switch на операцию,
  `Preview(request)` и `PrepareAsync(request, ct)`.
  Внутри — Core-планы, dry-run, диалоги конфликтов; текст превью из одного места.
- `HomeViewModel` → `OperationWorkspace` (операция, блок, диапазон, файлы, busy,
  `LastReport`) + `ArchivePreviewViewModel`.
- `ImportViewModel` забирает импортное состояние; `WorldPickerViewModel` —
  fill/export/cut/copy.
- Удалить дубли `RefreshPlan`/`BuildForExecutionAsync`; тексты превью и запуска
  должны совпадать.

### D-R5. Оболочка и обёртки (M)

- `ShellStatus` (progress/toast/busy), `NavigationViewModel`.
- Удалить `BackupViewModel` (страница = `BackupsViewModel`).
- `WorldCreatorViewModel` — либо удалить (страница = `CreateViewModel`), либо
  оставить, но зафиксировать один паттерн для всех экранов.
- `ImportViewModel` — либо страница, либо часть `OperationWorkspace`.
- `ShellEventWiring` → `ShellInteractions` (интерфейс) или оставить, но без знания
  о `HomePage`.
- `AppServices` → стабильный `DataServices` + `Changed` (совместно с coder, если
  нужны новые Core-контракты).

### D-R6. Раздел «Генерация» (L)

> **Устарело.** Базовая реализация выполнена. Новая переделка — по
> `.opencode/plan/generation-rework-plan.md`, командам `gen01..gen06` и skill
> `generation-presets` (`ui-flow.md`). Ниже — историческая запись.

- Новый раздел навигации «Генерация» (отдельно от «Миров»); существующие не менять.
- Режимы «Рельеф/Поля/Красивый мир»; параметры и пресеты — данные Core.
- 2D/3D-превью по `Heightmap` из Core; отрисовка Avalonia, без GDI+/F4.
- План create/skip/overwrite/delete, подтверждение rebuild, relight.
- Лимит 8192: «Пропустить»/«Ограничить»; прогресс/отмена/отчёт.
- `.vox`/импорт изображения/облака не добавлять.
- Подробности: `.opencode/command/stage14.md`, skill `chunk-generator`.
- Приёмка: build Desktop/Android, headless-тесты, существующие разделы целы.

## 3. Контракты, которые придут из Core (coder)

- `WorldTemplatesService.IsInsideCatalog(path)` / `ResolveFolder(template)`.
- `WorldTemplateCopyService.BuildDraftPlan(...)` / `CreateDraft(...)`.
- `WorldGenerator`/`GenerateOperation`/`RelightOperation`/`Heightmap`:
  `GenerationMode`, `GenerationRequest`, `GenerationPreset`/`Presets`,
  `GenerationPlan`, `RelightRequest`, `BuildPlan/BuildRelightPlan`, `Run/RunRelight`,
  `SampleHeightmap`.

До их появления **не** писать файловую логику в UI. Если контракта нет —
остановиться и запросить у пользователя/coder.

## 4. Чего не делать

- Не трогать `ChunkBuilder.Core/**` и `ChunkBuilder.Cli/**`.
- Не дублировать бизнес-логику, форматы, координаты, конфликт-политики.
- Не добавлять NuGet/MVVM/DI-фреймворки.
- Не менять `.chunk/.chest/Sign/.bsbuild/мету`.
- Не менять внешний вид и состав существующих разделов; новый «Генерация» — D-R6.
- Не «подгонять» тесты и не удалять проверки.
- Не коммитить в `main`; только `slop`.

## 5. Приёмка

- `dotnet build` без ошибок (включая `net11.0-android`, если затронуто).
- Headless-тесты зелёные; новые тесты покрывают изменённые сценарии.
- Визуальная сверка Desktop/Android: «до/после» идентично.
- Отчёт по формату `AGENTS.md`:
  `0. этап; 1. файлы; 2. что не сделано; 3. статус`.
- Статус: `ready-for-game-test` или `blocked`; «done» ставит пользователь.

## 6. Порядок

`D-R0 → D-R1 → D-R2 → D-R3 → D-R4 → D-R5 → D-R6`.
D-R4 — только после Core-контрактов R2. D-R6 — только после Core-контрактов C-R4
(stage13).
