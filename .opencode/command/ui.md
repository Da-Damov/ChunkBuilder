---
description: Собрать полный Avalonia UI (Desktop + Android) поверх готового Core
agent: designer
---

Skill: ui-contracts (полностью). Визуальный эталон — текущий UI приложения.

Сделай: src/ChunkBuilder.Ui (App.axaml, окна, ViewModels, конвертеры), src/ChunkBuilder.Desktop,
src/ChunkBuilder.Android; добавь их в sln. FluentTheme, Inter, русский UI, мин. размер окна 780x760.
Разделы: Миры (заполнение/вырезание/экспорт/копирование, Сундуки, Таблички), Генерация
(рельеф/поля/красивый мир, пресеты, 2D/3D-превью, освещение — stage14), Создать (шаблоны),
Редактор, Бэкапы, Импорт, Настройки. Раздел «Генерация» — отдельный; «Заполнить» в «Мирах»
не заменять.
ViewModels инжектят сервисы Core, подписываются на ProgressChanged/OperationCompleted/*Changed,
при смене активного мира обновляют все списки. Кнопка «Отмена» → CancellationTokenSource.
Диалоги — свой модальный Window. Пикеры — StorageProvider. Drag-drop: папка → мир, .bsbuild → импорт;
на Android скрывать. Android: SAF + копирование мира в приватный каталог через WorldTransfer,
TryGetLocalPath == null → потоки.
Core и Cli не правь. Если нужного метода в Core нет — не придумывай его в UI, верни список
запрашиваемых методов для coder (согласно ui-contracts).
Приёмка: build Desktop ok; Android build ok или явная ошибка отсутствия workload.
