---
description: Этап 7A — редактор мета-файлов существующего мира без изменения чанков
agent: coder
---

Skill: world-files (§Мета нового мира) + ops (§Безопасность, §CLI).
Разделы Air-буфер и kill-layer из world-files на этом этапе НЕ использовать.

Цель: позволить менять только mode, seed.txt и спавн (last.pos) существующего мира/шаблона
через мета-файлы. version, time.dat, beds, Plants доступны только для чтения и НЕ перезаписываются.
Чанки, сундуки, Sign и папки регионов не трогать.

Сделать в Core:
1. WorldMetaReader:
   - читает мета-файлы мира;
   - возвращает структуру с путями, размерами, значениями, предупреждениями;
   - version: текст, ожидаемо "2" без BOM/newline;
   - mode: только Story | Survival | Hardcore | Exploring;
   - seed.txt: текст, обязателен; если отсутствует — warning;
   - time.dat: float32 LE, ожидаемый размер 4;
   - last.pos: 3×float32 LE в порядке мира X Y Z, ожидаемый размер 12;
   - beds: int32 LE, ожидаемый размер 4;
   - Plants: int32 LE, ожидаемый размер 4;
   - если размер неожидаемый — поле помечается InvalidSize, запись запрещена без force.

2. WorldMetaEditor:
   - изменяет только mode, seed.txt и last.pos, и только явно переданные поля;
   - не трогает отсутствующие в команде поля;
   - version, time.dat, beds, Plants НЕ перезаписывает ни при каких флагах;
   - mode пишет английское значение без BOM и без перевода строки
     (Story = История, Exploring = Творческий; не путать местами);
   - seed.txt пишет переданный текст UTF-8 без BOM, без автоматического перевода строки;
   - last.pos принимает координаты в порядке HUD X, Z, Y и конвертирует в мир X, Y, Z:
     HUD (sx, sz, sy) -> world (sx, sy, sz);
   - перед записью использует BackupService и OperationRunner;
   - поддерживает dry-run;
   - после записи читает файлы обратно и сверяет значения;
   - не изменяет *.chunk, *.chest, Sign, регионы, а также version, time.dat, beds, Plants.

3. Публичный DTO для UI по ui-contracts:
   record WorldMetaInfo(
       string WorldPath,
       string Version,
       string Mode,
       string Seed,
       float Time,
       int SpawnWorldX,
       int SpawnWorldY,
       int SpawnWorldZ,
       int Beds,
       int Plants,
       List<string> Warnings,
       List<string> InvalidFields
   );
   WorldMetaInfo ReadMeta(string worldRoot);
   OperationPlan PlanMetaEdit(...);
   OperationResult ApplyMetaEdit(..., CancellationToken ct, IProgress<OperationProgress> progress);

4. CLI:
   world meta show --world <path> [--json]
   world meta set --world <path>
       [--mode Story|Survival|Hardcore|Exploring]
       [--seed <text>]
       [--spawn-x <int> --spawn-y <int> --spawn-z <int>]  # x=HUD X, y=HUD Z (глубина), z=HUD Y (высота)
       [--force-unknown-meta]
       [--dry-run]
       [--yes]
       [--json]

   Флагов --set-version, --time, --beds, --plants нет: эти файлы редактор не перезаписывает.
   Без --yes только план, 0 записей.
   Без явного флага поле не меняется.
   --spawn-* принимаются в порядке HUD/FPS X, Z, Y (второе — мировая Z, третье — мировая Y)
   и сохраняются в last.pos в порядке мира X, Y, Z.

Headless-приёмка:
- ReadMeta на TestWorld возвращает корректные значения и размеры (включая read-only поля).
- Set mode=Exploring меняет только mode, остальные файлы побайтно не изменились.
- Set seed меняет только seed.txt, UTF-8 без BOM, без лишнего newline.
- Set spawn HUD X,Z,Y = (120, -30, 64) даёт last.pos (мир X,Y,Z): 120, 64, -30.
- version, time.dat, beds, Plants побайтно не меняются после любого meta set (флагов записи нет).
- CLI отклоняет --set-version, --time, --beds, --plants как неизвестные флаги.
- Неизвестный размер last.pos → InvalidField, запись отклоняется без --force-unknown-meta.
- Dry-run не меняет файлы и не пишет бэкап/журнал.
- Обычная запись создаёт backup только затронутых мета-файлов.
- После записи repeat-read validation проходит.
- Ни один *.chunk, *.chest, Sign не изменён.
- Все прежние SelfTest-проверки проходят.

Добавить в SelfTest:
- создание временного мира только с мета-файлами;
- round-trip WorldMetaReader/Editor;
- проверка HUD->world spawn conversion;
- проверка отказа при неизвестном размере мета-файла;
- проверка, что edit meta не трогает фиктивный .chunk рядом.

Игровой чеклист:
1. Скопировать существующий мир.
2. world meta show → JSON соответствует миру.
3. Изменить mode на Exploring (Творческий) → в игре режим сменился; Story = История.
4. Изменить seed.txt → старые чанки не исчезли; новые отдалённые чанки генерируются по новому seed.
5. Изменить spawn через --spawn-x/y/z (HUD X,Z,Y) → игрок появляется в ожидаемой точке.
6. Убедиться, что version, time.dat, beds, Plants, постройки и чанки не изменились.

Статус: ready-for-game-test.