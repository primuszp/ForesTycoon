using System;

namespace ForesTycoon;

internal sealed class PlaceSawmillCommand(int tile, ForestIndustry kind = ForestIndustry.EstateSawmill, int front = 0) : IWorldCommand
{
    private readonly ForestIndustry industry = Enum.IsDefined(kind) ? kind : throw new ArgumentOutOfRangeException(nameof(kind));
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PlaceSawmill, tile, (int)industry, front, 0, false);
}
