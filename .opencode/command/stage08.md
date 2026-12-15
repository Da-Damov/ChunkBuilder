---
description: Этап 8 — редактор сундуков (backend) и пресеты data
agent: coder
---

Skill: world-files (§.chest, §Пресеты, §Advisory) + ops (§Безопасность) + ui-contracts (ChestService).

Сделай ChestFile.Parse/Build + gate round-trip; имя >255 байт UTF-8 → ошибка; gate fail → raw-copy+warning.
ChestService.ListChests. Сервисы list/show/create/set/add/remove по координатам HUD (порядок X, Z, Y; в файлах мир X, Y, Z);
проверка «chest без чанка» — только наличие файла чанка. Пресеты и advisory-наборы как данные
(пара id+data, текст подсказки, список warning'ов).
CLI chest list/show/create/set/add/remove/verify --world.
Headless: round-trip 0/1/30 предметов; имя 256 байт → ошибка; путь для отрицательных координат верен;
пресеты дают (72,128)/(79,mob)/(1,light) раздельно; правка chest не меняет .chunk.
Игровой чеклист: chest verify на реальном мире → JSON; chest с 2–3 известными предметами →
открывается, предметы на месте; изменение count видно в игре.
Статус: ready-for-game-test.
