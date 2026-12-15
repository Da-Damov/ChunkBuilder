---
name: ui-contracts
description: Публичные DTO и сервисные контракты ChunkBuilder.Core для Avalonia UI (бэкапы, недавние миры, сундуки, таблички, настройки, шаблоны, генерация рельефа, пресеты script-first v2, прогресс) + требования портируемости и схема Android. Грузить на этапах 10, 12 и всей работе designer.
---

# UI contracts

> **Целевые контракты.** Блоки про пресеты описывают script-first v2 (skill
> `generation-presets`, `preset-format.md`, план `.opencode/plan/script-first-redesign.md`)
> после этапов SF1..SF6. На 2026-12-13 в коде ещё v1: coder вводит v2 на SF1/SF2,
> designer использует после. Наличие в этом файле — не признак реализации.
> Фактическая база — `roadmap.md` §Статус.

## Правила
HUD/FPS показывают координаты в порядке X, Z, Y (второе значение — мировая Z/глубина,
третье — мировая Y/высота); в файлах и DTO — мир X, Y, Z. Перевод: HUD (sx, sz, sy) → world (sx, sy, sz).
Моды мира: Story = История, Exploring = Творческий (не путать местами).
DTO immutable (record). UI читает через сервисы Core, бизнес-логику не дублирует.
События опциональны. Фильтр ChunkSpan? — null = без фильтра.
Сортировка: бэкапы по дате убыв., миры по LRU, сундуки/таблички по координатам.
Разделы UI (Бэкапы, Настройки/Недавние миры, Создать/Шаблоны, Миры→Сундуки/Таблички,
Генерация) обновляются при смене активного мира и по завершении операции.
Имя мира равно имени папки мира: правка имени переименовывает папку, а не только подпись в списке.
Шаблоны из папки Template доступны только для чтения: правки живут в черновике шаблона и по запросу
пользователя копируются в выбранную папку назначения; исходный шаблон не меняется.
Блоки в UI подписывать через BlockEntry.ToString():
«Русское (Name: …) (Type: …) (ID: …)» — и в «Заполнить», и в редакторе сундуков.
В редакторе контейнеров над полями/столбцами показывать подписи (Блок, Кол-во, data, удаление;
для таблички — Строка 1…4).

## BackupService
record BackupInfo(string OpId, DateTime CreatedUtc, string WorldName, string BackupPath,
    string OperationType, string Status, int FileCount);
List<BackupInfo> ListBackups(string worldName);
BackupInfo? GetBackup(string opId);

## RecentWorldsService
record WorldInfo(string Name, string FullPath, DateTime LastOpenedUtc, bool Exists);
List<WorldInfo> GetRecentWorlds(int maxCount = 10);
event Action<List<WorldInfo>>? RecentWorldsChanged;
Пропавший путь — сообщить, не искать автоматически.

## ChestService / SignService
record ChestInfo(string FilePath, int GlobalX, int GlobalY, int GlobalZ, int ItemCount, bool Valid);
List<ChestInfo> ListChests(string worldRoot, ChunkSpan? filter = null);
record SignInfo(int WorldX, int WorldY, int WorldZ, string Text);
List<SignInfo> ListSigns(string worldRoot, ChunkSpan? filter = null);

## SettingsService
record Settings(List<string> RecentWorlds, string? LastWorld, string? BackupRoot,
    int BackupLimitPerWorld, string DefaultLighting, string DefaultChunkConflict,
    string DefaultChestConflict, int BufferChunks, bool KillLayerEnabled,
    ushort? LastBlockId, byte? LastData, string Language, int GenerationThreads);
Settings GetCurrent(); void Update(Action<Settings> modifier);
event Action<Settings>? SettingsChanged;
Хранение: config/settings.json. Дефолты: BackupLimitPerWorld 20, BufferChunks 5,
DefaultLighting SUN, chunk-conflict replace, chest-conflict skip,
GenerationThreads 0 («Все»).
Хранимые значения DefaultChunkConflict/DefaultChestConflict: replace | skip | ask.
Битый JSON → пересоздать, старый сохранить как .bad. Запись атомарная.

