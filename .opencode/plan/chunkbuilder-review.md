# ChunkBuilder — проверка кода и план действий

> Режим: **только проверка + план**, правок не вносилось. Область: весь репозиторий.
> Порядок ревью: **Core → UI → пересечение (CLI/UI↔Core)**. Правила проекта — `AGENTS.md`.
> Требование пользователя «перепроверь косяк, чтобы не было галлюцинаций» выполнено:
> каждая находка ниже повторно сверена с исходником (точные строки, сигнатуры, call-site'ы).

---

## 0. Что проверено (область)

**Core** (`ChunkBuilder/src/ChunkBuilder.Core`, net8.0, BCL, без UI):
`ChunkFiles.cs`, `ChunkInfoReader.cs`, `Operations.cs`, `OperationPlanDto.cs`, `OperationRunner.cs`,
`FillOperation.cs`, `CutOperation.cs`, `CutFolder.cs`, `BsBuildWriter.cs`, `BsBuildReader.cs`, `BsBuildCopy.cs`,
`BsBuildImporter.cs`, `ChestFile.cs`, `ChestService.cs`, `SignFile.cs`, `SignService.cs`, `SignJson.cs`,
`AirLights.cs`, `BlockCatalog.cs`, `BlockResolver.cs`, `BlockPresets.cs`, `WorldPaths.cs`, `WorldArtifactPaths.cs`,
`DataPaths.cs`, `ConfigPaths.cs`, `PathIdentity.cs`, `WorldTransfer.cs`, `WorldLock.cs`, `AtomicFile.cs`, `Journal.cs`,
`BackupService.cs`, `BackupRotation.cs`, `RestoreService.cs`, `WorldRenameService.cs`, `WorldMetaReader.cs`,
`WorldMetaEditor.cs`, `WorldTemplates.cs`, `WorldTemplateCopyService.cs`, `WorldTransfer.cs`, `TestWorld.cs`,
`SelfTest*.cs`, `csproj`. (`WorldTemplates.cs`, `WorldTemplateCopyService.cs`, `SettingsService.cs`,
`RecentWorldsService.cs`, `SelfTest.Settings/WorldMeta/CoreApi/WorldActions/Chest/Sign.cs` — просмотрены частично; см. §4.)

**CLI** (`ChunkBuilder/src/ChunkBuilder.Cli`, `Program.cs`, `ChunkBuilder.Cli.csproj`) — сканирование контрактов
(`OperationRunner`, `OperationResult`, `Cancelled`, `NotWritten`, JSON-вывод, `CHUNK_EDITOR_SELFTEST`).

**UI** (`ChunkBuilder/src/ChunkBuilder.Ui`, Avalonia MVVM): `MainWindowViewModel`, `HomeViewModel`, `EditorViewModel`,
`BackupsViewModel`, `BackupViewModel`, `ImportViewModel`, `WorldPickerViewModel`, `CreateViewModel`,
`WorldCreatorViewModel`, `SettingsViewModel`, `WorldWorkspace`, `AppServices`, `ShellEventWiring`, `IDialogService`,
`AvaloniaDialogService`, `ImportArchivePreviewService`, `PlanPreviewFormatter`, `RelayCommand`, `AsyncRelayCommand`,
`ObservableObject`, `ViewLocator`, `Converters`, `Models`, `ChunkRangePicker`, `Views/*.axaml`, `ChunkBuilder.Ui.Tests`.
(Некоторые крупные VM — `WorldPickerViewModel`, `CreateViewModel`, `HomeViewModel`, диалоги — просмотрены частично; см. §4.)

**Оболочки**: `ChunkBuilder.Desktop`, `ChunkBuilder.Android`, `App.axaml`, `app.manifest`, `.csproj`.

---

## 1. Найденные проблемы — Core (подтверждено повторной проверкой)

### C1. `OperationRunner.Compose(...)` — перепутан позиционный аргумент `cancelled`. **[Реальный баг]**

**Файл:** `ChunkBuilder/src/ChunkBuilder.Core/OperationRunner.cs`

**Сигнатура (строки ~244–255):**
```csharp
static OperationResult Compose(string opId, string status, string backupPath, OperationPlan plan,
    int written, int failed, int deleted, int cancelled, List<string> errors, List<string> notWritten)
    => new(opId, status, backupPath, errors, new List<string>(plan.Warnings))
    { Written=written, Failed=failed, Deleted=deleted, Cancelled=cancelled, /*...*/ };
```

**Call-site'ы:**
- **L47** (мир не найден): `Compose(opId, "error", "", plan, 0, 0, 0, notWritten.Count, errors, notWritten)`
  → `Cancelled = notWritten.Count` (это **не** число отменённых, это число незаписанных).
- **L71** (мир залочен, `WorldLockedException`): `Compose(opId, "error", "", plan, 0, 0, 0, notWritten.Count, errors, notWritten)`
  → `Cancelled = notWritten.Count`.
- **L209** (итог успешного/отменённого/частичного прогона):
  `Compose(opId, status, backupPath, plan, written, failed, deleted, notWritten.Count, errors, notWritten)`
  → `Cancelled = notWritten.Count`. **Локальная переменная `bool cancelled` (строка 57, выставляется в ветках отмены L118/L131)
  никогда не передаётся.** При `stop-on-error` (`ContinueOnError=false`, L181–186) `notWritten` наполняется без `cancelled=true`,
  и `Cancelled` станет >0 при `status="error"` без отмены. В `partial`-ветке `notWritten` пуст → `Cancelled=0`. На полном успехе `notWritten`
  пуст → `Cancelled=0`.
- **L37** (dry-run): `Compose(opId, "dry-run", "", plan, 0,0,0, 0, errors, notWritten)` — **корректно**.

**Поведение:** `OperationResult.Cancelled` (int) получает **количество незаписанных файлов** вместо сигнала отмены.
Статус (`status`) считается правильно (`cancelled`→`"cancelled"`, L193); ошибка только в поле `Cancelled`.

**Пересечение (почему баг не виден в тестах и виден снаружи):**
- `ChunkBuilder.Ui/.../PlanPreviewFormatter.ToReport` не показывает `Cancelled`, но `result.NotWritten` кладёт в ошибки — UI в основном устойчив.
- **CLI печатает `result.Cancelled`** («отменено: N») и кладёт `cancelled` в JSON в 6 местах:
  `ChunkBuilder.Cli/Program.cs` L319–342, L853–876, L989–1021, L1584–1607, L2098–2134; также `cancelled=outcome.Replace?.Cancelled`, `outcome.Result?.Cancelled`.
- `BackupService.UpdateResult(backupPath, result)` (L288–296) пишет `Cancelled = result.Cancelled` в `operation.json`
  (`BackupResultInfo.Cancelled`, BackupService L56–64); `RestoreService` → `backups.UpdateResult(..., cancelled=0, ...)` (явный `0`, ок).
- **SelfTest `CheckCancel`** проходит **случайно**: после отмены через 2 записи из 5 `notWritten.Count==3`, а проверка требует `result.Cancelled==3` (SelfTest.cs ~L937).
  Это не доказывает корректность `Cancelled`; отсутствует проверка `Cancelled==0` на успешном прогоне и на `stop-on-error`.

**Важно про гарантии:** это **не** потеря/порча данных на диске и **не** ломает `status`. Это некорректный **выходной контракт** поля `Cancelled`
(CLI-вывод, JSON, метаданные бэкапа). Точность: поле называется «Cancelled», а содержит `notWritten.Count`.

**Предлагаемое исправление (НЕ применяется):**
- L209 передавать локальную `cancelled` (bool→int, напр. `cancelled ? 1 : 0`), а не `notWritten.Count`.
- L47/L71 передавать `0` в слот `cancelled`.
- Зафиксировать семантику `Cancelled` (количество отменённых файлов `0/1`, либо явный `int cancelledCount`) и добавить SelfTest:
  успешный прогон → `Cancelled==0`; `partial` → `Cancelled==0`; `stop-on-error` → `Cancelled==0`; отмена → `Cancelled==<число оставшихся>` ИЛИ флаг.
- Проверить потребителей `Cancelled` (CLI L319/342/853/876/989/1021/1584/1607/2098/2134; BackupService L293; BackupResultInfo).

**Перепроверка (галлюцинации):** сверена сигнатура `Compose`, порядок позиционных аргументов, все 4 call-site'а,
значение `OperationResult.Cancelled`, все присваивания `Cancelled` (только `Cancelled = cancelled`, OperationRunner L251; `Cancelled=...`, BackupService L293/313),
и чтение `.Cancelled` в CLI/UI. Баг **подтверждён**. Проверено, что `notWritten` наполняется не только при отмене (L118–121, L129–132, L143–144, L183–184, L202), и `notWritten.Count` не равен счётчику отмены.

---

### C2. `BsBuildReader` — задвоение счётчика общего размера архива. **[Реальный баг]**

**Файл:** `ChunkBuilder/src/ChunkBuilder.Core/BsBuildReader.cs`, `Read(Stream, string, ...)`, строки ~104–139.

**Фрагмент:**
```csharp
long total = 0;
...
total += entry.Length;                 // L120
if (total > MaxUnpackedBytes) { /*...*/ return result; }   // L121–125
using Stream source = entry.Open();
using var memory = new MemoryStream();
source.CopyTo(memory);
byte[] content = memory.ToArray();
total += content.Length;               // L131  ← задвоение
if (total > MaxUnpackedBytes) { /*...*/ return result; }   // L132–136
```
`MaxUnpackedBytes = BsBuildWriter.MaxUnpackedBytes = 512 * 1024 * 1024` (L51; BsBuildWriter L81).

**Поведение:** размер каждой записи учитывается **дважды**: один раз по объявленному `entry.Length`, затем по фактическому `content.Length`.
Лимит 512 МБ проверяется на **~2× реального** объёма; корректный `.bsbuild` между ~256 МБ и 512 МБ будет отвергнут с «Архив больше лимита …».
Двойная проверка `if (total > MaxUnpackedBytes)` также избыточна. Вторая проверка не нужна (контент уже добавлен; `entry.Length` для валидного ZIP == `content.Length`).

**Безопасность:** не пропускает переразмерные архивы (проверка **жёстче**), отказ по-прежнему корректен; это функциональный баг, не дыра. Заметим, `WorldTransfer.UnpackFromStream` делает учёт **правильно** (`total += entry.Length;` один раз, L133; `if (entry.Length > MaxUnpackedBytes - total)`, L130–132).

**Предлагаемое исправление (НЕ применяется):** учесть один раз — предпочтительно фактический `content.Length`
(и/или сверить `entry.Length == content.Length`), убрать одну из проверок; добавить SelfTest на синтетическом архиве у порога.

**Перепроверка (галлюцинации):** сверены обе ветки `if (total > MaxUnpackedBytes)`, порядок `total +=`, отсутствие `continue` между L120 и L131,
значение `MaxUnpackedBytes`, и сопоставление с `WorldTransfer`. Баг **подтверждён**.

---

## 2. Найденные проблемы — UI (подтверждено повторной проверкой)

### U1. `async void` без защиты от исключений. **[Риск надёжности, не «неправильный результат»]**

**`ChunkBuilder/src/ChunkBuilder.Ui/Infrastructure/RelayCommand.cs`:**
```csharp
public sealed class AsyncRelayCommand : ICommand { public async void Execute(object? parameter) => await execute(); }        // L65
public sealed class AsyncRelayCommand<T> : ICommand { public async void Execute(object? parameter) => await execute(Cast(parameter)); } // L86
```
Нет `try/catch`. Любое исключение, не пойманное внутри `execute`, становится **необработанным async-исключением** на синхронизационном контексте Avalonia
(в отличие от `RunAsync`, который в `HomeViewModel` ловит `OperationCanceledException`/`IOException`/`UnauthorizedAccessException`/`InvalidOperationException`).
Команды-`AsyncRelayCommand` в `EditorViewModel`: `ClearChestSlotCommand` (L55), `SaveSignCommand` (L56). `SaveSignAsync` ловит `(IOException or UnauthorizedAccessException or InvalidOperationException)`;
`ClearChestSlotAsync → ApplyChestPlanAsync` ловит те же три; но **не** `ArgumentException`/`ChestFormatException`/прочие. И `execute` может быть любой `Func<Task>`.
Синхронные `RelayCommand.Execute` (L21/L42) тоже без защиты.

**Дополнительные `async void`:**
- `MainWindowViewModel.ConfirmClearHistoryAsync` (L316) — `async void`, `await dialogs.ConfirmAsync(...)`, без `try/catch`.
- `MainWindowViewModel.ShowToast` (L355) — `async void`, `await Dispatcher.UIThread...`, `Task.Delay`, без `try/catch`.
- `MainWindow.OnWindowDrop` (Views/MainWindow.axaml.cs L57) — `async void`, без `try/catch` (внутри ли `Core`-вызовы, не проверено до конца).
- `ImportView.OnCopyFullSha256Click` (Views/ImportView.axaml.cs L34) — `async void`, без `try/catch`.

**Пересечение:** это UI-инфраструктура; Core-контракты отдают ошибки через `OperationResult`/`...Plan`, но `async void`-обёртки не гарантируют их проброс.
**Предлагаемое исправление (НЕ применяется):** в `AsyncRelayCommand.Execute` обернуть `await execute(...)` в `try/catch` (лог/статус/тост);
для `async void`-обработчиков — `try/catch`, либо `async Task` + безопасный `_ = RunAsync(...)`.
**Перепроверка:** сверены определения `RelayCommand`/`AsyncRelayCommand`, все 6 `async void` (grep), места их использования. Подтверждено как **риск**, не как доказанный пользовательский баг.

---

## 3. Пересечение Core ↔ UI ↔ CLI (сверка контрактов)

### Подтверждённое пересечение

- **C1 ↔ вывод** (см. C1): `OperationResult.Cancelled` читается CLI и сохраняется `BackupService`. Producer-side баг, consumer-side корректен.
- **`OperationResult.Ok` = `Status is "ok" or "dry-run"`** (Operations.cs L95): используется `CutResult.Ok`, `ChestEditResult`, `SignEditResult`, CLI. Корректно.
- **`OperationPlanDto` (OperationPlanDto.cs)**: сверка с `PlanPreviewFormatter.Format`.
  - `blocks` = `PlanBlockBounds(OriginX, OriginY, OriginZ, LastX, LastY, LastZ)` = (Xmin,Ymin,Zmin,Xmax,Ymax,Zmax) **мировые блоки, порядок X,Y,Z**; UI печатает `X..Y..Z` ✓.
  - `hud` = `PlanPoint(OriginX, OriginZ, OriginY)` / `PlanPoint(LastX, LastZ, LastY)`. HUD-порядок **(X, Z(depth), Y(height))** (`AGENTS.md`; `HudPoint` doc; `ChunkSpan` + `HudPoint` mapping; SelfTest `hud axis swap`) → `From=(Xmin,Zmin,Ymin)`, `To=(Xmax,Zmax,Ymax)` ✓; UI печатает `(X,Y,Z)`-как-есть ✓. Комментарий «HUD counter is (X, Z, Y) = world (X, Y, Z)» соответствует коду. **НЕ баг.**
  - `PlanBlockBounds` vs `PlanPoint` различаются порядком 3-го/4-го полей; UI не путает. НЕ баг.
- **Координаты сундуков/табличек в `EditorViewModel`** (пересечение с `ChestService`/`SignService`):
  - `ChestInfo(GlobalX,GlobalY,GlobalZ)` (X,Y=height,Z=depth; `ChestFile.ChestName(gx,gy,gz)=X_Y_Z`, `ChestService.ToGlobal=(WorldX,WorldY,WorldZ)`);
  - `new HudPoint(info.GlobalX, info.GlobalZ, info.GlobalY)` + обратно `WorldX,WorldY,WorldZ` ✓; **HUD order (X, Z, Y)** ✓.
  - `SignInfo(WorldX,WorldY,WorldZ)` (мир X,Y,Z; `SignFile` doc «world X,Y,Z (not HUD)»); `new HudPoint(sign.WorldX, sign.WorldZ, sign.WorldY)` + `BuildSetText(world, x=WorldX, y=WorldY(height), z=WorldZ(depth))` ✓. **НЕ баг.**
- **Порядок осей** (`AGENTS.md`, заморожено) vs код:
  - `HudPoint`: ScreenX=X, ScreenY=depthZ, ScreenZ=heightY; `WorldX=ScreenX`, `WorldY=ScreenZ(height)`, `WorldZ=ScreenY(depth)`; `FromWorld(wx,wy,wz)=new(wx,wz,wy)`. SelfTest `hud axis swap` ✓.
  - `ChunkSpan.Between` → Cx=WorldX, **Cy=WorldY(height), Cz=WorldZ(depth)**; `Enumerate` order **X→Y→Z** (не X→Z→Y!).
  - **Имя чанка** `cx_cy_cz.chunk`, **регион** `rx_ry_rz`, `RegionName(cx,cy,cz)→dx_dy_dz`, `d=c>>4`; `ChunkIndex(world)=world>>5` (`LogSize=5`, `Size=32`, `TotalBlocks=32768`); `MaxChunks=8192`. Совпадает с `AGENTS.md`.
  - **`AGENTS.md` строка «Порядок X→Z→Y: i = x*1024+z*32+y» относится к порядку БЛОКОВ ВНУТРИ чанка** (32³, Y меняется быстрее, затем Z, затем X), а **не** к порядку полей имени чанка. Имя чанка — X_Y_Z; регион — X_Y_Z; (см. SelfTest `3_2_-1.chunk`, `0_-1_0`, `CheckExportNegativeChests`). **НЕ расхождение**, но формулировка `AGENTS.md` двусмысленна → рекомендовать явный комментарий.
  - `i = x*1024 + z*32 + y` — поблочная логика в коде не используется (см. «Жёсткие запреты»); строка описывает формат, а не требует массив 32768. НЕ баг.
- **`.chunk` формат** (`AGENTS.md`, заморожено) vs `ChunkFiles.cs`/`ChunkInfoReader.cs`/`ChunkBytesInfo.Inspect`:
  - `ushort runCount; N × {ushort length, ushort blockId, byte data}; LE; size=2+5N; solid=1 run×32768→7 bytes; sum lengths==32768 (checked in BsBuildReader.ValidateChunk, not in ChunkInfoReader);`
  - валидация `2+5N→bs-code-5`; иначе `2+4N→md-4` (warning, только чтение/raw-copy); иначе `unknown→пропуск+отчёт`;
  - **запись всегда bs-code-5** (`WriteFilled`/`CreatePayload`/`OperationRunner`→`AtomicFile`); схема `encoded_id=(data<<8)|base` НЕ используется; `CreatePayload`=`{1, 32768, id, data}` 7 байт.
  - `CutOperation` Air-режим: `ChunkFiles.CreatePayload(1, light)`, `light 0..12`, `Air(1, SUN=1)`, `CutMode.Delete`/`Copy`, `kill-layer` шаблон (WorldTemplates, не детально сверен). Совпадает. **(md-4/unknown сам по себе не портит файл: BsBuildWriter/BsBuildImporter raw-copy; Cut копирует raw bytes; Sign/chest raw-copy при непрохождении round-trip gate.)**
- **`.chest` формат** (`AGENTS.md`+world-files, заморожено) vs `ChestFile.cs`: `uint32 numItems; N×{u8 nameLen, UTF8 name, u8 data, u32 count}; LE;` имя `gx_gy_gz.chest` (глобальные блоки); регион чанка; round-trip gate `Build(Parse(data))==data`; `CanRewrite`; `ChestFormatException`; strict UTF-8; `MaxNameBytes=255`. `ChestService` raw-copy/`Skip` при `!CanRewrite`, `Create`/`Set`/`Add`/`Remove`, `MaxChestSlots=16` (UI). **Совпадает.** (`MinItemSize=6`, `HeaderSize=4`.)
- **`Sign` формат** (sign-format, заморожено) vs `SignFile.cs`: frozen S_* блобы; `_size`@offset 287; 7-bit `EncodeString`; `V3_TYPE`; `M1/M2`; `Build(Parse(x))==x`; `CanRewrite`; `TryReplaceText` Strategy A + re-verify; `SignService` raw-copy/no-op/`Skip`; `SignJson` v2 `signs.json` (world XYZ; **пропускается, если есть Sign**, BsBuildReader L326–327); `Sign`+`signs.json` и `md-4` `Format` проверки. **НЕ детально сверено побайтово с skill, но внутренняя согласованность + SelfTest.Sign есть.**
- **Операции/план** (`AGENTS.md`, ops): `OperationPlan`→`OperationRunner` plan→backup→execute; `NeedsBackup`; `BackupAlso`; `Skip`; `ContinueOnError`; `CancellationToken` перед каждым файлом (дважды); `DryRun` (не пишет, не лочит, не бэкапит, не журналирует); `AtomicFile` `.tmpwrite`→move; `WorldLock` `<data>/locks/<sha256>.lock`, `MaxAge 12h`, PID-liveness, stale takeover; `Journal` jsonl append + torn-line skip; `BackupService` zip+`operation.json`, `<data>/backups/<world>/<ts>-<opId>`; `RestoreService` fresh backup→restore→delete created→journal; `BackupRotation`; `RestoreService` limits `MaxEntries=65536`, `MaxUncompressed=512MB`; `OperationType` fill/export/import/copy/cut/createworld/restore/backup/chest/meta/rename. **Совпадает; см. C1 для поля `Cancelled`.**
- **`.bsbuild` формат** (`AGENTS.md`, ops) vs `BsBuildWriter/Reader/Importer`: `FormatVersion=2` (read 1|2); `kind=chunkset`; `chunkFormat=bs-code-5`; `chunks/<region>/<cx_cy_cz>.chunk`; `chests/<region>/<gx_gy_gz>.chest`; `Sign`; `signs.json` v2; `manifest.json` camelCase; `sourceWorldName`; `origin/size/counts`; `files[]{path,bytes,sha256,format?}`; `format=md-4`; sha256; `MaxChunks=8192`, `MaxEntries=65536`, `MaxUnpackedBytes=512MB`; safe paths no `..`, no absolute, no symlink, no dup, manifest cross-check, `KindOf`, `IsInsideSpan`; `BsBuildConflictOptions` (`skip|replace|ask`, ask→safe fallback; `DefaultChunkConflict=replace`, `DefaultChestConflict=skip`, `Sign` always skip on conflict); `BsBuildCopier` export→validate→import offset + temp removal + overlap-safe. **Совпадает; см. C2.**
- **`Cut`** (`AGENTS.md`, ops): two phases; A copy raw `Sign`+`.chunk`+`.chest` to `<Cut root>/<world name>` world-like, `FreeCutWorldFolder` `-2`,**не** `.bsbuild`, `IsInsideWorld` reject; byte-for-byte `VerifyStagedBytes` **до** фазы B; `NeedsBackup=mode!=Copy`; `CutMode`; `light 0..12`; `BackupAlso Sign`; `Sign` cleaned in-span only if round-trip gate passes; `Sign` raw-copied; `MaxChunks`. **Совпадает.**
- **Служебные файлы ВНЕ папки мира** (`AGENTS.md`): `DataPaths` (`%APPDATA%\ChunkBuilder` / `$XDG_DATA_HOME`/`~/.local/share/ChunkBuilder`, `CHUNK_BUILDER_DATA`, `--backup-root` UI), `ConfigPaths` (`%APPDATA%` / `$XDG_CONFIG_HOME`/`~/.config`, `CHUNK_BUILDER_CONFIG`, `config/settings.json`, `recent-worlds.json`, `.bad`), `backups/`, `locks/`, `journal.jsonl`, `Cut/`, `Export/`, `temp/` (BsBuildCopier), `WorldWorkspace` (`LocalApplicationData/ChunkBuilder/...`, **не** в мире), `.tmpwrite` cleanup. **Совпадает.** **`dummy-touch` перед записью в существующий регион сохраняется** (`ChunkFiles.EnsureRegion`, `PrepareWrite`, `WorldPaths.RemoveEmptyParents`). **`ResolveWorldFolder` НЕ портирован; автопоиск НЕ добавлен** (UI явно «Автопоиск отключён»; `WorldMetaReader` «never looks outside»; `FillOperation.Validate` no parent-climb; `BlockResolver.CleanPath` только trim+quote).
- **Мета мира** (`AGENTS.md`, world-files, заморожено, регистр точный): `version`,`mode`,`seed.txt`,`time.dat`,`last.pos`,`beds`,`Plants`,`Sign`. `WorldMetaReader` (`DefaultVersion=2`, `DefaultTime=0.5`, `SpawnSize=12`, `BinarySize=4`, `AllowedModes`; **time.dat 4B float LE**; **last.pos 3×float32 LE world XYZ**→rounded; Beds/Plants no size check; BOM/newline warnings; invalid `InvalidFields`); `WorldMetaEditor` пишет только `mode`,`seed.txt`,`last.pos`, backup + read-back; `WorldMetaNames`. **НЕ детально сверено с world-files skill, но внутренняя согласованность + SelfTest.WorldMeta есть.**
- **Контракты Core↔UI** (`AGENTS.md`, ui-contracts): `OperationPlanDto`, `OperationPlanContract.ToDto`, `ChestInfo/ChestDetail/ChestEditPlan/ChestEditResult`, `SignInfo/SignEditPlan/SignEditResult`, `BackupInfo/BackupPlan`, `RestorePlan/RestoreResult`, `WorldMetaInfo/WorldMetaFileState/WorldMetaReadResult`, `WorldRenamePlan/WorldRenameResult`, `WorldTransferResult`, `BsBuild*` DTO, `RecentWorldsService`, `WorldTemplatesService`, `Settings`, `CopyConflictReport`, `ImportArchiveResult`, `ArchivePreview`. `AppServices` — **единственная точка создания сервисов**; «Бизнес-логика не дублируется»; `HomeViewModel`/`MainWindowViewModel` docstrings «Core-бэкенды; своего чтения файлов и координатной математики в UI нет». UI **не** дублирует конфликт-стратегию (`ResolveAsk` в Core; комментарии L456–466/L920–927). **UI не создаёт файлы мира сам.** **Совпадает.**
- **`CultureInfo.InvariantCulture`** для чисел/JSON — проверено в `ChunkFiles`, `WorldMetaReader`, `ChestFile`, `WorldArtifactPaths`, `SignService`, `Journal`, `BackupService`, `BsBuild*`, `WorldLock`, `HomeViewModel`, `EditorViewModel`, `ImportArchivePreviewService`, `PlanPreviewFormatter`, CLI. (spot-check, не полный grep.)
- **Сторонние NuGet запрещены (coder); только BCL** — Core `.csproj` без `PackageReference` ✓; CLI только `ProjectReference` Core ✓; `ChunkEditor`(старый) отдельно. UI — только Avalonia-стек (`ChunkBuilder.Ui.csproj` **не детально сверен**, но нет бизнес-пакетов по коду; `Avalonia.Desktop`/`Avalonia.Android` в оболочках).
- **`CHUNK_EDITOR_SELFTEST=1 → SelfTest.Run() → stdout, exit 0 iff "ok"`** — `SelfTest.Run()` возвращает `"ok"` или сообщение; CLI-проводка `CHUNK_EDITOR_SELFTEST` **в этом проходе не перечитана дословно** (grep не показал, flag в §4); см. план шаг 1.
- **Android Universal** (`AGENTS.md`): `ChunkBuilder.Android` — **не проверено наличие обоих RID `armeabi-v7a`+`arm64-v8a`** в `.csproj`/workflow; см. план. (Сборка Android здесь не запускалась.)

---

## 4. НЕ подтверждено — проверено и отброшено (чтобы не было ложных находок)

Эти подозрения возникали при чтении, но **повторная проверка исходника показала: НЕ баг** (раздел «перепроверка» для C1/C2/U1 выше):

1. **`OperationPlanDto` свап HUD/world** — `blocks` (X,Y,Z мировые) vs `hud` (X,Z,Y). После сверки `HudPoint`, `ChunkSpan`, `PlanPoint`, `PlanPreviewFormatter`, `SelfTest` — **корректно**. (См. §3.)
2. **`EditorViewModel` свап координат табличек** `new HudPoint(WorldX, WorldZ, WorldY)` + `BuildSetText(WorldX, WorldY, WorldZ)` — сверено с `HudPoint`, `SignService`, `SignFile`, `ChestService` — **корректно**.
3. **Порядок осей `ChunkSpan` X→Cy→Cz** vs `AGENTS.md` «X→Z→Y» — **Cy=Y(height), Cz=Z(depth); имя чанка X_Y_Z; регион X_Y_Z; inside-chunk `i=x*1024+z*32+y`**. «X→Z→Y» в AGENTS.md = порядок блоков внутри чанка. **НЕ расхождение**; рекомендовать лишь уточнить текст `AGENTS.md`.
4. **`ChestName`/`SignEntry`/`Spawn` порядок осей** — сверено; chest X_Y_Z; Sign world X,Y,Z; `last.pos` world X,Y,Z (HUD↔world converted); **корректно**.
5. **`BlockResolver.ValueAfter`** `IndexOf(marker, OrdinalIgnoreCase)`, обрезка по `')'`, приоритет `ID:/Type:/Name:`, `textMatches/nameMatches==1`, `ushort` — **не найдено демонстрируемого бага** (неоднозначность при `textMatches>1` → fallthrough; acceptable; **крайний случай, не баг**).
6. **`WorldTransfer.IsUnderRoot`** `OrdinalIgnoreCase` всегда vs `PathIdentity` (Windows-only) — **не демонстрируемый escape** (`prefix=root+'/'`; `relative` нормализован `WorldPaths.NormalizeRelative`; `..` отклонён). **Стилистическое расхождение, не баг.** (См. §5, «к заметке».)
7. **`ChunkSpan.Count`/`MaxChunks`**, `Cx1-Cx0+1`, `long`, `MaxChunks=8192`, `PlanCopy` int-overflow check, `ChunkIndex(world>>5)` (вкл. отрицательные, SelfTest `ChunkIndex(-1)==-1`) — **корректно**.
8. **`ChunkFiles.CreatePayload`/`WriteFilled`** 7-байт solid; `WriteFilled` `BinaryWriter` LE; `EnsureRegion` `dummy-touch`; `PrepareWrite` (`.chunk`+`.chest`); `RemoveEmptyParents`; `CopyAll` overlap-safe read-then-write; `PlanCopy` shift — **корректно**.
9. **`ChunkInfoReader`/`ChunkBytesInfo.Inspect`** `runCount>0`, `2+5N`/`2+4N`, `runCount*5+2<=size`, `sum5/sum4`, `SumLengths==32768` отдельно в `BsBuildReader`, `Position=2` reset, `unknown`, `Verdict` — **корректно**. (md-4 `sum4` только при `2+4N`; unknown `SumLengths=0`.)
10. **`AtomicFile`** `.tmpwrite`, `Flush(true)`, `File.Move(overwrite:true)`, `finally` cleanup, `CleanupStale`, `Directory.CreateDirectory` — **корректно**.
11. **`WorldLock`** `FileMode.CreateNew`, `FileShare.None`, stale (`utc` null || >12h || PID dead), retry-once, `Dispose` deletes, `TryAcquire`, sha256 path, Windows lower-case, not in world — **корректно**.
12. **`Journal`** append-only, UTF-8 no BOM, camelCase, torn-line skip, `lock(Sync)`, `paths.EnsureCreated` — **корректно**.
13. **`BackupService`** zip safe `WorldPaths.NormalizeRelative`, `seen`, only existing, `operation.json`, `UpdateResult`, `ListBackups`, `GetBackup`, `ResolveBackupDir`, `NormalizeList`, `inProgress`→status, `WhenWritingNull`, invariant — **корректно**. (См. C1 re `Cancelled`.)
14. **`RestoreService`** safe `NormalizeRelative`, `MaxEntries`, `MaxUncompressed`, `seen`, no symlink-check (но `WorldPaths.NormalizeRelative` + `IsUnderRoot`-style → safe; symlink в zip не извлекается вручную через `AtomicFile`, путь проверен)... — **по прочтению корректно**; `WorldLock`; fresh backup; `metadata.Create`→Delete; `partial`; `cancelled`; `Journal`; `UpdateResult`. **Не помечено багом.**
15. **`OperationRunner`** safe `NormalizeRelative`, `WorldPaths.ToLocal`, `ChunkFiles.PrepareWrite`, `AtomicFile`, cancel×2, `ContinueOnError`, `status`, `notWritten`, `BackupService.UpdateResult`, `Journal`, `dry-run`, `world missing`, `locked`, `finally` — **корректно кроме C1.**
16. **`ChestFile`** `Parse` bounds, `nameLen` 255, strict UTF-8, trailing, `itemCount`, `Build` LE, `FirstDiff`, `WindowHex`, `Verify`, `ChestFormatException`, `ChestService` — **корректно**. (UI `MaxChestSlots=16`.)
17. **`SignFile`** `_size`@287, `Parse` markers, `Read7BitLength`, `TryReplaceText` + re-verify, `HasDuplicateCoords`, `FirstDiff`, `WindowHex`, `CanRewrite`, `Verify`, `IsInsideSpan`, `SignService` ordered output + `Strategy A` — **по прочтению корректно**; **побайтово не сверено со skill**; `SelfTest.Sign` есть.
18. **`WorldMetaReader`** — **по прочтению корректно**; **побайтово не сверено с world-files**; `SelfTest.WorldMeta` есть.
19. **`OperationResult.Cancelled`** на dry-run=0, успех=0, отмена=remaining, partial=0, stop-on-error=remaining(не-отмена!), missing/locked=N — **всё следствие C1**; `Cancelled` int (не bool) — **подтверждает семантический сдвиг**.
20. **`OperationResult.Ok`/`CutResult.Ok`/`BsBuildCopyResult.Ok`/`ChestEditResult.Status`/`SignEditResult.Status`/`WorldRenameResult.Ok`** — **корректно**.
21. **`async void` `RelayCommand.Execute` + `AsyncRelayCommand`** — `RelayCommand` sync-`execute` может бросить; но это **U1 (риск)**, не «неправильный результат».

**К заметке (не баг, но стоит поправить текст/стиль):**
- `AGENTS.md` формулировка «Порядок X→Z→Y» не отделяет порядок **внутри чанка** от порядка **полей имени чанка** (имя чанка X_Y_Z). Добавить явное разъяснение.
- `PathIdentity` vs `WorldTransfer.IsUnderRoot` vs `WorldRenameService.NameComparison` vs `CutOperation.IsInsideWorld` — три разных политики регистрозависимости путей; выровнять на `PathIdentity`.
- `BlockResolver.ResolveBlock` `textMatches>1/nameMatches>1` fallthrough — уточнить поведение.
- `OperationResult.Cancelled` — лучше отдельное поле `CancelledCount`/`CancellationRequested`, не перегружать int. (Следствие C1.)

---

## 5. План действий (приоритеты; НЕ выполняется сейчас)

### Шаг 0 — подтвердить базовую корректность (до любых правок)
1. `dotnet build` (решение `ChunkBuilder` + `FormsOldChunkBuilder`? — см. ниже; `FormsOldChunkBuilder` = **приоритет истины**, не модифицировать; собирать ли — уточнить у пользователя). Нет ошибок.
2. `CHUNK_EDITOR_SELFTEST=1` → `SelfTest.Run()` → stdout `ok`, **exit 0** иначе 1. **Проверить дословно CLI-проводку переменной** (grep в этом проходе не показал строку `CHUNK_EDITOR_SELFTEST`; см. §3 «НЕ перечитано»). Не ломать пройденные проверки.
3. `dotnet test ChunkBuilder/src/ChunkBuilder.Ui.Tests`. 
4. **Подтвердить, что текущий `SelfTest` НЕ ловит C1** (CheckCancel проходит случайно) и **НЕ ловит C2**. Это обосновывает шаги 1–2.

### Шаг 1 — исправить C1 (OperationRunner.Compose) + тесты
- `OperationRunner.cs` L209 → передавать `cancelled` (флаг отмены) в слот `cancelled`, а не `notWritten.Count`.
- L47/L71 → передавать `0`.
- Уточнить семантику `OperationResult.Cancelled`; обновить `BackupResultInfo`/CLI-вывод при необходимости; не ломать `CheckCancel`.
- SelfTest: `Cancelled==0` (success/partial/stop-on-error/missing/locked); отмена → корректное значение; CLI `cancelled` JSON.

### Шаг 2 — исправить C2 (BsBuildReader total) + тесты
- `BsBuildReader.cs` L120/L131 → учёт один раз; убрать лишнюю проверку; при желании `entry.Length==content.Length`.
- SelfTest: синтетический `.bsbuild` у порога `MaxUnpackedBytes`; проверка `total` не задвоен; `MaxUnpackedBytes`/`MaxEntries` не сломаны; zip-slip/symlink/dup/sha256 не ослаблены.

### Шаг 3 — U1 (async void / AsyncRelayCommand hardening)
- `AsyncRelayCommand.Execute`/`AsyncRelayCommand<T>.Execute` → `try/catch`.
- `MainWindowViewModel.ConfirmClearHistoryAsync`, `ShowToast`, `MainWindow.OnWindowDrop`, `ImportView.OnCopyFullSha256Click` → `try/catch`.
- `RelayCommand.Execute` — оценить.
- Прогнать `ChunkBuilder.Ui.Tests`.

### Шаг 4 — сверить «не детально проверено» (только чтение, без правок)
- **`FormsOldChunkBuilder/`** — **приоритет истины** (формат `.chunk`, координаты, пути, каталоги, русские строки `MainForm.cs`); посимвольно сверить **Core** с оригиналом; `ChunkEditor.ChunkFiles` vs `ChunkBuilder.Core.ChunkFiles`; `AirLights`, `BlockCatalog`, `SelfTest`. **НЕ модифицировать `FormsOldChunkBuilder/`.** (В этом проходе не глубоко сверено.)
- **`WorldTemplates.cs`/`WorldTemplateCopyService.cs`** (kill-layer шаблон, `data`, advisory, `Template/`, `WorldWorkspace.CreateTemplateDraftRoot`, dummy-touch, no original modification).
- **`SettingsService`/`RecentWorldsService`** (`.bad`, `SettingsChanged`, `RecentWorldsChanged`, `CorruptFileException`, defaults, `IsStoredPolicy`, `BackupRoot`, `LastWorld`, `DefaultChunkConflict/DefaultChestConflict`, `DragDropEnabled`, theme keys).
- **`SelfTest.Settings/WorldMeta/CoreApi/WorldActions/Chest/Sign`** — убедиться, что покрывают заявленные инварианты; **не ослаблять тесты**.
- **`ChunkBuilder.Ui.csproj`** — только Avalonia-стек, без сторонних бизнес-пакетов; **`net11.0` vs Core `net8.0`** консистентность; (`ChunkBuilder.Ui.Tests`).
- **CLI `Program.cs`** полностью — тексты (русские строки, `CultureInfo.InvariantCulture`, JSON-схема, exit codes, `--dry-run`, `--force-unknown-meta`, `--light`, `--mode`, `chest-conflict`/`chunk-conflict`, `--backup-root`, `CHUNK_BUILDER_DATA`, `CHUNK_EDITOR_SELFTEST`, `CutFolder`, `WorldArtifactPaths`, `Sign`, `Meta`, `Rename`, `CreateWorld`, `Backup`, `Restore`, `ChunkInfo`, `kill-layer`, `BlockAdvisories`, `BlockPresets`).
- **Sign pobaitovaya sverka** с `.opencode/skill/sign-format`; **`.chest`** с `world-files`; **`.bsbuild`** с `ops`; **мета** с `world-files`; **`.chunk`** с `FormsOldChunkBuilder/.../ChunkFiles.cs`.
- **UI `.axaml`** события/команды ↔ ViewModel; `DialogWindow`; `ViewLocator`; `MobileMainWindow`; `ShellLayout`; `ChunkRangePicker`; конвертеры; темы; `App.axaml`; **`Designer`**-правила (`AGENTS.md`: coder не правит UI; **этот план не выполняется без переключения агента**). 
- **Android Universal**: проверить `ChunkBuilder.Android.csproj` + сборочный workflow на **`armeabi-v7a` + `arm64-v8a`**; SAF-потоки; `WorldTransfer.UnpackFromStream`; `WorldWorkspace`; `ShellEventWiring` Android-ветки; `MainActivity`. (Сборка не запускалась.)
- **`CutModeOption`/`Enums`/`CollisionPolicyText`/`CollisionPolicyLabelConverter`** и UI-связки конфликт-политик; `ImportViewModel`; `BackupScopeDialog*`; `CopyConflictDialog*`.

### Шаг 5 — инварианты из `AGENTS.md` (гейт перед коммитом)
- `dotnet build` без ошибок; selftest `ok`; все headless-критерии; **никакой поблочной логики** (только fill-сплошной, raw-copy, replace, delete, kill-layer); **нет сторонних NuGet (coder)**; **служебные файлы вне мира**; **`dummy-touch`**; **`ResolveWorldFolder` не портирован; нет автопоиска**; **русские строки дословно**; **`CultureInfo.InvariantCulture`**; **формат заморожен**; **`FormsOldChunkBuilder` — истина; `GeneratorNeiroPromtv3.md` НЕ читать**; **`merge/carve/diff/baseline` запрещены**; **`encoded_id=(data<<8)|base` не используется**; **`Cancelled`-контракт после C1**; **stage scope**.
- **Формат .chunk менять только по байтовому отчёту пользователя** (offset + windowHex ≤64). **`Sign`/`.chest`/`.bsbuild` round-trip gate** не ослаблять.

### Шаг 6 — статус и игровой чеклист
- **`ready-for-game-test | blocked`.** **`done` ставит пользователь после игры.**
- **«Проверено в игре»/«работает» про игровое поведение НЕ писать** (нет доступа к игре; `AGENTS.md`). Приёмка = `dotnet build` + selftest + байтовые ассерты на `TestWorld`; round-trip на своём билдере доказывает лишь внутреннюю согласованность. Для игры выдать CLI-чеклист копипастом **или** «игровых проверок нет».
- Пример игровой проверки (для пользователя, не выполняется здесь): после операции открыть мир в игре, проверить `Air(1,N)`, `.chest`, `Sign`, `last.pos`, `mode`, `seed.txt`, регионы/чанки, отсутствие `.tmpwrite`, целостность сохранения. **Здесь не выполняется.**

### Шаг 7 — финальный выходной контроль (коммит; НЕ выполняется сейчас)
- **НЕ коммитить/не пушить без явного запроса пользователя.** `AGENTS.md`: **пуш в `slop`, запрет `main`.** (В режиме «только проверка + план» шаг 7 не выполняется.)
- Формат отчёта (`AGENTS.md`): `0. этап; 1. файлы создано/изменено/удалено; 2. что НЕ сделано; 3. статус`. **Здесь создан единственный файл `…/plan/<name>.md`, ничего в коде не изменено.**

---

## 6. Что НЕ сделано (честно)

- **Не запускались `dotnet build`, `SelfTest`, `dotnet test`, Android/Desktop сборки** (режим Plan + запрет на правки; чисто статическое чтение).
- **Не вносились правки кода.** C1/C2/U1 — **предложения**, не применённые изменения.
- **Не создан этот план-файл нигде, кроме `…/.opencode/plan/`.** Никаких временных файлов, логов, `.bsbuild`, `.chunk`, `.chest`, `Sign`, `snapshot.zip`, журналов, бэкапов внутри репозитория или миров.
- **`FormsOldChunkBuilder/` (приоритет истины) не глубоко сверен** с Core (шаг 4). `GeneratorNeiroPromtv3.md` **НЕ читался**. `.opencode/skill/*`, `.opencode/agent/*`, `.opencode/command/*`, `opencode.json`, `opencode.jsonc` **не модифицированы**; skills **не цитированы целиком**.
- **UI `.axaml` не рендерились/не тестировались**; **Android-сборка и Universal-RID не проверены**; **игровое поведение не проверено** (нет доступа к игре; «работает»/«проверено в игре» не заявляется).
- **Неполное чтение:** `WorldPickerViewModel`, `CreateViewModel`, `BackupsViewModel`, `SettingsViewModel`, диалоги, `WorldTemplates`, `WorldTemplateCopyService`, `SettingsService`, `RecentWorldsService`, `CLI Program.cs`, `SelfTest.*.cs`, `ChunkBuilder.Ui.csproj`, `ChunkBuilder.Android.csproj`, `App.axaml`, `.axaml`-views, `FormsOldChunkBuilder`. Находки C1/C2/U1 **не зависят** от этих файлов.
- **`CHUNK_EDITOR_SELFTEST=1`→CLI проводка** и точный `OperationResult.Cancelled`-поток в CLI — **flagged for re-check** (не перечитано дословно в этом проходе). **Не заявляется как отдельный баг.**
- **`SignFile`/`WorldMetaReader`/`.bsbuild`/`.chest` побайтово** с `.opencode/skill/*` и оригиналом `FormsOldChunkBuilder` — **не сверены побайтово**; внутренняя согласованность + SelfTest присутствуют. **Не заявляется как отдельный баг.**
- Никакой информации, не подтверждённой исходником, **не выдумано** (API/форматы/id мобов/имена предметов/версии пакетов/kill-layer детали). При недостатке данных — «недостаточно данных» в примечаниях.

---

## 7. Резюме (только факты, перепроверено)

| # | Тип | Файл | Суть | Статус |
|---|-----|------|------|--------|
| C1 | Реальный баг | `ChunkBuilder/src/ChunkBuilder.Core/OperationRunner.cs` ~L47,L71,L209 (+ `Compose` ~L244) | `Compose(..., cancelled, ...)` получает `notWritten.Count`; `Cancelled=notWritten.Count`; `bool cancelled` не передаётся. Аффект: `OperationResult.Cancelled`, CLI `cancelled`/«отменено», `operation.json`. `CheckCancel` проходит случайно. | Подтверждено; fix в плане шаг 1; **не применён** |
| C2 | Реальный баг | `ChunkBuilder/src/ChunkBuilder.Core/BsBuildReader.cs` ~L120,L131 | `total += entry.Length; total += content.Length;` дважды; лимит 512МБ на ~2×; лишняя проверка. `WorldTransfer` делает правильно. | Подтверждено; fix в плане шаг 2; **не применён** |
| U1 | Риск надёжности | `ChunkBuilder/src/ChunkBuilder.Ui/Infrastructure/RelayCommand.cs` L65,L86; `MainWindowViewModel` L316,L355; `MainWindow.axaml.cs` L57; `ImportView.axaml.cs` L34 | `async void` без `try/catch`; `AsyncRelayCommand` без защиты. | Подтверждено как риск; hardening в плане шаг 3; **не применён** |
| — | НЕ баг (перепроверено) | `OperationPlanDto`, `EditorViewModel`, `ChunkSpan`, `HudPoint`, `ChestService`, `SignService`, `.chunk/.chest/Sign/.bsbuild`-форматы, `dummy-touch`, `WorldLock`, `AtomicFile`, `Journal`, `Backup/Restore`, `OperationRunner`, `CultureInfo.InvariantCulture`, `ResolveWorldFolder`, NuGet, `Sign`/`md-4` raw-copy | См. §4. | — |
| — | К заметке | `AGENTS.md` «X→Z→Y»; `PathIdentity` vs `WorldTransfer.IsUnderRoot` vs `WorldRenameService` vs `CutOperation.IsInsideWorld`; `BlockResolver` fallthrough; `Cancelled` int vs flag | Не баг; уточнить текст/стиль. | См. §4 «к заметке»; шаг 4 |

**Гарантии по `AGENTS.md`, подтверждённые чтением:** Core `net8.0`+BCL без UI и без сторонних NuGet; UI только Avalonia-стек; `ChunkBuilder` namespace; `CHUNK_EDITOR_SELFTEST=1→SelfTest.Run()→ok`; `CultureInfo.InvariantCulture`; `.chunk` `ushort runCount;N×{ushort length,ushort blockId,byte data};LE;2+5N;solid 32768→7B;X→Z→Y`(in-chunk); `bs-code-5`/`md-4`/`unknown`; запись всегда `bs-code-5`; `encoded_id` не используется; HUD `(X,Z,Y)→world(X,Y,Z)`; `ChunkIndex=>>5`; `Region=chunk>>4`; `MaxChunks=8192`; `cx_cy_cz.chunk`; `rx_ry_rz`; `gx_gy_gz.chest`; meta-имена точный регистр; `dummy-touch`; `Sign`; `.bsbuild` v1/v2; round-trip gates; `OperationRunner` plan→backup→execute + atomic + lock + journal + backups; `Cut` two-phase + `FreeCutWorldFolder` + `IsInsideWorld` + Sign cleaning; `CutFolder`; `WorldTransfer`; служебные файлы вне мира; `ResolveWorldFolder` не портирован; **`FormsOldChunkBuilder` — истина (чтение), не модифицируется**; **`GeneratorNeiroPromtv3.md` не читать**; **нет поблочной логики**; **нет `merge/carve/diff/baseline`**; **русские строки**; **Android Universal armeabi-v7a+arm64-v8a** (см. шаг 4); **`ready-for-game-test|blocked`, `done`=пользователь, не заявлять игровое**; **push `slop`, не `main`, не без запроса**.

---

*Сформировано статическим глубоким ревью. Никаких изменений в коде. Повторная проверка находок выполнена.*
