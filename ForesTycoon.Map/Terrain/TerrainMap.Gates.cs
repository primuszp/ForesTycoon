using System;
using System.Collections.Generic;

namespace ForesTycoon.Map
{
    /// <summary>The cells of a building that join the road beside them. Drawing and routing read the same list.</summary>
    internal sealed partial class TerrainMap
    {
        private sealed class BuildingGates
        {
            internal int[] Cells, Hall;
            internal int Front, Face, Side;
            internal ulong Version;
            internal List<(int Cell, int Road)> Gates;
        }

        /// <summary>A front for plants and offices: they have no yard, and one side alone would queue their carriers.</summary>
        internal const int EverySide = -1;

        /// <summary>A front for offices: one gate towards the longest road is enough for a few cars.</summary>
        internal const int OneGate = -2;

        private readonly Dictionary<int, BuildingGates> buildingGates = new();

        /// <summary>
        /// Gives a square building its gates. <paramref name="front"/> is 1 + the side in quarter turns from the WS edge,
        /// 0 for the side with the longest road, <see cref="EverySide"/> or <see cref="OneGate"/>; <paramref name="hall"/> is the building a parking lot belongs to.
        /// <paramref name="face"/> is the side, 1 to 4, the player turned a plant or office to.
        /// </summary>
        internal void SetBuildingGates(int[] ids, int front, int[] hall = null, int face = 0)
        {
            var gates = new BuildingGates { Cells = ids, Front = front, Hall = hall, Face = face };
            foreach (int id in ids) buildingGates[id] = gates;
        }

        // A single cell of a building is not the building, so its own docks stay the tiles around it.
        internal List<(int Cell, int Road)> GatesOf(ReadOnlySpan<int> ids)
        {
            if (ids.Length == 0 || !buildingGates.TryGetValue(ids[0], out var building) || building.Cells.Length != ids.Length) return null;
            if (building.Gates == null || building.Version != NavigationVersion) {
                building.Gates = FindGates(building.Cells, building.Front, building.Hall, building.Face);
                // A plant with gates on every side may look away from its road.
                building.Side = building.Face > 0 && building.Front == EverySide ? building.Face - 1 : FrontSide(building.Cells, Math.Max(building.Front, building.Face));
                building.Version = NavigationVersion;
            }
            return building.Gates;
        }

        /// <summary>How many tiles one side of a building's plot has: every plot is a square.</summary>
        internal static int PlotSide(int[] footprint) => (int)Math.Round(Math.Sqrt(footprint.Length));

        /// <summary>The building at a point: its side in tiles, and the quarter turns that bring its -Y side to its road.</summary>
        internal (int Side, float Facing) PlotAt(float x, float y)
        {
            if (!TryGetTileCoordinates(x, y, out int u, out int v, out _, out _)
                || !buildingGates.TryGetValue(GetTile(u, v).Id, out var building) || GatesOf(building.Cells) == null) return (2, 0);
            return (PlotSide(building.Cells), building.Side * (MathF.PI / 2));
        }

        /// <summary>The middle of the building that stands on a tile, or of the tile itself.</summary>
        internal bool TryGetPlotMiddle(int tile, out OpenTK.Mathematics.Vector3 middle)
        {
            if (!buildingGates.TryGetValue(tile, out var building)) return TryGetTileCenter(tile, out middle);
            TryGetTileCenter(building.Cells[0], out var first); TryGetTileCenter(building.Cells[^1], out var last);
            middle = (first + last) / 2;
            return true;
        }

        internal bool IsGate(int cell, int road) => buildingGates.TryGetValue(cell, out var building)
            && GatesOf(building.Cells).Contains((cell, road));

        /// <summary>The surface of a building's yard: that of the best road at its gates, bare earth without one.</summary>
        internal RoadPaving YardPaving(int[] ids)
        {
            var best = RoadPaving.Dirt;
            if (GatesOf(ids) is { } gates)
                foreach (var (_, road) in gates) if (IsRoadTile(road) && GetRoadPaving(road).Surface() < best) best = GetRoadPaving(road).Surface();
            return best;
        }

