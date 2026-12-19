using System;

namespace ForesTycoon;

internal sealed class SupplyIndustryCommand(int tile, IndustrySupply cargo) : IWorldCommand
{
    private readonly IndustrySupply supply = Enum.IsDefined(cargo) ? cargo : throw new ArgumentOutOfRangeException(nameof(cargo));
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SupplyIndustry, tile, (int)supply, 0, 0, false);
}

internal sealed class TendPlantationCommand(int from, int to) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.TendPlantation, from, to, 0, 0, false);
}
