---
description: Этап 1 — каркас, порт Core, CLI fill, chunk-info, проверка формата
agent: coder
---

Skill: ops (разделы CLI и команды верификации).

Сделай:
1. ChunkBuilder/: sln, src/ChunkBuilder.Core (net8.0, только BCL), src/ChunkBuilder.Cli. UI не создавать.
2. Порт из FormsOldChunkBuilder/: ChunkFiles, HudPoint, ChunkSpan, BlockCatalog, AirLights,
   резолвер блока (ResolveBlock/ValueAfter/FindName/FindField/FindId), CleanPath, SelfTest
   без WinForms-частей (CheckLayout/Field/FindBrowse удалить, остальные проверки дословно).
   Namespace ChunkBuilder. ResolveWorldFolder не портировать. Русские строки сохранить.
   BlockCatalog.cs/AirLights.cs отсутствуют → «Недостаточно данных», стоп.
3. CLI fill: --world --from --to (HUD в порядке X, Z, Y; пусто=1 чанк) --block (id|имя) --data 0..255
   --light (для Air) --yes --dry-run --json. HUD (sx, sz, sy) → мир (sx, sy, sz); в файлах мир X, Y, Z.
   Валидация: путь существует, парсинг HUD, блок найден, MaxChunks; id 0 → отказ;
   seed.txt нет → warning; id≥251 и advisory-наборы → warning.
   Без --yes — только план.
4. Команда selftest + env CHUNK_EDITOR_SELFTEST.
5. TestWorld-фикстура во временной папке для headless-приёмок.
6. CLI chunk-info --file [--json]: заголовки runs + арифметика размера, без массива блоков.

Headless-приёмка: build ok; selftest «ok»; fill Air/Stone → 7 байт == CreatePayload;
dry-run 0 записей; автоподъёма к родителю нет; chunk-info верен на синтетике (5N/4N/unknown).

Игровой чеклист: (1) chunk-info на .chunk, созданном САМОЙ ИГРОЙ → JSON. Это шлюз гипотезы 2+5N:
verdict=unknown или format=md-4 → СТОП, этапы 3–5 не строить. (2) На копии мира: fill Stone →
блок на месте; Air(SUN) → пусто, ландшафт не вернулся.
Статус: ready-for-game-test.
