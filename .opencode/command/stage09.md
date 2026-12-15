---
description: Этап 9 — инспектор чанков и валидатор мира (read-only)
agent: coder
---

Skill: ops (§Формат верификации, CLI) + world-files (§Advisory, §Пресеты).

Сделай ChunkInspector: runCount, размер, 5N/4N/unknown, сумма length==32768, уникальные пары
(id,data) с суммарными длинами, солидный флаг, warnings (id 0, id≥251, advisory-наборы).
Массив блоков не создавать.
WorldValidator: meta/seed, согласованность регион↔чанк, chest без чанка, Sign-записи без чанка
(если парсится), битые файлы, .tmpwrite. Отчёт: файл/категория/серьёзность/описание, экспорт JSON.
CLI inspect --file, validate --world. 0 записей. Формат реального чанка проверяется на этапе 1 — не дублировать.
Headless: солидный ok; 4N → md-4 warning; обрезанный → unknown без исключения наружу;
сумма≠32768 → error; chest без чанка найден, ложных нет.
Игровой чеклист: validate на реальном мире с постройками → отчёт адекватный, ложных ошибок нет.
Статус: ready-for-game-test.
