using System;
using System.Collections.Generic;

namespace ForesTycoon;

partial class ForestryLogistics
{
    /// <param name="reserved">Tiles other planned works need; no new stack opens there.</param>
    internal IEnumerable<int> ConstructionLandingWork(int[] stroke, WorkResult<int> result, HashSet<int> reserved = null)
    {
        result.Value = -1;
        var excluded = new HashSet<int>(); var candidates = new List<int>(); var seen = new HashSet<int>();
        foreach (int tile in stroke) { excluded.Add(tile); yield return 1; }
        var neighbours = new int[4];
        foreach (int tile in stroke) {
            int count = terrain.GetTileNeighbours(tile, neighbours);
            for (int i = 0; i < count; i++) {
                int next = neighbours[i];
                if (!excluded.Contains(next) && seen.Add(next)) candidates.Add(next);
                yield return 1;
            }
        }
        foreach (int tile in candidates) {
            yield return 1;
            if (StackAt(tile) is { } own && Mine(own.Estate)) { result.Value = tile; yield break; }
        }
        foreach (int tile in candidates) {
            yield return 1;
            if (reserved?.Contains(tile) != true && OpenLand(tile) && StackAt(tile) == null && !terrain.IsNetworkTile(tile) && terrain.CanCarrySkidTrail(tile)) { result.Value = tile; yield break; }
        }
    }

    /// <summary>What it kept, m³: trees on the state's land remain the state's.</summary>
    internal float StoreConstructionTimber(int tile, ForestClearance item)
    {
        if (item.Volume <= 0 || !OwnLand(item.TileId)) return 0;
        var stack = StackAt(tile);
        if (stack == null) {
            if (terrain.IsNetworkTile(tile) || !terrain.CanCarrySkidTrail(tile) || forest.HasPhysicalObjects(tile))
                throw new InvalidOperationException("Az építési faanyag saranghelye foglalt vagy nem járható.");
            stack = new TimberStack { Id = nextStackId++, Tile = tile, Estate = Acting.Number }; Stacks.Add(stack); InvalidateOrderPreviews();
        }
        double price = TimberPrice(item.Species);
        stack.Add(item.Volume, item.Volume * price, Classify(item.Diameter, item.Volume, price));
        return item.Volume;
    }
}
