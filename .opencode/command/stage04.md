---
description: Этап 4 — импорт .bsbuild и копирование мир→мир
agent: coder
---

Skill: ops (§.bsbuild, §Операции, §Коллизии, §Безопасность).

Сделай BsBuildReader: валидация ДО записи (версия, zip-slip, лимиты записей/размера, sha256,
размеры чанков); провал → отказ целиком. Import: offset в чанках (×32), пересчёт имён и регионов,
коллизии по дефолтам, chest rename со сдвигом, Sign: skip если есть в цели / raw-copy если нет.
md-4 → raw-copy + warning. Copy = export во временный .bsbuild в data → import → temp удалить в finally.
CLI import (--file --offset-cx/cy/cz --chunk-conflict --chest-conflict), copy (--source-world --from --to
--target-world --offset-*).
Headless: round-trip в пустой мир offset 0 → байты 1:1; offset(+1,-1,+2) → имена/регионы верны;
chest сдвинут на 32×offset; "../../evil" и битый sha256 → отказ, мир не тронут; Sign цели не изменён;
dry-run 0 файлов.
Игровой чеклист: постройка A→B со смещением на месте целиком; импорт в занятую область → replace,
restore возвращает старое; сундук сверить с отчётом.
Статус: ready-for-game-test.
