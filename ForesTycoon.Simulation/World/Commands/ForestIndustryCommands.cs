using System;

namespace ForesTycoon;

internal sealed class SupplyIndustryCommand(int tile, IndustrySupply cargo) : IWorldCommand
{
    private readonly IndustrySupply supply = Enum.IsDefined(cargo) ? cargo : throw new ArgumentOutOfRangeException(nameof(cargo));
    public void Execute(IWorldCommandTarget world) => world.ExecuteSupplyIndustry(tile, supply);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SupplyIndustry, tile, (int)supply, 0, 0, false);
}

internal sealed class TendPlantationCommand(int from, int to) : IWorldCommand
{
    public void Execute(IWorldCommandTarget world) => world.ExecuteTendPlantation(from, to);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.TendPlantation, from, to, 0, 0, false);
}
