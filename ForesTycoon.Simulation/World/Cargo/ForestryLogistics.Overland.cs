using System;
using System.Collections.Generic;

namespace ForesTycoon
{
    internal sealed partial class ForestryLogistics
    {
        private HashSet<int> overland;
        private (ulong Network, int Stacks, double Radius) overlandKey;

        /// <summary>
        /// The ground within <see cref="Tune.OverlandBuffer"/> tiles of a road or a landing. Machines may cross it off the
        /// network, more slowly, and a compartment that reaches it is opened up. A track opens ground only through the
        /// landing of its loading station.
        /// </summary>
        internal bool InOverland(int tile) => Overland().Contains(tile);

        private HashSet<int> Overland()
        {
            double radius = Tuning[Tune.OverlandBuffer];
            int stacks = Stacks.Count;
            foreach (var stack in Stacks) stacks = stacks * 31 + stack.Tile;
            var key = (terrain.NavigationVersion, stacks, radius);
            if (overland != null && overlandKey == key) return overland;
            overlandKey = key;
            overland = new HashSet<int>();
            int rows = terrain.Settings.TileRows, columns = terrain.Settings.TileColumns, r = (int)radius;
            void Spread(int source)
            {
                int x = source / rows, y = source % rows;
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++)
                        if ((uint)(x + dx) < columns && (uint)(y + dy) < rows && dx * dx + dy * dy <= radius * radius)
                            overland.Add((x + dx) * rows + y + dy);
            }
            for (int id = 0; id < rows * columns; id++) if (terrain.IsRoadTile(id)) Spread(id);
            foreach (var stack in Stacks) Spread(stack.Tile);
            return overland;
        }

        /// <summary>Open ground a machine may drive over only because a road or landing is near: it pays <see cref="Tune.OverlandCost"/>.</summary>
        private bool OverlandOnly(int tile) => !WorkPassable(tile) && InOverland(tile) && OverlandGround(tile);

        private bool OverlandGround(int tile) =>
            terrain.IsDryForestFloor(tile) && !terrain.IsBuildingTile(tile) && !IsRail(tile);

        /// <summary>Roads and landings within the strip around a compartment: where its machines come in over open ground.</summary>
        private IEnumerable<int> OverlandEntrances(ForestCompartment parcel)
        {
            double radius = Tuning[Tune.OverlandBuffer];
            if (radius <= 0) yield break;
            int rows = terrain.Settings.TileRows, columns = terrain.Settings.TileColumns, r = (int)radius;
            var landings = new HashSet<int>();
            foreach (var stack in Stacks) landings.Add(stack.Tile);
            foreach (int tile in parcel.Tiles) {
                int x = tile / rows, y = tile % rows;
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++) {
                        if ((uint)(x + dx) >= columns || (uint)(y + dy) >= rows || dx * dx + dy * dy > radius * radius) continue;
                        int id = (x + dx) * rows + y + dy;
                        if (terrain.IsRoadTile(id) || landings.Contains(id)) yield return id;
                    }
            }
        }
    }
}
