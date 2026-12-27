using System;

namespace ForesTycoon.Map;

partial class TerrainMap
{
    internal bool IsPassingPlace(int tile) => roads.IsPassingPlace(tile);

    internal bool SetPassingPlace(int tile, bool enabled)
    {
        if (!roads.SetPassingPlace(tile, enabled)) return false;
        InvalidateSurface();
        chunkIndex.MarkTileAndNeighboursDirty(tile, ChunkDirtyFlags.Roads);
        return true;
    }

    // A loose end can join a road one tile beyond the stroke, turning a wide lane into a junction.
    internal bool JoinsOccupiedPassingPlace(RoadPlanStep step, bool road, Func<int, bool> blocked)
    {
        if (!roads.HasPassingPlaces) return false;
        int tile = step.TileId, rows = Settings.TileRows;
        Span<int> neighbours = stackalloc int[4];
        int count = GetTileNeighbours(tile, neighbours);
        foreach (int next in neighbours[..count]) {
            if (!IsPassingPlace(next) || AreNetworkNeighbours(tile, next)) continue;
            var exit = EdgeToNeighbor(tile / rows, tile % rows, next / rows, next % rows);
            if (Connects(road, step.Edges | GetNetworkEdges(tile), exit, next) && blocked(next)) return true;
        }
        return false;
    }

    // Only the interior is full width. A crossing or a new branch splits the usable run.
    internal int PassingAxis(int tile) => !IsRoadTile(tile) || IsRail(tile) ? 0 : GetNetworkEdges(tile) switch {
        RoadEdge.NW | RoadEdge.SE => Settings.TileRows,
        RoadEdge.WS | RoadEdge.EN => 1,
        _ => 0
    };

    internal bool HasPassingWidth(int tile)
    {
        if (!IsPassingPlace(tile)) return false;
        int step = PassingAxis(tile);
        return step != 0 && IsPassingPlace(tile - step) && IsPassingPlace(tile + step)
            && PassingAxis(tile - step) == step && PassingAxis(tile + step) == step
            && AreNetworkNeighbours(tile - step, tile) && AreNetworkNeighbours(tile, tile + step);
    }

    internal static float SurfaceWidth(RoadPaving paving) => paving switch {
        RoadPaving.Asphalt => 2 * WorldScale.LaneWidth,
        RoadPaving.Macadam => 3.5f * WorldScale.MetresToWorld,
        _ => 3f * WorldScale.MetresToWorld };

    internal static float CrownWidth(RoadPaving paving) => paving == RoadPaving.Asphalt
        ? SurfaceWidth(paving) + 1.5f * WorldScale.MetresToWorld : 6.6f * WorldScale.MetresToWorld;

    // The centre of a taper has half the added width. Its outer lip keeps the original width.
    internal float RoadWidth(int tile, bool shoulder = false, bool centre = true)
    {
        float Width(RoadPaving paving) => Math.Min(Math.Min(TileWidth, TileHeight),
            shoulder ? CrownWidth(paving) : SurfaceWidth(paving));
        if (HasPassingWidth(tile)) return Width(RoadPaving.Asphalt);
        float narrow = Width(GetRoadPaving(tile));
        if (!centre || !IsPassingPlace(tile)) return narrow;
        int step = PassingAxis(tile);
        return step != 0 && (HasPassingWidth(tile - step) || HasPassingWidth(tile + step))
            ? (narrow + Width(RoadPaving.Asphalt)) / 2 : narrow;
    }
}
