---
description: Этап 7b — создание мира, air-буфер, kill-layer
agent: coder
---

Skill: world-files (§Мета, §Буфер и kill-layer) + ops (§Операции create-world, §Безопасность) +
ui-contracts (WorldTemplatesService).

Сделай WorldCreator: meta точно по спецификации, непустая папка → отказ без подтверждения+бэкапа;
air-буфер кольцом (дефолт 5 чанков); kill-layer — фиксированный шаблон 4096 runs / 20482 байта,
константные runs, массив блоков не создавать; fallback солидная лава как опция.
Спавн: вход в порядке HUD X, Z, Y → last.pos в порядке мира X, Y, Z (HUD (sx, sz, sy) → мир (sx, sy, sz)). Опциональный import .bsbuild после создания.
Реализуй WorldTemplatesService.ListTemplates.
CLI create-world --folder --mode --seed --spawn-x/y/z [--time --buffer --kill-layer --light --import].
Headless: размеры meta 4/12/4/4; version без BOM/newline; HUD X,Z,Y (120,-30,64) → last.pos 120,64,-30;
буфер 5 вокруг 1 чанка → точное число файлов; kill-layer 20482 байта, runCount 4096,
первые runs (29,1,light),(1,8,0),(1,22,0),(1,22,0); непустая папка без подтверждения → отказ.
Игровой чеклист: мир в списке, режим верный, спавн на месте, вокруг пусто, падение убивает о kill-layer;
create-world + сразу import → постройка на месте.
Статус: ready-for-game-test.
