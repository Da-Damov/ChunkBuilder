---
description: Этап 11 — агентский API: единый контракт CLI, describe, batch, allow-root
agent: coder
---

Skill: ops (§CLI полностью).

Приведи все команды к контракту: флаги, --json schemaVersion=1, exit-коды, логи в stderr.
describe (возможности, лимиты, форматы, команды, схема batch). batch --file (stopOnError дефолт |
continueOnError, своя бэкап+отчёт на операцию). --allow-root (сравнение после GetFullPath).
SIGINT/SIGTERM → cancel → exit 4. Идемпотентность fill/import/cut.
Headless: каждая команда без --yes → 0 изменений (снимок состояния папки); --json парсится, stdout чист;
битый архив → 1, отмена → 4, partial → 3; batch из 3 операций с ошибкой во 2-й: stop останавливает,
continue выполняет 3-ю; allow-root отклоняет запись наружу; describe покрывает все команды.
Игровой чеклист: batch create-world→import→validate на копии мира → сверить в игре;
Ctrl+C на долгой операции → restore → мир цел.
Статус: ready-for-game-test.
