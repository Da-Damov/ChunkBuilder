---
description: Переделка «Генерации», этап 5 — багфиксы и состояние (designer)
agent: designer
---

Перед работой прочитать:

- `AGENTS.md`;
- `.opencode/plan/generation-rework-plan.md` §3 этап 5;
- `.opencode/skill/generation-presets/ui-flow.md` §12;
- `.opencode/skill/ui-contracts/SKILL.md`.

Зависимости: этапы 2–4 выполнены. Ветка `slop`; незакоммиченные правки не
откатывать.

Задачи:

1. Диапазон: отдельное состояние «Генерации», строковые буферы, не сбрасывать
   текст при невалидном вводе, не связывать с `HomeViewModel` «Миров».
2. Скачки UI: убрать `ListBox`-выделение и `ScrollIntoView`;
   `ScrollViewer.BringIntoViewOnFocusChange="False"`; точечные `OnPropertyChanged`;
   сохранять `ScrollViewer.Offset`.
3. После генерации: `RefreshAfterOperation` не перезагружает редактор, обновляет
   только пресеты/черновики; `SettingsChanged` не перезагружает редактор.
4. Черновики: автосейв каждой правки, восстановление последнего при старте,
   удаление после успешного сохранения/запуска.
5. Диалоги: отчёт и информационные окна — «Закрыть»; окна выбора — смысловые
   кнопки + «Отмена».

Гейт: build, self-test, `dotnet test`. Отчёт по форме AGENTS.md. Коммит и push
в `slop`. Статус: `ready-for-game-test` или `blocked`.
