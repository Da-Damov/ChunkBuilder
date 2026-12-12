# cubic script для Zed

Подсветка синтаксиса, парные скобки, отступы и outline для `.cubic`.

## Что умеет

- Tree-sitter-грамматика cubic (в `tree-sitter-cubic/`): русские и английские
  ключевые слова, строки, числа, комментарии `#`, вызовы, словари, диапазоны.
- Подсветка (`languages/cubic/highlights.scm`), скобки (`brackets.scm`),
  структура файла (`outline.scm`).
- Автоотступ после строки, заканчивающейся `:`.

## Чего не умеет: валидация

Zed-расширения исполняются в WASM и не запускают внешние процессы; LSP для cubic
пока нет. Поэтому inline-диагностики (как в VS Code-расширении) здесь нет.

Можно запускать проверку задачей Zed в терминале. Пример `.zed/tasks.json`:

```json
[
  {
    "label": "cubic check",
    "command": "dotnet",
    "args": [
      "run",
      "--project",
      "$ZED_WORKTREE_ROOT/ChunkBuilder/src/ChunkBuilder.Cli",
      "--",
      "cubic",
      "check",
      "--scripts",
      "$ZED_DIRNAME",
      "--json"
    ]
  }
]
```

Это откроет вывод CLI в терминале, но не подчеркнёт ошибку в редакторе.

## Установка

1. В Zed: `zed: install dev extension` → выбрать папку `Extentions/Zed`.
2. Грамматика подтягивается из репозитория, указанного в `extension.toml`:
   `https://github.com/Da-Damov/ChunkBuilder`, ветка `slop`, путь
   `Extentions/Zed/tree-sitter-cubic`. Нужно, чтобы грамматика уже была в этой
   ветке.
3. Для локальной разработки без пуша укажите в `extension.toml` `file://` URL
   вашего чекаута и SHA коммита, где грамматика есть:
   ```toml
   [grammars.cubic]
   repository = "file:///home/user/Проекты/repo/ChunkBuilder"
   rev = "<git rev-parse HEAD>"
   path = "Extentions/Zed/tree-sitter-cubic"
   ```

Нужна версия Zed, которая поддерживает поле `path` в `[grammars.*]`.

## Обновление грамматики

```bash
cd Extentions/Zed/tree-sitter-cubic
npm install
npx tree-sitter generate
npx tree-sitter test
```

Корпус тестов — `test/corpus/basic.txt`. Грамматика намеренно строковая: блоки
cubic задаются отступами, а для подсветки достаточно токенов строки. Все текущие
примеры `.cubic` и встроенные пресеты разбираются без `ERROR`.
