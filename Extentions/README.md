# Extentions

Расширения редакторов для языка `cubic script` (ChunkBuilder).

| Папка | Редактор | Что даёт |
|---|---|---|
| `VS Code/` | VS Code, VSCodium | Подсветка, сниппеты, диагностика через `ChunkBuilder.Cli` |
| `Zed/` | Zed | Подсветка, скобки, отступы, outline (Tree-sitter) |

Подробности — в README каждой папки.

## Быстрый старт

```bash
# VS Code / VSCodium: запуск из исходников
code --extensionDevelopmentPath="$PWD/VS Code"

# Zed: zed: install dev extension → выбрать папку Zed
```

Для проверки в VS Code нужен собранный `ChunkBuilder.Cli` и настройка
`cubic.cliPath`. Zed-расширение валидацию не выполняет (см. `Zed/README.md`).
