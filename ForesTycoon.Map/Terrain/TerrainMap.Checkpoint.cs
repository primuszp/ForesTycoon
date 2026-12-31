using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon.Map
{
    internal sealed record RoadCheckpoint(int TileId, RoadEdge Edges, RoadPaving Paving = RoadPaving.Asphalt, float Condition = 1, bool PassingPlace = false);
    internal sealed record LockedNodeCheckpoint(int NodeId, int Height);
    internal sealed record TerrainCheckpoint(int[] Heights, RoadCheckpoint[] Roads, LockedNodeCheckpoint[] RoadHeights,
        int[] Buildings, ulong SurfaceVersion, float[] Moisture, float[] WaterDepth, int[] StandingWater, int[] RiverNodes,
        SkidTrailCheckpoint[] SkidTrails = null, int WaterModelVersion = 0, float[] InletStages = null);

    internal sealed partial class TerrainMap
    {
        internal TerrainCheckpoint Capture()
        {
            var rivers = hydro.RiverNodeIds.OrderBy(id => id).ToArray();
            return new(nodes.Select(n => n.W).ToArray(),
                roads.Tiles.OrderBy(id => id).Select(id => new RoadCheckpoint(id, roads.GetEdges(id), roads.GetPaving(id), roads.GetCondition(id), roads.IsPassingPlace(id))).ToArray(),
                roadSurfaceW.OrderBy(p => p.Key).Select(p => new LockedNodeCheckpoint(p.Key, p.Value)).ToArray(),
                buildingTiles.OrderBy(id => id).ToArray(), SurfaceVersion, (float[])hydro.TileMoisture.Clone(),
                (float[])hydro.NodeWaterDepth.Clone(), hydro.StandingWaterTileIds.OrderBy(id => id).ToArray(), rivers,
                CaptureSkidTrails(), Hydrology.ModelVersion, rivers.Select(hydro.InletStage).ToArray());
        }

        internal void Restore(TerrainCheckpoint s) => SimulationWork.Complete(RestoreWork(s));

        internal IEnumerable<int> RestoreWork(TerrainCheckpoint s)
        {
            ArgumentNullException.ThrowIfNull(s);
            CheckpointGuard.Length(s.Heights, nodes.Length, "terrain nodes");
            CheckpointGuard.Require(s.Roads != null && s.RoadHeights != null && s.Buildings != null, "terrain layers");
            CheckpointGuard.Length(s.Moisture, tiles.Length, "habitat moisture"); CheckpointGuard.Length(s.WaterDepth, nodes.Length, "terrain water depth");
            CheckpointGuard.Require(s.WaterModelVersion >= 0 && s.WaterModelVersion <= Hydrology.ModelVersion, "terrain water model");
            foreach (float v in s.Moisture) { yield return 1; CheckpointGuard.Unit(v, "habitat moisture"); }
            foreach (float v in s.WaterDepth) { yield return 1; CheckpointGuard.NonNegative(v, "terrain water depth"); }
            CheckpointGuard.Require(s.StandingWater != null && s.RiverNodes != null &&
                s.StandingWater.All(IsValidTileId) && s.RiverNodes.All(id => (uint)id < (uint)nodes.Length), "static water masks");
            foreach (int w in s.Heights) { yield return 1; CheckpointGuard.Require(w >= 0 && w <= settings.MaxHeight, "terrain height"); }
            Dictionary<int,float> inlets = null;
            if (s.WaterModelVersion >= 2) {
                if (s.WaterModelVersion >= 3) CheckpointGuard.Length(s.InletStages,s.RiverNodes.Length,"river inlet stages");
                inlets = new();
                for (int i=0; i<s.RiverNodes.Length; i++) {
                    yield return 1;
                    int id = s.RiverNodes[i];
                    float stage = s.WaterModelVersion >= 3 ? s.InletStages[i] : s.Heights[id]*tileSizeM+settings.RiverWaterHeight;
                    CheckpointGuard.NonNegative(stage,"river inlet stage");
                    inlets[id] = stage;
                }
            }
            var roadIds = new HashSet<int>(); var locks = new Dictionary<int, int>(); var buildings = new HashSet<int>();
            foreach (var r in s.Roads)
            {
                yield return 1; CheckpointGuard.Require(r != null && IsValidTileId(r.TileId) && roadIds.Add(r.TileId) &&
                r.Edges != RoadEdge.None && (r.Edges & ~(RoadEdge)15) == 0 && Enum.IsDefined(r.Paving) &&
                (!r.PassingPlace || !r.Paving.TwoLanes()), "road edges");
            }
            foreach (var r in s.Roads) { yield return 1; CheckpointGuard.Unit(r.Condition, "road condition"); }
            foreach (var n in s.RoadHeights)
            {
                yield return 1; CheckpointGuard.Require(n != null && (uint)n.NodeId < (uint)nodes.Length &&
                n.Height >= 0 && n.Height <= settings.MaxHeight && locks.TryAdd(n.NodeId, n.Height), "frozen road height");
            }
            foreach (int id in s.Buildings) { yield return 1; CheckpointGuard.Require(IsValidTileId(id) && buildings.Add(id) && !roadIds.Contains(id), "building footprint"); }
            foreach (int id in roadIds)
            {
                yield return 1;
                var t = tiles[id];
                CheckpointGuard.Require(locks.ContainsKey(t.W.Id) && locks.ContainsKey(t.S.Id) &&
                    locks.ContainsKey(t.E.Id) && locks.ContainsKey(t.N.Id), "missing road foundation");
            }
            ValidateSkidTrails(s.SkidTrails);
            for (int id = 0; id < nodes.Length; id++) { yield return 1; nodes[id].W = s.Heights[id]; }
            foreach (int id in roads.Tiles.ToArray()) { yield return 1; roads.Remove(id, (RoadEdge)15); }
            foreach (var r in s.Roads) {
                yield return 1;
                roads.Add(r.TileId, r.Edges, r.Paving);
                roads.SetCondition(r.TileId, r.Condition);
                if (r.PassingPlace) roads.SetPassingPlace(r.TileId, true);
            }
            railEdges.Clear();
            roadSurfaceW.Clear(); foreach (var n in locks) { yield return 1; roadSurfaceW.Add(n.Key, n.Value); }
            laneTiles.Clear(); laneFronts.Clear(); wideFront.Clear(); buildingGates.Clear(); buildingTiles.Clear(); buildingTiles.UnionWith(buildings);
            RestoreSkidTrails(s.SkidTrails);
            hydro.RiverNodeIds.Clear(); hydro.RiverNodeIds.UnionWith(s.RiverNodes);
            var retainedDepths = s.WaterDepth;
            if (s.WaterModelVersion < 2)
            {
                // Older saves recorded the water column up to the old waterline. Convert
                // its stored volume once, including isolated lakes that have lost their feeder.
                retainedDepths = new float[nodes.Length];
                for (int id = 0; id < nodes.Length; id++) {
                    retainedDepths[id] = Math.Max(0, s.WaterDepth[id] - TerrainSettings.ShoreFreeboard);
                    yield return 1;
                }
            }
            foreach (int unit in ApplyNodeChangesWork(new List<Node>(nodes),retainedDepths,inlets)) yield return unit;
            foreach (int unit in RebuildFlippedDiagonalTilesWork()) yield return unit;
            // Current saves keep their exact published state, including partially filled lakes.
            if (s.WaterModelVersion == Hydrology.ModelVersion)
            {
                s.Moisture.CopyTo(hydro.TileMoisture, 0); s.WaterDepth.CopyTo(hydro.NodeWaterDepth, 0);
                hydro.StandingWaterTileIds.Clear(); hydro.StandingWaterTileIds.UnionWith(s.StandingWater);
            }
            surfaceVisualVersion = s.SurfaceVersion;
            NavigationVersion++;
            if (surfaceVisualVersions != null) Array.Fill(surfaceVisualVersions, ulong.MaxValue);
            foreach (var chunk in chunkIndex.Chunks) { yield return 1; chunk.MarkDirty(ChunkDirtyFlags.All); }
            EditsFlushed?.Invoke();
        }
    }
}
