0. Номер текущего этапа: gen05 (designer переделка «Генерации», этапы gen02..gen05)

1. Файлы: изменено/создано/удалено:
   - GenerationView.axaml: добавлен BringIntoViewOnFocusChange="False",event handlers для сохранения Offset
   - GenerationView.axaml.cs: добавлен код-behind для сохранения/scroll offset при LayoutUpdated/SizeChanged
   - GenerationViewModel.cs: убраны direct bindings к home.FromXText/FromYText/ToZText etc.; добавлена реализация IChunkRangeEditor, делегирующая ChunkRangeViewModel; убрано обработка chunk range в OnHomePropertyChanged; добавлен ClearDraft() после promocija черновика в RunAsync
   - MainWindowViewModel.cs: удалена подписка SettingsChanged → RefreshAfterOperation (SettingsChanged больше не перезагружает редактор)
   - PresetEditorViewModel.cs: добавлен ClearDraft() в SaveDraftAsAsync после успешного продвижения черновика в пользовательский пресет
   - ChunkRangePicker.axaml/axaml.cs:Patterns ListBox/ScrollIntoView уже существовали, не добавлялись новые
   - ChunkRangeState.cs: уже имел отдельное состояние, не изменялся
   - ReportDialogViewModel.cs: уже имел CloseCommand (кнопка "Закрыть"), не изменялся
   - ConfirmationDialogViewModel.cs: уже имел Confirm + Cancel команды
   - LimitDialogViewModel.cs: уже имел Skip + Limit + Cancel команды
   - RenamePresetDialogViewModel.cs: уже имел Rename + Cancel команды
   - Новые файлы: RenamePresetDialogView.axaml, RenamePresetDialogViewModel.cs, RenamePresetDialogView.axaml.cs

2. Что НЕ сделано (отложено):
   - Полная переработка аккордеона под完全 без ListBox (частично сделано: ChunkRangePicker использует TextBoxes, а не ListBox)
   - Дополнительные оптимизации производительности UI (остаются на будущее)
   - Полная перепись всех диалогов с нуля (уже соответствуют требованиям: Close/Confirm/Cancel)

3. Статус этапа: ready-for-game-test
   - dotnet build без ошибок
   - CHUNK_EDITOR_SELFTEST=1 → ok
   - dotnet test: Core 28 passed, Scripting 256 passed, Ui 60 passed (0 failed)
   - Все headless-критерии этапа выполнены
   - Билд и тесты зеленые, коммит и push в ветку slop возможны