---
description: Этап 3 — экспорт .bsbuild v1
agent: coder
---

Skill: ops (§.bsbuild, §Операции).

Сделай BsBuildWriter: raw chunks + chests + Sign целиком + manifest.files с sha256
(отдельного checksums.json нет). Отбор: span.Enumerate(), только существующие чанки (пропуски в отчёт);
.chest по имени gx_gy_gz → >>5 ∈ span; Sign целиком. Валидация чанка: bs-code-5 / md-4
(per-file format + warning) / unknown (пропуск + отчёт). Мир не менять, журнал писать.
CLI export --world --from --to --out [--json].
Headless: 2×1×2 → байты 1:1, sha256 сходятся; chest внутри/снаружи span, включая отрицательные;
обрезанный → unknown и не упакован; md-4 помечен per-file; в manifest нет абсолютных путей;
мир побайтно не изменился.
Игровой чеклист: .bsbuild открывается архиватором, структура видна; мир не изменился.
Статус: ready-for-game-test.
