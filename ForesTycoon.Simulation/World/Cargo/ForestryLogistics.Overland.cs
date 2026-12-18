using System;
using System.Collections.Generic;
using ForesTycoon.Map;

namespace ForesTycoon
{
    /// <summary>How the transport network reaches a tile: the classes of the reach lens.</summary>
    internal enum TileReach : byte { Network, Track, Overland, Closed }

    internal sealed partial class ForestryLogistics
    {
        private HashSet<int> overland;
        private (ulong Network, int Stacks, GameTuning Tuning) overlandKey;

        /// <summary>
        /// The buffer zones: the ground within a road's buffer (by its paving) or a landing's. Machines may cross it off the
        /// network, more slowly, and a compartment that reaches it is opened up. A track opens ground only through the
        /// landing of its loading station; a skid trail only through the compartment it serves.
        /// </summary>
        internal bool InOverland(int tile) => Overland().Contains(tile);

        /// <summary>Roads and landings with the radius of their buffer zone, in tiles.</summary>
        private IEnumerable<(int Tile, double Radius)> BufferSources()
        {
            terrain.TryGetTileCenter(0, out var origin);
            terrain.TryGetTileCenter(terrain.Settings.TileRows, out var step);
            double metresPerTile = (step - origin).Length / Engine.WorldScale.MetresToWorld;
            int count = terrain.Settings.TileRows * terrain.Settings.TileColumns;
            for (int id = 0; id < count; id++)
                if (terrain.IsRoadTile(id)) yield return (id, RoadCosts.Buffer(terrain.GetRoadPaving(id), Tuning) / metresPerTile);
            foreach (var stack in Stacks) yield return (stack.Tile, Tuning[Tune.LandingBufferMetres] / metresPerTile);
        }

        private HashSet<int> Overland()
        {
            int stacks = Stacks.Count;
            foreach (var stack in Stacks) stacks = stacks * 31 + stack.Tile;
            var key = (terrain.NavigationVersion, stacks, Tuning);
            if (overland != null && overlandKey == key) return overland;
            overlandKey = key;
            overland = new HashSet<int>();
            foreach (var (source, radius) in BufferSources())
                foreach (int tile in Disc(source, radius)) overland.Add(tile);
            return overland;
        }

        private IEnumerable<int> Disc(int centre, double radius)
        {
            int rows = terrain.Settings.TileRows, columns = terrain.Settings.TileColumns, r = (int)radius;
            int x = centre / rows, y = centre % rows;
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                    if ((uint)(x + dx) < columns && (uint)(y + dy) < rows && dx * dx + dy * dy <= radius * radius + 1e-6)
                        yield return (x + dx) * rows + y + dy;
        }

        /// <summary>
        /// The one answer to "does the network reach this tile?": a road, trail or landing; a track, which opens nothing by
        /// itself; ground in the overland strip; or ground still to be opened up.
        /// </summary>
        internal TileReach ReachOf(int tile) =>
            terrain.IsNetworkTile(tile) || StackAt(tile) != null ? TileReach.Network
            : IsRail(tile) ? TileReach.Track
            : InOverland(tile) ? TileReach.Overland : TileReach.Closed;

        /// <summary>Open ground a machine may drive over only because a road or landing is near: it pays <see cref="Tune.OverlandCost"/>.</summary>
        private bool OverlandOnly(int tile) => !WorkPassable(tile) && InOverland(tile) && OverlandGround(tile);

        private bool OverlandGround(int tile) =>
            terrain.IsDryForestFloor(tile) && !terrain.IsBuildingTile(tile) && !IsRail(tile);

        /// <summary>Roads and landings whose buffer zone reaches a compartment: where its machines come in over open ground.</summary>
        private IEnumerable<int> OverlandEntrances(ForestCompartment parcel)
        {
            var tiles = new HashSet<int>(parcel.Tiles);
            foreach (var (source, radius) in BufferSources())
                foreach (int tile in Disc(source, radius))
                    if (tiles.Contains(tile)) { yield return source; break; }
        }
    }
}