## BsBuildConflictOptions (Core)
record BsBuildConflictOptions(string ChunkConflict, string ChestConflict);
Хранимая политика (settings.json / config / флаги CLI): replace | skip | ask.
План-политика конкретной операции: replace | skip (ask не планируется).
IsStoredPolicy(policy): replace|skip|ask (stored). IsValid(policy): replace|skip (план).
IsAskPolicy(policy): ask (stored). ResolveAsk(stored, fallback): ask → fallback
(без согласия не перезаписываем — безопасный skip); неизвестное → fallback.
BuildPlan: unknown → error «Неизвестная политика конфликта чанков: <policy>.».
Импорт/copy: ask резолвится в план-политику до построения плана; CopyConflictReport несёт
уже разрешённую план-политику (ask → safe skip). Без решений ask = безопасный skip.

## IDialogService (UI)
Task<bool> ConfirmAsync(string title, string message, CancellationToken ct,
    string confirmLabel = "Продолжить", bool danger = false);
/// <summary>Мягкий лимит чанков: «Пропустить» (весь диапазон) или «Ограничить» (первые 8192).</summary>
Task<LimitChoice?> ConfirmLimitAsync(long planned, long limit, CancellationToken ct);
enum LimitChoice { ProcessAll, Limit }
Task ShowReportAsync(OperationReportUi report, CancellationToken ct);
Task<string?> PickFolderAsync(string title, CancellationToken ct);
Task<string?> PickFileAsync(string title, string filterPattern, CancellationToken ct);
Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken ct);
Task<Stream?> PickFileStreamAsync(string title, CancellationToken ct);
Task<Stream?> PickFileStreamAsync(string title, string filterPattern, CancellationToken ct);
Task<Stream?> SaveFileStreamAsync(string suggestedName, CancellationToken ct);
Task<string?> ImportWorldFolderAsync(string title, CancellationToken ct);
Task<Stream?> SaveWorldArchiveStreamAsync(string suggestedName, CancellationToken ct);
Task<string?> CopyFolderToPickedDestinationAsync(string sourceFolder, string suggestedName, CancellationToken ct);
Task<string?> PickWorldAsync(string title, IReadOnlyList<RecentWorldRow> recents, CancellationToken ct);
Task<BsBuildConflictOptions> ConfirmCopyConflictsAsync(CopyConflictReport report,
    BsBuildConflictOptions current, CancellationToken ct);

/// <summary>Выбор объёма ручного бэкапа: текущий диапазон чанков или весь мир.</summary>
Task<BackupScopeChoice?> ConfirmBackupScopeAsync(string worldName, string rangeText, int rangeChunks,
    CancellationToken ct);

/// <summary>Выбор объёма ручного бэкапа: текущий/свой диапазон или весь мир, с миром и диапазоном из диалога.</summary>
Task<BackupScopeChoice?> ConfirmBackupScopeAsync(string worldName, string rangeText, int rangeChunks,
    BackupScopeSelection? selection, IReadOnlyList<RecentWorldRow>? recents, string? currentWorldPath,
    CancellationToken ct);

enum BackupScopeChoice { CurrentRange, CustomRange, WholeWorld }
record BackupScopeSelection(string? WorldPath = null, HudPoint? From = null, HudPoint? To = null);
HudPoint — мирные координаты X,Y,Z; HUD(FPS) (sx, sz, sy) → world (sx, sy, sz).
Выбор связывается с миром/диапазоном из диалога: выбор → BackupScope + ChunkSpan.

## WorldTemplatesService / копирование шаблона
record TemplateInfo(string Name, string Description, string Mode, bool HasKillLayer, int BufferChunks,
    string SourcePath = "");  // папка шаблона в Template/ или "" для описания без папки
