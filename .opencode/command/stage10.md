---
description: Этап 10 — настройки, недавние миры, ротация бэкапов, OperationPlan
agent: coder
---

Skill: ui-contracts (полностью) + ops (§Пути данных, §Безопасность).

Сделай SettingsService (атомарная запись, битый JSON → recreate + .bad), RecentWorldsService
(дедуп, LRU, лимит 10, проверка существования, событие), BackupRotation (лимит, текущий бэкап
неприкосновенен, факт удаления в журнал), OperationPlan DTO как стабильный контракт превью.
CLI config get/set/list, recent list/add/remove.
Headless: settings round-trip + восстановление .bad; recent дедуп/лимит/порядок;
ротация оставляет N самых новых, текущий цел; план (0,0,0)-(32,0,0) → 2 чанка, блоки 0..63.
Игровых проверок нет. Статус: ready.
