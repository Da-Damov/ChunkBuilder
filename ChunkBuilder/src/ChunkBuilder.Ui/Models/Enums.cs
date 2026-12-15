namespace ChunkBuilder.Models;

/// <summary>
/// Тип операции в старом макете. Значения не совпадают с Core OperationType —
/// ViewModel переводит их в Core через явное отображение, не дублируя логику.
/// </summary>
public enum OperationKind
{
    Fill,
    Export,
    Import,
    Cut,
    Copy,
    Relight
}

/// <summary>Что делать с освещением для блока Air. Data берётся из Core AirLights.</summary>
public enum AirLightMode
{
    Keep,
    Recalculate,
    Night
}

/// <summary>Политика обработки уже существующих чанков при импорте.</summary>
public enum CollisionPolicy
{
    Skip,
    Overwrite,
    Ask
}

/// <summary>Что делать, если импортируемый пресет совпадает по id с существующим.</summary>
public enum PresetConflictChoice
{
    Skip,
    Overwrite,
    Rename
}

/// <summary>
/// Раскладка оболочки: обычный/перевёрнутый горизонтальный (навигация сверху/снизу)
/// и обычный/перевёрнутый вертикальный (навигация слева/справа).
/// </summary>
public enum ShellLayoutMode
{
    HorizontalStart,
    HorizontalEnd,
    VerticalStart,
    VerticalEnd
}

/// <summary>
/// Режим мира: имена совпадают с разрешёнными Core WorldMetaReader.AllowedModes.
/// Русские подписи живут только в XAML.
/// </summary>
public enum WorldMode
{
    Story,
    Survival,
    Hardcore,
    Exploring
}

public enum RoundTripStatus
{
    NotChecked,
    InProgress,
    Ok,
    Failed
}

/// <summary>
/// Выбор темы в UI: Auto — один раз взять тему системы при старте или по кнопке «Авто».
/// Пользовательский выбор Light/Dark перекрывает систему до нажатия «Авто».
/// </summary>
public enum ThemeMode
{
    Auto,
    Light,
    Dark
}
