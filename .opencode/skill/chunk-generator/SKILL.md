---
name: chunk-generator
description: Legacy-генератор рельефа ChunkBuilder (рельеф/поля/красивый мир), SimpleNoise, пресеты, руды/реки/водопады/снег, свет в data, relight, heightmap для 2D/3D-превью. Справочник для «Миров», CLI generate и cubic-шаблонов пресетов. Грузить на stage13 и при работе над рельефом/значениями шаблонов.
---

# Chunk generator

**Legacy-справочник.** `WorldGenerator` и алгоритм ниже остаются для раздела
«Миры» и CLI `generate` (цельные чанки). Раздел «Генерация» script-first: пресеты
рельефа — композиции `.cubic`-слоёв и `WorldGenerator` не вызывают (skill
`generation-presets`). Значения, пресеты, шум и порядок блоков ниже используются
как **справочник** для cubic-шаблонов и для проверки привычного вида; формулы
менять нельзя.

## Отношение к «Генерации»

- `WorldGenerator` — только «Миры» (generate/rebuild) и CLI `generate`.
- Встроенные пресеты «Генерации» — v2-папки со слоями на `.cubic`:
  «Рельеф» (`01-горы`), «Поля» (`01-плоский-рельеф`, `02-руды`), «Красивый мир»
  (`01-рельеф`, `02-вода-реки-озёра`, `03-руды`, `04-снег`, `05-постройки`).
- Скрипты используют `шум`, `высота`, bulk-примитивы (`заполнить_колонку/бокс`,
  `заменить`, кэш `высота`); логика «где гора/река/руда» — в `.cubic`.
- Байтовый паритет со старым `WorldGenerator` не гарантируется. Привычный вид —
  только через портирование `SimpleNoise`/RNG в cubic-builtins; иначе визуальная
  приёмка пользователем.

## Источник истины и границы
Алгоритм — дословный порт `FormsOldChunkBuilder/ChunkEditor/MainForm.cs`
(`GenerateChunk`, `ReadParams`, пресеты, `OnGenerateTerrain/Fields/Beautiful/Rebuild/Light`)
и `SimpleNoise.cs`. Значения пресетов и дефолты не «улучшать».

Поблочная логика разрешена **только** в `WorldGenerator`, `relight` и
`ChunkBuilder.Scripting` (хост). Во всех остальных операциях
(fill/export/import/cut/copy) поблочной логики нет.

Формат `.chunk` не меняется: 5-байтовые runs (`ushort length, ushort blockId, byte data`,
LE, заголовок `ushort runCount`, размер `2+5N`). Свет — это `data`, отдельного поля нет.
6-байтовый `PackRLEWithLight`, `SetBlocksBatch`, `MoveAll` из старого `ChunkFiles.cs`
в порт не входят.

Плоская заливка одним блоком остаётся текущим `FillOperation` в разделе «Миры» и в
генератор не входит.

## Блоки (только BlockCatalog; FormsOldChunkBuilder приоритетен)
| Роль | ID |
|---|---|
| Air | 1 |
| Water | 10 |
| Snow | 11 |
| Gold Ore | 12 |
| Coal Ore | 21 |
| Iron Ore | **57** |
| Grass (Sod) | 3 |
| Dirt | 7 |
| Stone (Rock) | 8 |
| Sand | 9 |

Старый `IRON_ID = 13` — ошибка: 13 в BlockCatalog = Bark («Дерево»). Порт использует 57.
ID 0 не использовать. Список остальных блоков — `BlockCatalog`, не выдумывать.

## SimpleNoise (дословно)
Порт `SimpleNoise.cs` без изменения формул и порядка вызовов `Random`.

- Конструктор: `p[0..255] = 0..255`; Fisher–Yates: `for i = 255 down to 1: j = random.Next(i + 1); swap(p[i], p[j])`;
  `_permutation[i] = p[i & 255]` для `i = 0..511`.
- `Fade(t) = t*t*t*(t*(t*6 - 15) + 10)`.
- `Lerp(a, b, t) = a + t*(b - a)`.
- `Grad(hash, x, y)`: `h = hash & 3`; `u = h < 2 ? x : y`; `v = h < 2 ? y : x`;
  `return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v)`.
- `Noise2D(x, y)`:
  `X = (int)Math.Floor(x) & 255`; `Y = (int)Math.Floor(y) & 255`;
  `x -= Math.Floor(x)`; `y -= Math.Floor(y)`; `u = Fade(x)`; `v = Fade(y)`;
  `A = _permutation[X] + Y`; `B = _permutation[X + 1] + Y`;
  `return Lerp(Lerp(Grad(_permutation[A], x, y), Grad(_permutation[B], x - 1, y), u),
               Lerp(Grad(_permutation[A + 1], x, y - 1), Grad(_permutation[B + 1], x - 1, y - 1), u),
               v)`.
