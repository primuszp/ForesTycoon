using System;

namespace ForesTycoon;

internal sealed class PlantForestCommand(int tileId, ForestSpecies species) : IWorldCommand
{
    private readonly ForestSpecies planted = Validate(species);
    internal static ForestSpecies Validate(ForestSpecies species) =>
        Enum.IsDefined(species) && species != ForestSpecies.None ? species : throw new ArgumentOutOfRangeException(nameof(species));

    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PlantForest, tileId, (int)planted, 0, 0, false);
}

/// <summary>Replay rebuilds the planting rectangle from its two corners.</summary>
internal sealed class PlantForestAreaCommand(int startTileId, int endTileId, ForestSpecies species) : IWorldCommand
{
    private readonly ForestSpecies planted = PlantForestCommand.Validate(species);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PlantForestArea, startTileId, endTileId, (int)planted, 0, false);
}

internal sealed class HarvestForestAreaCommand(int startTileId, int endTileId) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.HarvestForestArea, startTileId, endTileId, 0, 0, false);
}

internal sealed class ThinForestAreaCommand(int start, int end, int percent) : IWorldCommand
{
    private readonly int intensity = percent is > 0 and < 100 ? percent : throw new ArgumentOutOfRangeException(nameof(percent));
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.ThinForestArea, start, end, intensity, 0, false);
}

internal sealed class HarvestForestCommand(int tileId) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.HarvestForest, tileId, 0, 0, 0, false);
}
