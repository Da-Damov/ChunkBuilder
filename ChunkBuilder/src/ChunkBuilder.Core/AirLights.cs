namespace ChunkBuilder;

/// <summary>
/// Air block data values from AirBlock. The byte is the light mode, not a separate field.
/// </summary>
public readonly record struct AirLight(byte Data, string Name)
{
    public override string ToString() => Name + " (" + Data + ")";
}

public static class AirLights
{
    public static readonly AirLight[] All =
    {
        new(0, "REGULAR"),
        new(1, "SUN"),
        new(2, "HELL"),
        new(3, "UNDERWORLD"),
        new(4, "MOON"),
        new(5, "SPACE"),
        new(6, "DESERT"),
        new(7, "JUNGLE"),
        new(8, "SPACE_BLUE"),
        new(9, "SPACE_PINK"),
        new(10, "SPACE_PURPLE"),
        new(11, "SPACE_BROWN"),
        new(12, "SPACE_AMBER")
    };
}