- `FractalNoise(x, y, octaves, frequency, amplitude)`:
  `total = 0; amp = amplitude; freq = frequency;`
  `for i = 0..octaves-1: total += Noise2D(x * freq, y * freq) * amp; amp *= 0.5; freq *= 2.0;`
  `return total`.

Три экземпляра на запрос: `Noise = new SimpleNoise(Seed)`,
`Ore = new SimpleNoise(Seed + 3000)`, `River = new SimpleNoise(Seed + 1000)`.

## Параметры (GenParams)
| Поле | Смысл | Дефолт (рельеф/поля) | Дефолт (красивый) |
|---|---|---|---|
| BaseH | базовая высота (Y) | 20 | 30 |
| Amp | амплитуда гор | 15 | 55 |
| Freq | частота шума | 0.05 | 0.04 |
| Fade | сглаживание у границ, блоков | 8 | 10 |
| Flat | высота плоской части у границ | 0 | 0 (в старом UI поля нет) |
| Water | уровень воды (Y) | 0 | 0 |
| Seed | сид шума | 12345 | 12345 |
| RiverDepth | глубина рек, блоков | 5 | 5 |
| Coal | шанс угля, % | 30 | 1 |
| Iron | шанс железа, % | 20 | 1 |
| Gold | шанс золота, % | 10 | 1 |
| Waterfall | водопады | true | true |
| Sun | яркость воздуха/блоков, 0..15 | 1 (кнопка «Сгенерировать» передаёт 0) | 1 |
| Beautiful | режим «красивый мир» | false | true |

Диапазоны старых `NumericUpDown`: BaseH/Water/Flat −100..200; Amp 1..100; Freq 0.001..1;
Fade 0..32; Seed 0..999999; RiverDepth 1..20; Coal/Iron/Gold 0..100; Sun 0..15.

Облака: `numCloudHeight` (80) и `numCloudChance` (50) в старом UI объявлены, но
`GenParams` их не содержит и `GenerateChunk` не читает. Не портировать.

## Пресеты (только «Красивый мир»)
Пресет меняет Base/Amp/Freq/Fade/Water/Coal/Iron/Gold/River. Seed, Sun, Waterfall, Flat
не меняет.

| Пресет | Base | Amp | Freq | Fade | Water | Coal | Iron | Gold | River |
|---|---|---|---|---|---|---|---|---|---|
| Снежные горы | 30 | 55 | 0.04 | 10 | 0 | 1 | 1 | 1 | 5 |
| Стандарт | 20 | 15 | 0.05 | 8 | 0 | 30 | 20 | 10 | 5 |
| Острова | 5 | 20 | 0.04 | 8 | 15 | 5 | 5 | 3 | 4 |
| Поля | 10 | 2 | 0.1 | 4 | 0 | 30 | 20 | 10 | 3 |

Дефолты вкладки «Красивый мир» совпадают с пресетом «Снежные горы».
Пресеты — данные Core; в UI не хардкодить.

## Сборка одного чанка
Вход: `cx, cy, cz`, `GenParams p`, исходный `ChunkSpan span` (для fade).

1. Если `File.Exists(chunkPath)`:
   - режим skip (по умолчанию) → пропустить;
   - `--overwrite` → перезаписать;
   - `--rebuild` → удалить и создать заново.
2. `wx = cx*32; wy = cy*32; wz = cz*32`.
3. `heights[32,32]`, `isRiver[32,32]`, `isFall[32,32]`.
4. `rnd = new Random(p.Seed + cx*1000 + cz)` (cy не входит; порядок вызовов сохранять).
5. Для каждой колонки `lx=0..31`, `lz=0..31`:
   - `gx = wx + lx`, `gz = wz + lz`.
   - `dist = Min(gx - span.OriginX, span.LastX - gx, gz - span.OriginZ, span.LastZ - gz)`.
   - `blend = (p.Fade > 0 && dist < p.Fade) ? (double)dist / p.Fade : 1.0`.
   - `h = p.Noise.FractalNoise(gx, gz, 4, p.Freq, p.Amp)`.
   - Если `p.Beautiful`:
     `h2 = p.Noise.FractalNoise(gx*0.5, gz*0.5, 2, p.Freq*0.5, p.Amp*0.5)`;
     `h = (h + h2) * 0.5`.
   - `surf = (int)((p.BaseH + (int)h) * blend + p.Flat * (1.0 - blend))`.
   - `heights[lx,lz] = surf`.
   - Если `p.Beautiful`:
     `rv = p.River.FractalNoise(gx*0.3, gz*0.3, 3, 0.08, 1.0)`;
     если `rv < -0.3 && surf > p.Water + 2`:
     `isRiver[lx,lz] = true; heights[lx,lz] = surf - p.RiverDepth`.
