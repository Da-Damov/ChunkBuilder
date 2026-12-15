---
description: Этап 2 — бэкапы, журнал, restore, atomic, lock, OperationRunner
agent: coder
---

Skill: ops (полностью) + ui-contracts (BackupService, OperationRunner).

Сделай: BackupService, Journal, RestoreService, AtomicFile (+очистка .tmpwrite при старте),
WorldLock, OperationRunner (progress/cancel/continue-on-error/dry-run).
Порядок plan → backup → execute; dry-run не пишет бэкап и журнал. Переведи fill на runner.
Реализуй контракты §BackupService и §OperationRunner из ui-contracts.
CLI: backup list, restore --backup <path> --yes.
Headless-приёмка: бэкап 3 чанков == исходные байты; restore побайтно + удаление created;
0 tmpwrite после записи; отмена на 2/5 → cancelled, 2 записано, 3 в отчёте; dry-run 0 изменений;
повторный lock отклонён; прежние проверки целы.
Игровой чеклист: перезапись чанка с постройкой → restore → постройка вернулась;
отмена на середине → часть чанков новая, часть старая, битых нет.
Статус: ready-for-game-test.
