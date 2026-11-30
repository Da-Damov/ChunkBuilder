# Кроссплатформеный Генератор чанков на AvaloniaUI
Генератор чанков для игры **Block Story**, работает на Android (7.0 и выше), Windows, Linux

## Возможности
1) Генерация чанков, заполненных какими-то блоками
2) Экспорт/импорт построек из мира в формате **.bsproj**
3) Перенос построек из мира в мир
4) Генерация сундуков с лутом
5) Бекапы

## Сборка и запуск под Linux
Требуется .NET SDK 11.

## Сборка артефактов

Headless-скрипт собирает Self-contained single-file для десктопа и APK для Android.
Иконки приложения лежат в проектах: ICO встроен в exe, PNG используется для окна
и Linux-лаунчера, mipmap-набор — для APK.

```bash
cd ChunkBuilder
./packaging/build-artifacts.sh linux     # artifacts/dist/ChunkBuilder-linux-x64.zip
./packaging/build-artifacts.sh windows   # artifacts/dist/ChunkBuilder-win-x64.zip
./packaging/build-artifacts.sh android   # artifacts/dist/android/ChunkBuilder-1.0-debug.apk
./packaging/build-artifacts.sh all
```

Результат и контрольные суммы лежат в `artifacts/dist/`. `packaging/linux/install-launcher.sh`
устанавливает `.desktop`-файл и иконку `chunkbuilder.png` в hicolor. Суммы пересчитываются после каждой сборки:

```bash
cd artifacts/dist && sha256sum -c SHA256SUMS.txt
```

### Что нужно

| Платформа | Требования | Артефакт |
| --- | --- | --- |
| Linux x64 | .NET SDK 11, python3 | `ChunkBuilder-linux-x64.zip` (внутри `ChunkBuilderApp`, `ChunkBuilder.png`, `README.txt`) |
| Windows x64 | .NET SDK 11, python3 | `ChunkBuilder-win-x64.zip` (внутри `ChunkBuilderApp.exe`, `README.txt`) |
| Android (min 7.0, api 24; Universal: armeabi-v7a + arm64-v8a; target api 37) | .NET SDK 11 + workload `net11.0-android`, JDK, Android SDK (платформа `android-37`) | `android/ChunkBuilder-1.0-debug.apk` |

APK собирается с отладочной подписью Android Debug (для боковой установки, не для магазина):
релизный keystore в проекте не определён. publishing-вызов для Android —
`dotnet publish src/ChunkBuilder.Android/ChunkBuilder.Android.csproj -c Release -f net11.0-android`,
после чего скрипт копирует `com.chunkbuilder.app-Signed.apk` из
`src/ChunkBuilder.Android/bin/Release/net11.0-android/` в `artifacts/dist/android/`.
Universal-ABI (`android-arm;android-arm64`) заданы в `Directory.Build.props`
только для Android-проекта; на Core/CLI они не распространяются.

### Проверки без игры

```bash
dotnet build ChunkBuilder.slnx -c Release
CHUNK_EDITOR_SELFTEST=1 dotnet src/ChunkBuilder.Cli/bin/Release/net8.0/ChunkBuilder.Cli.dll
```

Скрипт дополнительно проверяет magic байтов исполняемого файла, состав zip/apk и
пересчитывает SHA256. Запуск GUI и поведение в игре здесь не проверяются.

