using System;

namespace ForesTycoon;

internal sealed class PlaceSawmillCommand(int tile, ForestIndustry kind = ForestIndustry.EstateSawmill) : IWorldCommand
{
    private readonly ForestIndustry industry = Enum.IsDefined(kind) ? kind : throw new ArgumentOutOfRangeException(nameof(kind));
    public void Execute(IWorldCommandTarget world) => world.ExecutePlaceSawmill(tile, industry);
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PlaceSawmill, tile, (int)industry, 0, 0, false);
}