List<TemplateInfo> ListTemplates();   // данные шаблонов, не хардкод в UI
OperationPlan BuildPlan(TemplateInfo template, string destinationRoot, bool overwrite = false); // read-only
OperationResult CopyTo(TemplateInfo template, string destinationRoot, bool overwrite = false,
    CancellationToken ct = default, IProgress<OperationProgress>? progress = null, bool dryRun = false);
WorldTransferResult CopyToStream(TemplateInfo template, Stream destination, ...); // SAF
WorldTransferResult CopyFromStream(Stream source, string destinationRoot, bool overwrite = false, ...);
Core-сервис: WorldTemplateCopyService. Папка назначения вне Template/; копирование через
OperationRunner (бэкап + журнал); исходный шаблон не меняется.
Корни: встроенный `Template/` в папке программы + пользовательский
`<data-root>/Template`; каталоги сливаются по имени, пользовательский побеждает
(`WorldTemplatesService.Roots`; `TemplatesRoot` = пользовательский корень для «открыть папку»,
`IsInsideAnyRoot` для проверок пути). `CHUNK_BUILDER_TEMPLATES` остаётся override для разработки.

## WorldRenameService
record WorldRenamePlan(string OldPath, string NewPath, string OldName, string NewName,
    IReadOnlyList<string> Files, IReadOnlyList<string> Warnings, IReadOnlyList<string> Errors) { bool Ok; }
record WorldRenameResult(string OpId, string Status, string OldPath, string NewPath,
    string BackupPath, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings) { bool Ok; }
WorldRenamePlan BuildPlan(string worldPath, string newName);  // read-only
WorldRenameResult Rename(WorldRenamePlan plan, CancellationToken ct = default,
    IProgress<OperationProgress>? progress = null, bool dryRun = false);
Имя мира — имя папки: переименовывается папка; полный бэкап до Directory.Move, lock и журнал
в data/. dry-run ничего не пишет. RecentWorlds и LastWorld обновляются, если сервисы переданы
в конструктор.

## OperationRunner
record OperationProgress(int TotalFiles, int DoneFiles, string CurrentFile);
record OperationResult(string OpId, string Status, string BackupPath,
    List<string> Errors, List<string> Warnings);
record OperationPlan(/* границы в блоках и HUD, число чанков,
    create[]/overwrite[]/delete[]/skip[], warnings[] */);
event Action<OperationProgress>? ProgressChanged;
event Action<OperationResult>? OperationCompleted;
OperationPlan — единый контракт превью для UI.

## WorldGeneratorService (генерация рельефа)
enum GenerationMode { Terrain, Fields, Beautiful }
record GenerationPreset(string Name, GenerationRequest Values);
record GenerationRequest(GenerationMode Mode, ChunkSpan Span, int Seed,
    int BaseHeight, int Amplitude, double Frequency, int FadeWidth, int FlatHeight,
    int WaterLevel, int RiverDepth, int CoalPercent, int IronPercent, int GoldPercent,
    bool Waterfalls, byte SunLevel, bool OverwriteExisting = false, bool DeleteExisting = false);
record Heightmap(int OriginX, int OriginZ, int Width, int Depth, int MinY, int MaxY,
    int WaterLevel, IReadOnlyList<int> SurfaceY, IReadOnlyList<ushort> TopBlockId,
    bool WaterLevelTint = true); // false у скриптового превью: нет глобального уровня моря
record GenerationPlan(OperationPlan Operation, long TotalChunks, long CreateCount,
    long OverwriteCount, long DeleteCount, long SkipCount, bool Limited, int Limit,
    Heightmap Preview, IReadOnlyList<string> Warnings);
