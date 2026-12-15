# cubic script для VS Code / VSCodium

Подсветка синтаксиса, сниппеты и проверка `.cubic` через `ChunkBuilder.Cli`.

## Что умеет

- Подсветка `cubic script` (русские и английские ключевые слова, строки, числа,
  комментарии `#`, методы чанка, встроенные функции, `@генератор`).
- Сниппеты: генератор, цикл, вставка постройки.
- Проверка через существующий CLI (`cubic check --json`): ошибки и предупреждения
  показываются в Problems и подчёркиваются в файле.
- Проверка выполняется по папке скриптов, поэтому импортируемые модули рядом
  должны быть видны компилятору.

## Требования

- VS Code или VSCodium 1.85+.
- Собранный `ChunkBuilder.Cli` (net8.0). Расширение не содержит собственного парсера:
  оно вызывает тот же CLI, что и разработчик.

## Установка для разработки

```bash
# VS Code
code --extensionDevelopmentPath="/home/user/Проекты/repo/ChunkBuilder/Extentions/VS Code"

# VSCodium
codium --extensionDevelopmentPath="/home/user/Проекты/repo/ChunkBuilder/Extentions/VS Code"
```

Либо скопировать папку в каталог расширений редактора и перезапустить его.

## Настройки

```jsonc
{
  // Исполняемый файл CLI
  "cubic.cliPath": "/home/user/Проекты/repo/ChunkBuilder/src/ChunkBuilder.Cli/bin/Debug/net8.0/ChunkBuilder.Cli",

  // Или dll (тогда вызывается dotnet)
  // "cubic.cliPath": "/home/user/Проекты/repo/ChunkBuilder/src/ChunkBuilder.Cli/bin/Debug/net8.0/ChunkBuilder.Cli.dll",

  // Необязательно: что проверять. Пусто = папка текущего файла.
  "cubic.scriptsRoot": "${workspaceFolder}/ChunkBuilder/примеры/поверхность",

  "cubic.validateOnSave": true,
  "cubic.validateOnOpen": true,
  "cubic.timeoutMs": 30000
}
```

`cubic.cliArgs` добавляет аргументы перед `cubic`, например
`["--backup-root", "/tmp/chunkbuilder"]`, если CLI запускается из другого рабочего каталога.

Если `cubic.cliPath` пуст, подсветка и сниппеты работают, а проверка выключена.

## Команды

- `cubic: проверить скрипты` — проверить активный файл/папку.
- `cubic: показать журнал` — открыть вывод и повторить проверку.

## Тесты

Зависимостей нет, тестируется только чистая часть и статические файлы:

```bash
cd "Extentions/VS Code"
npm test
```

## Публикация

```bash
npx @vscode/vsce package
```

VSIX можно отдать пользователю или установить через `code --install-extension`.
