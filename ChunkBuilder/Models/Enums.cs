namespace ChunkBuilder.Models;

/// <summary>Тип операции с чанками.</summary>
public enum OperationKind
{
    Fill,
    Export,
    Import,
    Cut,
    Copy
}

/// <summary>Что делать с освещением для блока Air.</summary>
public enum AirLightMode
{
    Keep,
    Recalculate,
    Night
}

/// <summary>Политика обработки уже существующих чанков.</summary>
public enum CollisionPolicy
{
    Skip,
    Overwrite,
    Ask
}

/// <summary>Режим создаваемого мира. Значения остаются английскими по формату игры.</summary>
public enum WorldMode
{
    Creative,
    Story,
    Survival,
    Hardcore,
    Exploring
}

/// <summary>Статус проверки round-trip для табличек/сундуков.</summary>
public enum RoundTripStatus
{
    NotChecked,
    InProgress,
    Ok,
    Failed
}