record RelightRequest(ChunkSpan Span, byte SunLevel, int Limit = 8192, bool AllowOverLimit = false);
IReadOnlyList<GenerationPreset> Presets { get; }   // данные, не хардкод в UI
GenerationPlan BuildPlan(string worldRoot, GenerationRequest request);        // read-only
GenerationPlan BuildRelightPlan(string worldRoot, RelightRequest request);   // read-only
OperationResult Run(GenerationPlan plan, CancellationToken ct = default,
    IProgress<OperationProgress>? progress = null, bool dryRun = false);
OperationResult RunRelight(GenerationPlan plan, CancellationToken ct = default,
    IProgress<OperationProgress>? progress = null, bool dryRun = false);
Heightmap SampleHeightmap(string worldRoot, GenerationRequest request, int step = 1); // read-only
OperationPlan.Type = Generate | Relight.

Правила UI:
- «Генерация» — отдельный раздел; «Заполнить» в «Мирах» остаётся `FillOperation`.
- Режимы: Рельеф (Terrain), Поля (Fields; Amplitude=0), Красивый мир (Beautiful).
  Пресеты — только Beautiful, значения из `Presets`.
- generate по умолчанию skip; `OverwriteExisting` — overwrite; `DeleteExisting` — rebuild
  (delete+create; отдельное опасное подтверждение). Только `.chunk`; chest/Sign не трогать.
- Лимит: `Limit = 8192`. Если `Span.Count > Limit`:
  «Пропустить» → `AllowOverLimit = true`; «Ограничить» → в план первые `Limit` чанков
  в порядке `span.Enumerate()` (X→Z→Y), исходный Span остаётся для fade; `Limited = true`.
- `Heightmap` — та же формула поверхности, что генерация; UI рисует 2D/3D сам
  (Avalonia `WriteableBitmap`/`DrawingContext`), без GDI+/System.Drawing и без F3/F4.
- `relight` перепаковывает только `bs-code-5`; md-4/unknown и `id > 500` — skip+warning.
- `.vox`, импорт изображения, облака — не добавлять (future).
- UI не читает/не пишет `.chunk` сам; всё через сервисы Core.

## Пресеты генерации (script-first v2)

Полные контракты и схема: skill `generation-presets` (`preset-format.md`,
`ui-flow.md`), план `.opencode/plan/script-first-redesign.md`.

Слой = папка; `preset.json` — тонкий индекс; `layer.json` — шаги слоя;
`shared/` — общие ассеты. `WorldGenerator`/`GenerateOperation` пресетами НЕ
вызываются.

DTO:

```csharp
record PresetEntry(string Id, string Name, string Description,
    IReadOnlyList<string> Tags, PresetSource Source, string FolderPath,
    int SchemaVersion, string? ShadowedBy, bool IsBroken, bool IsLegacyV1,
    IReadOnlyList<PresetDiagnostic> Diagnostics);
record PresetDraftInfo(string Id, string Name, string FolderPath,
    DateTime LastWriteUtc, bool IsEmpty, bool IsBroken,
    IReadOnlyList<PresetDiagnostic> Diagnostics);
record PresetDiagnostic(string Code, PresetSeverity Severity, string Message,
    string Path, int Line, int Column);

record PresetManifest(int SchemaVersion, string Id, string Name, string Description,
    string Author, IReadOnlyList<string> Tags, string? Icon, int Seed, int DefaultLight,
    IReadOnlyList<string> Layers, PresetRunSettings Run);
record PresetLayerFile(int SchemaVersion, string Id, string Name, bool Enabled,
    string Group, string? Color, IReadOnlyList<PresetLayerStep> Steps,
    IReadOnlyList<string> DisabledBuilds);
record PresetLayerStep(string Id, string Name, bool Enabled, string Script,
    string? Generator, IReadOnlyDictionary<string, object?> Parameters);
record PresetRunSettings(bool Overwrite = true, string Backup = "touched");
```

- `PresetManifest.Layers` — относительные пути папок слоёв в порядке исполнения.
- `PresetLayerStep.Script` — `scripts/...` слоя или `shared/scripts/...`.
- `PresetLayerFile.Group/Color` — визуальные, не влияют на исполнение.
- Нет `PresetNode`/`TerrainPresetSettings`/`BuildPlacement` в v2.

