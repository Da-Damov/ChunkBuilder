---
description: Переделка «Генерации», этап 3 — редактор пресета (designer)
agent: designer
---

Перед работой прочитать:

- `AGENTS.md`;
- `.opencode/plan/generation-rework-plan.md` §2 п.3;
- `.opencode/skill/generation-presets/ui-flow.md` §5, §11, §12;
- `.opencode/skill/generation-presets/preset-format.md` §4–§8;
- `.opencode/skill/ui-contracts/SKILL.md`.

Зависимости: этапы 1–2 выполнены. Ветка `slop`; незакоммиченные правки не
откатывать.

Задачи:

1. `PresetEditorView.axaml` — аккордеон без `ListBox`:
   - строки слоёв, скриптов, построек; раскрытие по «Настроить»/двойному клику;
   - `ItemsControl` + `ObservableCollection`, без выделения и `ScrollIntoView`.
2. Заголовок: «Имя пресета», Seed, Свет; без id/автора/описания/тегов.
3. Слой: чекбокс, имя, ↑↓, копия, x, настройки, «Узлов: N».
4. Скрипт: чекбокс, имя, ↑↓, копия, x, настройки; файл `.cubic` из `scripts/`,
   импорт `.cubic`, генератор, параметры.
5. Постройка: чекбокс, имя, ↑↓, копия, x, предпросмотр; для узла — настройки
   размещения. Локальные постройки слоя и общий пул.
6. Terrain-пресет: один слой + узел «Встроенный генератор»; добавление
   слоёв/скриптов/построек недоступно.
7. Автосохранение черновика (debounce 800–1000 мс); диагностика под редактором.
8. Предпросмотр `.bsbuild` через `BsBuildPreview` и `HeightmapPreview` (2D/3D).
9. Иконка: перенести `ChunkBuilder/icons/preview.png` в
   `src/ChunkBuilder.Ui/Assets/Icons/preview.png`; строку постройки рисовать с
   ней; после переноса папку `ChunkBuilder/icons` можно удалить.

Гейт: build, self-test, `dotnet test`. Отчёт по форме AGENTS.md. Коммит и push
в `slop`. Статус: `ready-for-game-test` или `blocked`.
