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
        if (wideFront.Contains(tile)) return IsRoadTile(tile) && !IsRail(tile);
        if (!IsPassingPlace(tile)) return false;
        int step = PassingAxis(tile);
        return step != 0 && IsPassingPlace(tile - step) && IsPassingPlace(tile + step)
            && PassingAxis(tile - step) == step && PassingAxis(tile + step) == step
            && AreNetworkNeighbours(tile - step, tile) && AreNetworkNeighbours(tile, tile + step);
    }

    /// <summary>The paved width. Two lanes keep a passing truck on the paving; a second class road is narrow, with a wide shoulder.</summary>
    internal static float SurfaceWidth(RoadPaving paving) => WorldScale.MetresToWorld * (paving switch {
        RoadPaving.Public => 7.6f, RoadPaving.Asphalt => 6.6f, _ => 4f });

    /// <summary>Paving and both shoulders: the ground a rig may use, and exactly what is drawn. Wide enough for a rig in a bend.</summary>
    internal static float CrownWidth(RoadPaving paving) => WorldScale.MetresToWorld * (paving switch {
        RoadPaving.Public => 10.6f, RoadPaving.Asphalt => 9.6f, _ => 7.6f });

    /// <summary>A passing place is as wide as a first class road.</summary>
    internal float PavedWidth(int tile, bool centre = true) =>
        Widened(tile, SurfaceWidth(GetRoadPaving(tile)), SurfaceWidth(RoadPaving.Asphalt), centre);
    internal float RoadWidth(int tile, bool centre = true) =>
        Widened(tile, CrownWidth(GetRoadPaving(tile)), CrownWidth(RoadPaving.Asphalt), centre);

    // The centre of a taper has half the added width. Its outer lip keeps the original width.
    private float Widened(int tile, float narrow, float wide, bool centre)
    {
        float tileSize = Math.Min(TileWidth, TileHeight);
        narrow = Math.Min(tileSize, narrow); wide = Math.Min(tileSize, wide);
        if (HasPassingWidth(tile)) return wide;
        if (!centre || !IsPassingPlace(tile)) return narrow;
        int step = PassingAxis(tile);
        return step != 0 && (HasPassingWidth(tile - step) || HasPassingWidth(tile + step)) ? (narrow + wide) / 2 : narrow;
    }
}
