namespace ChunkBuilder.Models;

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

/// <summary>Режим создаваемого мира (значения остаются английскими по формату игры).</summary>
public enum WorldMode
{
    Creative,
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
