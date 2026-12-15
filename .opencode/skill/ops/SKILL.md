---
name: ops
description: Операции ChunkBuilder над целыми чанками (fill/export/import/copy/cut/create-world/generate/relight), формат .bsbuild, бэкапы, журнал, restore, atomic, lock, OperationRunner, контракт CLI и JSON. Грузить на этапах 2-8, 11, 13 и SF1..SF6 (запуск пресета, потоки, бэкап «Затронутые файлы»).
---

# Ops

## Порядок любой пишущей операции
plan (read-only) → backup → execute через OperationRunner.
dry-run останавливается на plan: ни бэкапа, ни журнала, ни файлов.

## Операции
- fill: create/replace сплошным шаблоном CreatePayload(id,data).
- export: мир → .bsbuild, мир не меняется. Журнал писать, бэкап не нужен.
- cut: фаза A — экспорт+верификация архива (провал → мир не тронут);
  фаза B — replace чанков на Air(1,light) + delete их .chest. Sign не трогать до stage06.
- import: create/replace чанков из .bsbuild. Смещение только в ЧАНКАХ (×32 блока).
- copy: export во временный .bsbuild в data → import → temp удалить в finally.
- create-world: meta (world-files) + air-буфер + kill-layer, опционально import.
- generate: рельеф/поля/красивый мир по skill `chunk-generator` (WorldGenerator).
  Поблочная логика разрешена только здесь и в relight. Только `.chunk`; chest/Sign не трогать.
- relight: перепаковка существующих чанков, `data = Water ? 0 : Sun`; md-4/unknown
  пропускать с warning. Поблочная логика разрешена только здесь и в generate.

## Пресеты и многопоточность
- Пресет «Генерации» — script-first v2: `preset.json` (индекс слоёв) + папки
  `layers/<слой>/layer.json` + `scripts/`/`builds/` + `shared/` (skill
  `generation-presets`). Запуск идёт через OperationRunner: plan → backup →
  execute, lock, журнал, atomic. Сохранение пресета/черновика — не операция над
  миром.
- CLI `preset run` умеет `--threads`, `--seed`, `--default-light`, `--overwrite`;
  `--rebuild` в script-first не поддерживается (delete+create — только legacy
  `generate`). Отдельного `--limit` нет: мягкий лимит 8192 применяет
  вызывающая сторона/UI (`--allow-over-limit`).
- `WorldGenerator`/`GenerateOperation` пресетами НЕ вызываются; они остаются для
  «Миров» и CLI `generate`.
- Черновики (`.draft/<id>/`) и `.trash` — в каталоге данных, вне мира; бэкап
  пресета не является операцией над миром. Бэкап запуска — всегда «Затронутые
  файлы».
- «Осветить» — операция раздела «Миры» наравне с остальными; мягкий лимит 8192.
- Многопоточность меняет только вычисление чанков: запись, бэкап и журнал
  последовательны. `--threads 0` = «Все» = все ядра, иначе 1..CPU; Android ≤ 4.
  Параллель скриптов — только при `радиус=0` и `состояние="чанк"`. Результат не
  зависит от числа потоков.

## Коллизии (дефолты)
чанк exists → replace (с бэкапом); .chest exists → skip;
Sign exists → skip+warning (raw-copy целиком, только если в целевом мире Sign нет).
Буфер/kill-layer в существующий мир → только с явным подтверждением.
generate: exists → skip; `--overwrite` → overwrite (с бэкапом); `--rebuild` → delete+create
(с бэкапом удаляемых). relight: exists → overwrite; missing → skip.
Лимит generate/relight: мягкий 8192 (UI «Пропустить»/«Ограничить», CLI `--allow-over-limit`);
остальные операции — жёсткий 8192.

