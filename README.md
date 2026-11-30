# Кроссплатформеный Генератор чанков на AvaloniaUI
Генератор чанков для игры **Block Story**, работает на Android (7.0 и выше), Windows, Linux

## Возможности
1) Генерация чанков, заполненных какими-то блоками
2) Экспорт/импорт построек из мира в формате **.bsproj**
3) Перенос построек из мира в мир
4) Генерация сундуков с лутом
5) Бекапы

## Сборка артефактов

Скрипты собирающие артефакты для десктопа и APK для Android:

```bash
cd ChunkBuilder
./packaging/build-artifacts.sh linux     # artifacts/dist/ChunkBuilder-linux-x64.zip
./packaging/build-artifacts.sh windows   # artifacts/dist/ChunkBuilder-win-x64.zip
./packaging/build-artifacts.sh android   # artifacts/dist/android/ChunkBuilder-1.0-debug.apk
./packaging/build-artifacts.sh all
```

### Что нужно

| Платформа | Требования | Артефакт |
| --- | --- | --- |
| Linux x64 | .NET SDK 11, python3 | `ChunkBuilder-linux-x64.zip` (внутри `ChunkBuilderApp`, `README.txt`) |
| Windows x64 | .NET SDK 11, python3 | `ChunkBuilder-win-x64.zip` (внутри `ChunkBuilderApp.exe`, `README.txt`) |
| Android (min 7.0, api 24) | .NET SDK 11 + workload `net11.0-android`, JDK, Android SDK (платформа `android-37`) | `android/ChunkBuilder-1.0-debug.apk` |