6. Если `p.Waterfall`, для `lx=1..30`, `lz=1..30`:
   `d = Max(Abs(heights[lx-1,lz] - heights[lx+1,lz]), Abs(heights[lx,lz-1] - heights[lx,lz+1]))`;
   если `d > 6 && heights[lx,lz] > p.Water + 5` → `isFall[lx,lz] = true`.
7. Для каждой колонки `lx, lz` и `ly=0..31`:
   - `gy = wy + ly`; `surf = heights[lx,lz]`; `idx = ly + lz*32 + lx*1024`.
   - `gy >= surf`:
     - `gy < p.Water` → `(Water, 0)`;
     - иначе если `isRiver[lx,lz] && gy < surf + p.RiverDepth` → `(Water, 0)`;
     - иначе → `(Air, p.Sun)`.
   - `gy == surf - 1`:
     - `snow = p.Amp >= 50 && gy > p.BaseH + p.Amp * 0.7`;
     - `top = snow ? Snow : ((isRiver[lx,lz] || surf <= p.Water + 2) ? Sand : Grass)`;
     - `(top, p.Sun)`.
   - `gy >= surf - 4` → `(Dirt, p.Sun)`.
   - иначе:
     - `(Stone, p.Sun)`;
     - `ov = p.Ore.Noise2D(gx*0.1 + ly*0.05, gz*0.1)`;
     - `ch = rnd.Next(100)` (ровно один вызов на каменный блок, не оптимизировать);
     - `ch < p.Gold && ov > 0.3` → Gold(12);
     - иначе `ch < p.Gold + p.Iron && ov > 0.1` → Iron(57);
     - иначе `ch < p.Gold + p.Iron + p.Coal` → Coal(21);
     - иначе остаётся Stone(8).
     - всем `data = p.Sun`.
   - Если `isFall[lx,lz] && gy < surf && gy >= surf - 15 && gy >= p.Water && blocks[idx].id == Air`
     → `(Water, 0)`.
8. `File.WriteAllBytes(chunkPath, PackRLE(blocks))` — только 5-байтовые runs.

Важно: `(int)h` и финальный `(int)(...)` — усечение к нулю, как в старом коде.
`Random(seed)` — seeded-конструктор .NET; не заменять на `Random.Shared`/shuffle.
Один и тот же `cx, cz` при разных `cy` даёт одну и ту же последовательность `rnd`
(cy в сид не входит) — это поведение старого кода.

## Режимы и действия
| Действие | mode | Beautiful | Sun | Amp | Удалять существующие |
|---|---|---|---|---|---|
| «Сгенерировать» (рельеф) | Terrain | false | 0 | из параметров | нет (skip) |
| «Поля» | Fields | false | 0 | 0 (принудительно) | нет (skip) |
| «КРАСИВЫЙ МИР» | Beautiful | true | из параметра | из параметра | нет (skip) |
| «Пересоздать с освещением» | Terrain | false | из параметра | из параметра | да (delete+create) |
| «Осветить» (Миры) | relight | — | из параметра | — | перезапись существующих |

«Плоская» в новый раздел не входит: это текущий `fill` в «Мирах».

## Свет и relight
Действие «Осветить чанки» теперь в разделе «Миры» (этап P1). `RelightOperation`
не меняется; ниже описан сам алгоритм.

- В генерации: `data = Sun` у воздуха, травы, земли, камня, руд, снега; у воды `data = 0`.
- `relight` берёт существующие чанки в span, читает `UnpackRLE`, ставит
  `data = (id == Water) ? 0 : Sun`, пишет `PackRLE`.
- `relight` не меняет id и не трогает missing. Файлы не в `bs-code-5` (md-4/unknown)
  не перепаковывать: пропуск + warning (старый код мог их испортить; это осознанное
  безопасное отличие).
- Старый `UnpackRLE` пропускает runs с `id > 500`; в новом порте это ошибка формата,
  а не «воздух»: чанк не перепаковывать, warning.

## План, skip/overwrite/rebuild, лимит
- `generate` по умолчанию: существующие `.chunk` → skip; missing → create.
- `--overwrite`: существующие → overwrite (с бэкапом), missing → create.
- `--rebuild`: существующие → delete, затем все → create (с бэкапом удаляемых).
- `--rebuild` важнее `--overwrite`, если переданы оба.
- Трогать только `.chunk`; `.chest` и `Sign` в span не изменяются.
- Всё через `OperationRunner`: plan (read-only) → backup → execute; lock, журнал, atomic.
  Для create-only бэкап пустой, но журнал пишется. dry-run не пишет ничего.