## .bsbuild = ZIP
v1: manifest.json; chunks/<r>/<c>.chunk (1:1); chests/<r>/<g>.chest (1:1); Sign целиком.
manifest: formatVersion, kind="chunkset", createdAtUtc, tool, toolVersion,
sourceWorldName (имя папки, без абсолютных путей), chunkFormat="bs-code-5",
origin{cx,cy,cz}, size{x,y,z} в чанках, counts{chunks,chests,hasSign},
files[{path,bytes,sha256,format?}] — format="md-4" только для отклоняющихся.
Хэши только в manifest.files, отдельного checksums.json нет.
v2: + signs.json [{x,y,z,text}] (мир XYZ); чтение v1 сохранено.
Пути только относительные, '/', без "..", дисков, симлинков.
Лимиты: ≤8192 чанков, ≤65536 записей, ≤512 МБ распакованно.
Версия+sha256+пути+лимиты проверяются ДО записи; провал → отказ целиком.
md-4: raw-copy с warning; перезапись шаблоном — только bs-code-5.
Перегрузки через Stream (для Android SAF) — см. ui-contracts.
Все координатные аргументы HUD/CLI задаются в порядке X, Z, Y; в файлах и manifest — мир X, Y, Z:
HUD (sx, sz, sy) → world (sx, sy, sz).

## Безопасность
- Backup: zip всех существующих затронутых файлов (относительные пути от корня мира)
  + operation.json (opId, время, тип, мир, параметры, списки create/overwrite/delete, результат).
  Путь: data/backups/<имяПапкиМира>/<yyyyMMdd-HHmmss>-<opId>/snapshot.zip
- Restore: перед ним свежий бэкап; восстановить снимок; удалить файлы из списка «create»; отчёт.
- Journal: data/journal.jsonl, строка JSON на операцию (opId, время UTC, тип, мир, файлы,
  backupPath, статус ok|partial|cancelled|error).
- Atomic: <имя>.tmpwrite в той же папке → File.Move(overwrite:true). Суффиксы .chunk/.chest у temp запрещены.
  Зависшие .tmpwrite чистить при старте.
- OperationRunner: IProgress (всего/сделано/текущий файл), CancellationToken (проверка перед каждым файлом;
  отмена не откатывает записанное → partial/cancelled), continue-on-error, DryRun.
- Lock: data/locks/<sha256(fullWorldPath)>.lock (PID+время, протухший снимать). Второй процесс →
  «мир занят». Освобождение в finally.
- Пути данных: Windows %APPDATA%\ChunkBuilder; Linux $XDG_CONFIG_HOME|~/.config и
  $XDG_DATA_HOME|~/.local/share/ChunkBuilder. Android — задаёт UI через --backup-root.

## CLI (ChunkBuilder.Cli)
Команды: fill, export, import, copy, cut, create-world, generate, relight, backup, restore,
inspect, validate, chunk-info, sign, chest, config, recent, describe, batch, selftest, world,
preset (list|check|run — см. skill `generation-presets`).
Флаги: --world (где нужен мир — обязателен), --json, --dry-run, --yes,
--allow-root <dir> (повторяемый, запись вне корней → отказ), --backup-root.
generate: --from/--to (HUD X,Z,Y), --mode terrain|fields|beautiful, --preset,
--seed/--base-height/--amplitude/--frequency/--fade/--flat-height/--water-level/
--river-depth/--coal/--iron/--gold/--waterfalls/--sun, --overwrite|--rebuild,
--allow-over-limit. relight: --from/--to, --sun, --allow-over-limit.
Без --yes — только план, 0 записей. --no-backup только вместе с --yes и --force-no-backup.
--json: stdout = ровно один JSON-объект, логи → stderr.
schemaVersion=1: {ok, command, exitCode, world, plan{create[],overwrite[],delete[],skip[]},
result{written,skipped,failed,cancelled,deleted?}, errors[{file,message}], warnings[],
backupPath, operationId, durationMs}. `deleted` — только для rebuild; `written` включает
create+overwrite. Пути в plan/errors — относительные от корня мира.
Exit: 0 ok, 1 валидация, 2 IO, 3 partial, 4 отменено, 5 аргументы.
SIGINT/SIGTERM → cancel → exit 4. Идемпотентность fill/import/cut.
describe: JSON возможностей, лимитов, форматов, команд, схемы batch.
batch --file <json>: массив операций, своя бэкап+отчёт на каждую; stopOnError (дефолт)|continueOnError.

## Команды верификации (read-only, запускает пользователь на РЕАЛЬНОМ мире)
chunk-info --file <path> [--json] → {file,size,runCount,expected5N,expected4N,sumLengths,format,verdict}
sign verify --world <path> [--json] → {ok,entries,canRewrite,firstDiff{offset,expected,actual,windowHex}}
chest verify --world <path> [--json] → {ok,files,failed[{file,reason,offset,windowHex}]}
validate --world → сводка по миру. Это единственный канал данных о реальном формате.