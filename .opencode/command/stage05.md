---
description: Этап 5 — cut (вырезание в .bsbuild)
agent: coder
---

Skill: ops (§Операции cut, §Безопасность).

Сделай двухфазный cut: A — экспорт + верификация архива (провал → мир не тронут);
B — replace чанков на Air(1,light, дефолт SUN) + delete их .chest. Бэкап до B, включая Sign и chests.
Sign не трогать (этап 6), warning в отчёт.
CLI cut --world --from --to --out --light [--dry-run --yes --json].
Headless: после cut файлы == CreatePayload(1,light), 7 байт; chests области удалены, соседние целы;
архив содержит ИСХОДНЫЕ байты; ошибка записи архива → мир не тронут; restore возвращает чанки+chests.
Игровой чеклист: вырезка → пусто, ландшафт не пророс; импорт обратно offset 0 → постройка вернулась;
restore → всё как было, включая сундуки.
Статус: ready-for-game-test.
