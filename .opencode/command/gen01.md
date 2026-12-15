---
description: Переделка «Генерации», этап 1 — Core/Scripting-контракты (coder)
agent: coder
---

Перед работой прочитать:

- `AGENTS.md` (правила, замороженные инварианты);
- `.opencode/plan/generation-rework-plan.md` (решения и структура экрана);
- `.opencode/plan/generation-rework-start.md` (порядок и гейты);
- `.opencode/skill/generation-presets/preset-format.md`, `SKILL.md`;
- `.opencode/skill/cubic-script/` (хост/компилятор), `chunk-generator`, `ops`.

Рабочая ветка — `slop`, HEAD `489b1bb`, рабочее дерево чистое. Если появились
незакоммиченные правки — работать поверх, **не делать** `git reset`,
`git checkout --`, `git clean`.

Задачи этапа 1:

1. Модель: `PresetNode.Enabled = true`; `PresetLayer.DisabledBuilds`;
   `PresetNodeKind.Terrain` + `TerrainPresetSettings` на узле; старый JSON читается,
   неизвестные поля сохраняются (включая вложенные `terrain`/`run`/`placement`).
2. Компилятор/валидатор: отключённые слои/узлы/постройки не компилируются;
   terrain-узел ровно один, только `runtime=terrain`, без script/build-узлов;
   `PresetOperation` строит `GenerationRequest` из узла, `manifest.terrain` — fallback;
   паритетный тест старого и нового terrain.
3. Черновики: `.draft/<id>/` — полная папка; `ListDrafts`, `LoadDraft(id)`,
   `SaveDraft(manifest, id)`, `DeleteDraft(id)`, `PromoteDraft`; миграция старого
   одиночного `.draft/preset.json`; копирование ассетов при форке.
4. Имена: `NameExists` без учёта регистра; `FreeName` → `{Имя}-0001`…; `FreeId`
   проверяет и файлы, и папки.
5. `BsBuildPreview` → `Heightmap` по верхним блокам архива, без записи, с отменой.
6. Потоки: `0` = «Все» = `Environment.ProcessorCount`, явно 1..CPU; на Android ≤ 4;
   `Settings`, CLI — те же границы; `PresetOperation.BuildPlan` принимает seed/light.
7. `PresetRunSettings.Overwrite = true`; старые пресеты без `run` → `true`, явный
   `false` сохраняется.
8. CLI: `preset run --threads 0..CPU`; `preset check` не падает на terrain-узле.
9. Тесты Core/Scripting на всё перечисленное.

Гейт: `dotnet build`; `CHUNK_EDITOR_SELFTEST=1 dotnet run --project src/ChunkBuilder.Cli`;
`dotnet test`. Отчёт по форме AGENTS.md. Коммит и push в `slop` (не `main`).
Статус: `ready-for-game-test` или `blocked`.
