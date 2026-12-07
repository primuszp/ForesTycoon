using System;
using System.Collections.Generic;

namespace ForesTycoon.Map
{
    internal sealed partial class TerrainMap
    {
        /// <summary>
        /// Digs a canal along the road-style stroke from <paramref name="startTileId"/> to <paramref name="endTileId"/>.
        /// The bed never rises along the stroke, so the existing gravity hydrology does the rest:
        /// a stroke out of a pond over its rim drains it, a stroke from water into a hollow fills the hollow.
        /// Returns the changed tiles; empty when the cut would break a road or the path is invalid.
        /// </summary>
        public int[] DigCanal(int startTileId, int endTileId) { var result = new WorkResult<int[]>(); SimulationWork.Complete(DigCanalWork(startTileId, endTileId, result)); return result.Value; }

        internal IEnumerable<int> DigCanalWork(int startTileId, int endTileId, WorkResult<int[]> result)
        {
            result.Value = Array.Empty<int>();
            var path = new WorkResult<int[]>();
            foreach (int unit in RoadStrokeTilesWork(startTileId, endTileId, path)) yield return unit;
            var targets = CanalTargets(path.Value);
            if (targets.Count == 0) yield break;
            var valid = new WorkResult<bool>();
            foreach (int unit in CanApplyHeightTargetsWork(targets, valid, false)) yield return unit;
            if (!valid.Value) yield break;
            foreach (int unit in ApplyHeightTargetsWork(targets, result)) yield return unit;
        }

        /// <summary>Preview check: the cut changes the ground and keeps every road valid.</summary>
        public bool CanDigCanal(int startTileId, int endTileId)
        {
            var path = new WorkResult<int[]>();
            SimulationWork.Complete(RoadStrokeTilesWork(startTileId, endTileId, path));
            var targets = CanalTargets(path.Value);
            return targets.Count > 0 && CanApplyHeightTargets(targets);
        }

        /// <summary>Corner targets: each tile's corners drop to the running minimum of the tile lows along the stroke.</summary>
        internal Dictionary<int, int> CanalTargets(int[] path)
        {
            var targets = new Dictionary<int, int>();
            int bed = int.MaxValue;
            foreach (int id in path)
            {
                Tile t = tiles[id];
                bed = Math.Min(bed, t.Low);
                foreach (Node n in new[] { t.W, t.S, t.E, t.N })
                    if (n.W > bed && (!targets.TryGetValue(n.Id, out int old) || old > bed)) targets[n.Id] = bed;
            }
            return targets;
        }
    }
}
