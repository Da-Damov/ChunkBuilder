---
description: Прогнать read-only верификацию на реальном мире и вернуть JSON для пересылки
agent: coder
---

$1 — тип (chunk|sign|chest|world), $2 — путь. Запусти через shell и верни ТОЛЬКО JSON:
- chunk: !`dotnet run --project ChunkBuilder/src/ChunkBuilder.Cli -- chunk-info --file "$2" --json`
- sign:  !`... -- sign verify --world "$2" --json`
- chest: !`... -- chest verify --world "$2" --json`
- world: !`... -- validate --world "$2" --json`

Ничего не пиши на диск. Если вывод не JSON — верни сырой вывод и укажи причину.
Интерпретация: format=unknown или md-4 на игровом чанке → шлюз этапа 1 не пройден.
sign verify ok=false → править парсер только по firstDiff, формат не угадывать.
