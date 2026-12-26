namespace ForesTycoon.Effects
{
    internal sealed record EffectCheckpoint(WorldEffectKind Kind, CheckpointPosition Position, double Lifetime, double Age, double PreviousAge, float HeadingX = 0, float HeadingY = 0, float HeadingZ = 0, RoadWork Road = null);
}
