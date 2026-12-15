---
description: Этап 13 — генератор рельефа и освещение в Core + CLI (рельеф, поля, красивый мир, relight, heightmap)
agent: coder
---

Skill: chunk-generator (полностью) + ops (§Операции, §Безопасность, §CLI) + world-files (§Мета, §Пресеты).

Сделай в Core (только BCL, без UI):
1. `SimpleNoise.cs` — дословный порт `FormsOldChunkBuilder/ChunkEditor/SimpleNoise.cs`:
   permutation, `Fade`, `Lerp`, `Grad`, `Noise2D`, `FractalNoise`. Формулы и порядок
   вызовов `Random` не менять.
2. `WorldGenerator.cs`:
   - `GenerationMode { Terrain, Fields, Beautiful }`;
   - `GenerationRequest` (Span, Mode, Seed, BaseHeight, Amplitude, Frequency, FadeWidth,
     FlatHeight, WaterLevel, RiverDepth, CoalPercent, IronPercent, GoldPercent,
     Waterfalls, SunLevel, OverwriteExisting, DeleteExisting);
   - `GenerationPreset` / `Presets` — данные из пресетов «Снежные горы», «Стандарт»,
     «Острова», «Поля» (значения из MainForm.cs; UI не хардкодит);
   - сборка чанка по skill: локальный массив 32768, `Random(seed + cx*1000 + cz)`,
     `idx = ly + lz*32 + lx*1024`, `PackRLE` 5-байтовыми runs;
   - id строго из BlockCatalog: Iron=57, Coal=21, Gold=12, Snow=11, Water=10, Air=1,
     Grass=3, Dirt=7, Stone=8, Sand=9; id 0 запрещён.
3. `GenerateOperation.cs`:
   - `BuildPlan` — read-only: skip существующих по умолчанию, `--overwrite` → overwrite,
     `--rebuild` → delete+create; трогать только `.chunk`, chest/Sign не трогать;
   - `BuildOperation` — `OperationPlan` с ленивыми payload; `OperationType.Generate`;
   - `NeedsBackup` при overwrite/delete; create-only — журнал без файлов бэкапа;
   - warning: `BaseHeight <= WaterLevel && Amplitude > 0`; нет `seed.txt`;
   - мягкий лимит 8192: `Limited`/`Limit` в плане; «Ограничить» = первые 8192 чанка
     в порядке `span.Enumerate()`, исходный Span остаётся для fade.
4. `RelightOperation.cs`:
   - план по существующим чанкам; missing → skip;
   - `UnpackRLE` → `data = (id == Water) ? 0 : Sun` → `PackRLE`;
   - md-4/unknown и run с `id > 500` → skip + warning, файл не менять;
   - `OperationType.Relight`; тот же мягкий лимит/`--allow-over-limit`.
5. `Heightmap.cs` (или `WorldGenerator.SampleHeightmap`):
   - чистая read-only функция, без записи и без массива 32768;
   - та же формула поверхности (fade, beautiful-сглаживание, реки, снег);
   - `OriginX/OriginZ/Width/Depth/MinY/MaxY/WaterLevel/SurfaceY/TopBlockId`;
   - шаг выборки 1..N; пригодна для фона/отмены.
6. `OperationType` + `OperationPlan`: добавить `Generate`, `Relight`; не ломать
   существующие значения/сериализацию (добавлять в конец).
7. CLI:
   `generate --world --from --to --mode terrain|fields|beautiful [--preset ...]
   [--seed --base-height --amplitude --frequency --fade --flat-height --water-level
   --river-depth --coal --iron --gold --waterfalls --sun] [--overwrite|--rebuild]
   [--allow-over-limit] [--dry-run --yes --json]`
   `relight --world --from --to --sun 0..15 [--allow-over-limit] [--dry-run --yes --json]`
   HUD в порядке X,Z,Y → мир X,Y,Z. `fields` принудительно Amp=0. `terrain` sun=0
   по умолчанию, `beautiful` sun=1. Без `--yes` — только план, 0 записей.
   `--json` — тот же schemaVersion=1; `result.written/skipped/failed/cancelled`,
   при rebuild/deleted — `result.deleted`; `warnings[]`; пути относительные.
8. SelfTest: добавить проверки, существующие не ослаблять. `CHUNK_EDITOR_SELFTEST=1` → ok.

Headless-приёмка (синтетика TestWorld):
- SimpleNoise детерминирован; отрицательные координаты; FractalNoise == сумма октав.
- Сборка: `sum(length)==32768`; runs 1..65535; `bs-code-5`; id≠0; вода data=0,
  остальные data=sun; глубоко под/над поверхностью — 1 run × 32768 (7 байт).
- Границы: `Heightmap` в gx=31 совпадает с поверхностью чанка; `dist=0` → `surf=Flat`.
- Руды: 0% → руд нет; 100% → есть; Iron=57, Bark=13 не появляется.
- Снег при Amp≥50 и высоте > BaseH+Amp*0.7 → Snow(11).
- План: 3 существующих + 2 новых → skip 3/create 2; overwrite → 3/2;
  rebuild → delete 3/create 5; dry-run 0 изменений; backup/журнал для overwrite/delete.
- relight: air/stone → sun; water=0; md-4/unknown не изменён; missing пропущен.
- Лимит: 8193 без `--allow-over-limit` → exit 1; с флагом → план 8193;
  «Ограничить» → 8192 обработанных.
- `.chunk` размер всегда `2 + 5*runCount`; 6-байтовых runs нет.

Игровой чеклист:
```
# 1) Рельеф в пустую область (сначала копия мира!)
ChunkBuilder.Cli generate --world "<мир>" --from "<X,Z,Y>" --to "<X,Z,Y>" \
  --mode terrain --seed 12345 --dry-run --json
ChunkBuilder.Cli generate --world "<мир>" --from "<X,Z,Y>" --to "<X,Z,Y>" \
  --mode terrain --seed 12345 --yes --json

# 2) Красивый мир + пресет
ChunkBuilder.Cli generate --world "<мир>" --from "<X,Z,Y>" --to "<X,Z,Y>" \
  --mode beautiful --preset "Стандарт" --sun 1 --yes --json

# 3) Осветить готовые чанки
ChunkBuilder.Cli relight --world "<мир>" --from "<X,Z,Y>" --to "<X,Z,Y>" --sun 1 --yes --json
```
В игре проверить: чанки не перезаписали постройки (по умолчанию skip), рельеф/вода/руды
на месте, после relight воздух/блоки светлее, вода без света. Статус: ready-for-game-test.

Недостаточно данных: `.vox`/импорт изображения/облака — не реализовывать (future).