- Мягкий лимит `generate`/`relight` = 8192 чанка (как `MaxChunks`).
  - UI: при `span.Count > 8192` — предупреждение с двумя действиями:
    «Пропустить» = продолжить с введённым числом; «Ограничить» = обработать только
    первые 8192 чанка в порядке `span.Enumerate()` (X→Z→Y), `Span` для fade остаётся
    исходным; в отчёте `limited=true`, `planned=span.Count`, `processed=8192`.
  - CLI: без `--allow-over-limit` — exit 1; с флагом — как «Пропустить».
  - Остальные операции — жёсткий 8192.

## Heightmap (для 2D/3D-превью)
Чистая read-only функция Core, без записи файлов и без массива 32768:
- вход: `GenerationRequest` (span, параметры) и шаг выборки (например, 1 или 2 блока);
- выход: `OriginX`, `OriginZ`, `Width`, `Depth`, `MinY`, `MaxY`, `WaterLevel`,
  `SurfaceY[]`, `TopBlockId[]` (или эквивалент);
- поверхность считается **той же** формулой, что в `GenerateChunk` (включая fade,
  beautiful-сглаживание, реки и снег), иначе превью врёт;
- UI рисует 2D-срез и 3D-изометрию средствами Avalonia (`WriteableBitmap`/`DrawingContext`);
  GDI+/`System.Drawing` и Win32 F3/F4 не использовать;
- превью не должно блокировать UI: расчёт в фоне, отмена по смене параметров.

Размер области превью настраивается в UI (2/4/8/16/32 чанка по X/Z; `1` нормализуется
в `2`; Y из выбранного диапазона). «Шаг рендера» — «Авто» (карта ≤256×256) или явно
1..1024. Для скриптовых пресетов heightmap строит `ScriptPreview.Run` пробным
прогоном в памяти (skill `generation-presets`). Для `.bsbuild` — `BsBuildPreview.Run`
по верхним блокам архива, без записи.

## CLI (этап 13)
```
generate --world <path> --from "<X,Z,Y>" --to "<X,Z,Y>"
  --mode terrain|fields|beautiful
  [--preset "Снежные горы"|"Стандарт"|"Острова"|"Поля"]
  [--seed N] [--base-height N] [--amplitude N] [--frequency F]
  [--fade N] [--flat-height N] [--water-level N] [--river-depth N]
  [--coal N] [--iron N] [--gold N] [--waterfalls true|false] [--sun 0..15]
  [--overwrite] [--rebuild] [--allow-over-limit]
  [--dry-run] [--yes] [--json]

relight --world <path> --from "<X,Z,Y>" --to "<X,Z,Y>" --sun 0..15
  [--allow-over-limit] [--dry-run] [--yes] [--json]
```
HUD-порядок X, Z, Y; в файлах мир X, Y, Z. `--preset` задаёт значения, последующие
явные флаги их перекрывают. `--mode fields` принудительно ставит `amplitude = 0`.
`--mode terrain` по умолчанию `sun=0`; `--mode beautiful` по умолчанию `sun=1`;
`--sun` перекрывает дефолт. `--rebuild` включает удаление существующих.
Без `--yes` — только план, 0 записей.

## Приёмка (headless, синтетика)
- `SimpleNoise`: детерминизм на одном seed; отрицательные координаты; `FractalNoise` ==
  сумма октав.
- Сборка чанка: `sum(length) == 32768`; все runs 1..65535; формат `bs-code-5`; id ≠ 0;
  вода `data=0`, остальные `data=sun`.
- Чанк глубоко под поверхностью и высоко над поверхностью — солидный (1 run, 7 байт).
- Границы: поверхность в `gx=31` чанка A совпадает с `Heightmap` в `gx=31`; fade при
  `dist=0` даёт `surf=Flat`.
- Руды: при Coal/Iron/Gold=0 руд нет; при 100 — есть; Iron=57, Bark=13 не появляется.
- Снег: при `Amp>=50` и высоте выше `BaseH + Amp*0.7` верхний блок Snow(11).
- `relight`: air/stone data 0 → sun; water остаётся 0; md-4/unknown не изменён;
  missing пропущен.
- План: 3 существующих + 2 новых → skip 3/create 2; overwrite → overwrite 3/create 2;
  rebuild → delete 3/create 5; dry-run 0 изменений; backup/журнал для overwrite/delete.
- Лимит: 8193 → без `--allow-over-limit` exit 1; с флагом план 8193; UI «Ограничить» → 8192.
- `.chunk` побайтово: `2 + 5*runCount`; никаких 6-байтовых runs.

## Future (не портировать сейчас)
- «3D Модель (.vox)»: `VoxReader` в старом проекте не подключён, UI — «в разработке».
  Недостаточно данных; оставить future.
- «Импорт изображения»: «в разработке», алгоритма нет; future.
- Облака: контролы есть, реализации нет; не портировать.
