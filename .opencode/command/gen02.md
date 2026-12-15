---
description: Переделка «Генерации», этап 2 — каркас UI (designer)
agent: designer
---

Перед работой прочитать:

- `AGENTS.md`;
- `.opencode/plan/generation-rework-plan.md` §2 (структура экрана 1–7);
- `.opencode/skill/generation-presets/ui-flow.md`;
- `.opencode/skill/ui-contracts/SKILL.md`;
- `.opencode/skill/generation-presets/roadmap.md` (этап 2).

Зависимость: этап 1 (Core/Scripting-контракты) выполнен. Ветка `slop`; коммит
только туда. Незакоммиченные правки не откатывать — работать поверх.

Задачи:

1. `GenerationView.axaml` — порядок: Мир → Диапазон чанков → Настройка пресета →
   Превью → Диагностика → План → Запуск.
2. Убрать `PresetBrowserView`/`PresetBrowserViewModel` с экрана. Новый
   `PresetPickerViewModel`: «Свой», «Черновики», готовые пресеты, меню «…»,
   список черновиков, кнопка «Сохранить Пресет».
3. «Мир»: «Имя мира», «Сид» + «Случайно», «Версия» друг под другом; убрать
   `(version)`/`(seed.txt)`; выпадающий список пресетов на всю ширину.
4. Новый `ChunkRangeState`/`ChunkRangeViewModel`: «Координаты / Чанки»; координаты
   X, Z, Y; чанки X, Y, Z; строковые буферы; без сброса.
5. Подключить `PresetEditorViewModel`, `ScriptPreviewViewModel`, диагностику, план,
   запуск.
6. Смена раздела и `RefreshAfterOperation` не пересоздают состояние.

Гейт: build, self-test, `dotnet test`. Отчёт по форме AGENTS.md. Коммит и push
в `slop`. Статус: `ready-for-game-test` или `blocked`.
