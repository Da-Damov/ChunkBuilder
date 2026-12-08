using ChunkBuilder.Models;
using ChunkBuilder.Scripting;
using ChunkBuilder.ViewModels.Dialogs;

namespace ChunkBuilder.Services;

/// <summary>Выбор при превышении мягкого лимита чанков: продолжить целиком или обработать первые 8192.</summary>
public enum LimitChoice
{
    /// <summary>«Пропустить»: продолжить с введённым числом чанков.</summary>
    ProcessAll,

    /// <summary>«Ограничить»: обработать первые 8192 чанка в порядке перечисления диапазона.</summary>
    Limit
}

/// <summary>Модальные диалоги и системные пикеры поверх приложения (свой Window, не MessageBox).</summary>
public interface IDialogService
{
    /// <summary>
    /// Диапазон больше мягкого лимита: «Пропустить» (весь диапазон) или «Ограничить»
    /// (первые <paramref name="limit"/> чанков). null — пользователь закрыл диалог.
    /// </summary>
    Task<LimitChoice?> ConfirmLimitAsync(long planned, long limit, CancellationToken ct);

    Task<bool> ConfirmAsync(string title, string message, CancellationToken ct,
        string confirmLabel = "Продолжить", bool danger = false);

    Task ShowReportAsync(OperationReportUi report, CancellationToken ct);

    /// <summary>Папка мира или иной каталог. Возвращает путь только если он локальный.</summary>
    Task<string?> PickFolderAsync(string title, CancellationToken ct);

    /// <summary>.bsbuild: возвращает локальный путь либо null (Android SAF — через потоки).</summary>
    Task<string?> PickFileAsync(string title, string filterPattern, CancellationToken ct);

    /// <summary>Диалог сохранения .bsbuild с локальным путём, если он доступен.</summary>
    Task<string?> PickSaveFileAsync(string suggestedName, CancellationToken ct);

    /// <summary>Поток .bsbuild для Android SAF, когда TryGetLocalPath() вернул null.</summary>
    Task<Stream?> PickFileStreamAsync(string title, CancellationToken ct);

    /// <summary>Поток выбранного файла с заданным фильтром (например, *.zip для мира).</summary>
    Task<Stream?> PickFileStreamAsync(string title, string filterPattern, CancellationToken ct);

    /// <summary>Поток для сохранения .bsbuild через SAF.</summary>
    Task<Stream?> SaveFileStreamAsync(string suggestedName, CancellationToken ct);

    /// <summary>
    /// Папка мира через SAF. Если локального пути нет, файлы копируются в приватный
    /// каталог через IStorageFile/IStorageFolder и возвращается этот локальный путь.
    /// </summary>
    Task<string?> ImportWorldFolderAsync(string title, CancellationToken ct);

    /// <summary>Поток для сохранения архива мира (zip) через SAF.</summary>
    Task<Stream?> SaveWorldArchiveStreamAsync(string suggestedName, CancellationToken ct);

    /// <summary>
    /// Выбрать папку назначения и скопировать в неё дерево каталога sourceFolder под именем
    /// suggestedName. На Android работает через IStorageFolder/IStorageFile без локального пути.
    /// Возвращает подпись созданной папки или null при отмене/ошибке.
    /// </summary>
    Task<string?> CopyFolderToPickedDestinationAsync(string sourceFolder, string suggestedName,
        CancellationToken ct);

    /// <summary>Выбор мира из недавних Core-записей или через StorageProvider.</summary>
    Task<string?> PickWorldAsync(string title, IReadOnlyList<RecentWorldRow> recents, CancellationToken ct);

    /// <summary>Показать конфликты копирования и получить политику replace/skip.</summary>
    Task<BsBuildConflictOptions> ConfirmCopyConflictsAsync(CopyConflictReport report,
        BsBuildConflictOptions current, CancellationToken ct);

    /// <summary>Выбор объёма ручного бэкапа: текущий диапазон чанков или весь мир.</summary>
    Task<BackupScopeChoice?> ConfirmBackupScopeAsync(string worldName, string rangeText, int rangeChunks,
        CancellationToken ct);

    /// <summary>Выбор объёма ручного бэкапа: текущий/свой диапазон или весь мир, с миром и диапазоном из диалога.</summary>
    Task<BackupScopeChoice?> ConfirmBackupScopeAsync(string worldName, string rangeText, int rangeChunks,
        BackupScopeSelection? selection, IReadOnlyList<RecentWorldRow>? recents, string? currentWorldPath,
        CancellationToken ct);

    /// <summary>
    /// Папка скриптов через SAF. Если локального пути нет, дерево копируется в приватный
    /// каталог, и возвращается этот локальный путь.
    /// </summary>
    Task<string?> ImportScriptsFolderAsync(string title, CancellationToken ct);

    /// <summary>
    /// Один файл .cubic через SAF. Если локального пути нет, файл копируется в приватный
    /// каталог, и возвращается этот локальный путь.
    /// </summary>
    Task<string?> PickScriptFileAsync(string title, CancellationToken ct);

    /// <summary>
    /// Большой скриптовый прогон: «Затронутые файлы» / «Без бэкапа» / «Отмена».
    /// null — пользователь закрыл диалог.
    /// </summary>
    Task<ScriptBackupMode?> ConfirmScriptBackupAsync(long plannedChunks, int threshold, CancellationToken ct);

    /// <summary>
    /// Папка пресета через SAF. Если локального пути нет, дерево копируется во внутреннее
    /// хранилище приложения, и возвращается этот локальный путь.
    /// </summary>
    Task<string?> ImportPresetFolderAsync(string title, CancellationToken ct);

    /// <summary>Архив пресета (.zip) потоком: Android SAF не гарантирует локальный путь.</summary>
    Task<Stream?> PickPresetArchiveAsync(CancellationToken ct);

    /// <summary>Поток для сохранения архива пресета (.zip) через SAF.</summary>
    Task<Stream?> SavePresetArchiveStreamAsync(string suggestedName, CancellationToken ct);

    /// <summary>Файл .bsbuild для копирования в пресет; на Android копируется в приватный каталог.</summary>
    Task<string?> PickBuildFileAsync(CancellationToken ct);

    /// <summary>Файл .cubic для копирования в пресет; на Android копируется в приватный каталог.</summary>
    Task<string?> PickCubicFileAsync(CancellationToken ct);

    /// <summary>Импорт пресета с уже занятым id: пропустить, перезаписать или переименовать.</summary>
    Task<PresetConflictChoice> ConfirmPresetConflictAsync(string presetId, CancellationToken ct);
}