Сервисы:

```csharp
PresetCatalog (Refresh/Load)
PresetService (Load/Save/Duplicate/Delete/ListFiles/Exists/ImportBuild/
    ImportScript/ImportFolder/ImportArchive/Export/ListDrafts/LoadDraft/
    SaveDraft/DeleteDraft/ForkToDraft/PromoteDraft/NameExists/FreeName/FreeId)
PresetCompiler.Compile(presetRoot, manifest) → PresetProgram
PresetPreview.Run(...), BsBuildPreview.Run(...) → Heightmap
PresetOperation.BuildPlan/Run
```

- `PresetProgram.Layers[]` — `LayerProgram{ LayerId, LayerName, FolderPath,
  ScriptProgram }`.
- Компиляция слоя — `ScriptCompileOptions{ LayerRoot, SharedRoot, Recipe }`;
  межслойные ссылки запрещены.
- Черновики — `.draft/<id>/` (полная папка: `preset.json`, `layers/`, `shared/`,
  `schemas/`); несколько одновременно; `ForkToDraft`/`PromoteDraft`.
- `PresetRunOptions`: `Seed/DefaultLight` (null = из пресета), `Threads` (0 =
  «Все»), `OverwriteExisting`, `Limit`, `Backup`. `DeleteExisting/rebuild` в
  script-first не поддерживается.
- v1-пресет → `IsLegacyV1=true`, `preset-v1-legacy`, read-only.

ViewModel-контракты (designer): GenerationViewModel, PresetPickerViewModel,
PresetEditorViewModel (мастер-деталь), LayerInspectorViewModel,
ScriptPreviewViewModel, ChunkRangeViewModel. Браузера пресетов и текстового
редактора `.cubic` нет.

PresetWorkspace (UI): обвязка над PresetService для импорта папки/архива с
конфликтом id, переноса черновика, экспорта через SAF.

UiPreferences: PreviewChunkSize (2/4/8/16/32; `1` → `2`; 4 на десктопе, 2 на
Android), PreviewStep (0 = «Авто», иначе 1..1024), Preview3D.

IDialogService: ImportPresetFolderAsync, PickPresetArchiveAsync,
SavePresetArchiveStreamAsync, PickBuildFileAsync, PickCubicFileAsync,
ConfirmPresetConflictAsync, RenamePresetAsync(currentName, suggestedName, ct) →
string? (null = «Отмена»), ConfirmExternalChangeAsync(file, ct) →
Reload | KeepMine.

Settings: GenerationThreads (0 = «Все» = Environment.ProcessorCount, иначе 1..CPU;
Android ≤ 4). Селектор «Все / 1 / … / CPU» в «Запуске»/«Настройках»; передаётся
в `PresetRunOptions.Threads`.

Android: встроенные `Presets/`/`Template/` в APK assets; при первом старте
распаковка в приватный каталог, корень через `CHUNK_BUILDER_BUNDLED_ROOT`; UI
read-only для кода, без watcher.

«Осветить» — в «Мирах»: OperationKind.Relight, OperationType.Relight, SunLevel
0..15, ConfirmLimitAsync. `RelightOperation` не меняется.

`WorldGeneratorService`/`GenerationRequest` остаются для «Миров» и CLI
`generate`; раздел «Генерация» их не использует.

## Портируемость
Core: только BCL, Path.Combine, без Windows API, без хардкода разделителей и регистра.
.bsbuild import/export и WorldTransfer — перегрузки через Stream (работать без локального пути).
WorldTransfer: pack мира в zip-поток / unpack из zip-потока.
Android-схема: UI через SAF копирует мир в приватный каталог (WorldTransfer) → Core работает
с путём → UI выгружает обратно. Прямой доступ к файлам игры на Android не гарантирован.
UI/APK — зона designer, не coder.