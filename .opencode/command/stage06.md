---
description: Этап 6 — Sign: парсер, билдер, round-trip gate (шлюз)
agent: coder
---

Skill: sign-format (полностью) + ops (§.bsbuild v2, §Коллизии) + ui-contracts (SignService).

Сделай SignFile.Parse/Build по константам дословно. Gate Build(Parse(file))==file → CanRewrite;
провал → отчёт о первом расхождении (offset, expected, actual, windowHex ≤64 байта), файл не менять.
Реализуй SignService.ListSigns. .bsbuild v2: + signs.json, чтение v1 сохранено.
Экспорт: отбор записей по span. Импорт: сдвиг offset×32, дедуп, skip|overwrite; CanRewrite=false → не трогать.
Cut: чистка записей области только при gate ok.
CLI sign list/verify/add/set/remove --world.
Headless (только синтетика): 0/1/5/17 записей round-trip; кириллица >127 байт (7-бит длина);
отбор по отрицательным координатам; сдвиг ровно 32×offset; испорченный маркер → CanRewrite=false, 0 изменений.
Шлюз на реальном файле агент проверить НЕ может.
Игровой чеклист: sign verify на мире с табличками → JSON. ok → перенос/чистка в игре
(табличка A→B со смещением, cut: чужие таблички целы). fail → прислать firstDiff,
править парсер только по этим байтам.
Статус: ready-for-game-test (шлюз).
