namespace ChunkBuilder.Models;

public sealed record CutModeOption(CutMode Mode, string Label)
{
    public override string ToString() => Label;
}