        /// <summary>
        /// The chosen front (1 to 4) as a side, while a road touches it: a yard never opens away from its road.
        /// Otherwise the side with the longest road, or trail where no road touches the footprint.
        /// </summary>
        internal int FrontSide(int[] ids, int front = 0)
        {
            Span<int> length = stackalloc int[4];
            length.Clear();
            foreach (var (_, road, side, _) in Frontage(ids)) length[side] += IsRoadTile(road) ? ids.Length : 1;
            if (front > 0 && length[front - 1] > 0) return front - 1;
            int best = 0;
            for (int i = 1; i < 4; i++) if (length[i] > length[best]) best = i;
            return best;
        }

        /// <summary>The next front, 1 to 4, a player can turn the building to; the same one when a single side has a road.</summary>
        internal int NextFront(int[] ids, int front)
        {
            int side = FrontSide(ids, front);
            for (int i = 1; i < 4; i++) if (FrontSide(ids, (side + i) % 4 + 1) == (side + i) % 4) return (side + i) % 4 + 1;
            return side + 1;
        }

        // Every network tile beside the footprint, except level crossings: those can never start a driveway.
        private List<(int Cell, int Road, int Side, int Along)> Frontage(int[] ids)
        {
            var result = new List<(int, int, int, int)>();
            int size = nodeRows - 1, n = PlotSide(ids);
            for (int side = 0; side < 4; side++)
                for (int along = 0; along < n; along++) {
                    int cell = GateCell(ids, n, side, along), u = cell / size, v = cell % size;
                    var (x, y) = side switch { 0 => (u, v - 1), 1 => (u + 1, v), 2 => (u, v + 1), _ => (u - 1, v) };
                    if (CheckTile(x, y) && x * size + y is var road && IsNetworkTile(road) && !IsRail(road)) result.Add((cell, road, side, along));
                }
            return result;
        }

        private static int GateCell(int[] ids, int n, int side, int along) => side switch
        {
            0 => ids[along], 1 => ids[along * n + n - 1], 2 => ids[(n - 1) * n + along], _ => ids[along * n]
        };

        /// <summary>
        /// The front has a gate at both ends; a parking lot has one, away from its hall. Two gates are never side by side
        /// along a depot. A road the front gates cannot reach gets the nearest cell, so no building loses its connection.
        /// </summary>
        internal List<(int Cell, int Road)> FindGates(int[] ids, int front, int[] hall = null, int face = 0)
        {
            var frontage = Frontage(ids);
            var gates = new List<(int Cell, int Road)>();
            if (frontage.Count == 0) return gates;
            int n = PlotSide(ids), side = FrontSide(ids, Math.Max(front, face)), far = 0;
            // An office's gate is at the left end of its front whichever way it faces, so its drive always meets it.
            if (front == OneGate && side > 1) far = n - 1;
            if (hall != null && Distance(GateCell(ids, n, side, n - 1)) > Distance(GateCell(ids, n, side, 0))) far = n - 1;
            bool End(int along) => hall != null || front == OneGate ? along == far : along == 0 || along == n - 1;
            var reached = new HashSet<int>();
            foreach (var place in frontage)
                if ((place.Side == side || front == EverySide) && End(place.Along)) Open(place.Cell, place.Road);
            // Freight keeps to built roads, so a trail at the front does not replace a road at another cell.
            bool paved = gates.Exists(gate => IsRoadTile(gate.Road));
            frontage.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
            foreach (var place in frontage)
                if (!reached.Contains(place.Road) || !paved && IsRoadTile(place.Road)) {
                    Open(place.Cell, place.Road);
                    paved |= IsRoadTile(place.Road);
                }
            return gates;

            (int, int, int, int) Rank((int Cell, int Road, int Side, int Along) place) =>
                (IsRoadTile(place.Road) ? 0 : 1, place.Side == side ? 0 : 1, Math.Abs(2 * place.Along - n + 1), place.Road);
            int Distance(int cell)
            {
                int size = nodeRows - 1, total = 0;
                foreach (int other in hall) total += Math.Abs(cell / size - other / size) + Math.Abs(cell % size - other % size);
                return total;
            }
            void Open(int cell, int road)
            {
                gates.Add((cell, road));
                if (!reached.Add(road)) return;
                var queue = new Queue<int>();
                queue.Enqueue(road);
                Span<int> next = stackalloc int[4];
                while (queue.TryDequeue(out int tile))
                    foreach (int neighbour in next[..GetNetworkNeighbours(tile, next)])
                        if (reached.Add(neighbour)) queue.Enqueue(neighbour);
            }
        }
    }
}
