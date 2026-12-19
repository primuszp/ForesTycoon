using System;
using System.Collections.Generic;

namespace ForesTycoon.Map
{
    internal sealed partial class TerrainMap
    {
        private Node actualNode;
        private readonly TerrainElevationPlanner.Scratch elevationPlan = new();
        private HashSet<int> elevationEditTiles;

        /// <summary>The node under the editing cursor, or -1.</summary>
        public int SelectedNodeId => actualNode?.Id ?? -1;
        internal Node SelectedNode => actualNode;

        public int[] EditElevationAtNode(int nodeId, int delta, int radius, int strength)
        {
            var result = new WorkResult<int[]>();
            SimulationWork.Complete(EditElevationAtNodeWork(nodeId, delta, radius, strength, result));
            return result.Value;
        }

        // Brush edits and editor targets both flush once and return changed tile IDs in map order.
        private IEnumerable<int> ApplyElevationWork(IEnumerable<int> edits, WorkResult<int[]> result, Node center = null)
        {
            var changedTiles = new HashSet<int>();
            elevationEditTiles = changedTiles;
            try
            {
                foreach (int unit in edits) yield return unit;
            }
            finally
            {
                elevationEditTiles = null;
                if (changedTiles.Count > 0) EditsFlushed?.Invoke();
            }
            if (center != null) actualNode = center;
            if (changedTiles.Count == 0) yield break;
            foreach (int unit in RebuildHydrologyWork()) yield return unit;
            var ordered = new int[changedTiles.Count];
            int index = 0;
            for (int id = 0; id < tiles.Length; id++)
            {
                if (changedTiles.Contains(id)) ordered[index++] = id;
                yield return 1;
            }
            result.Value = ordered;
        }

        /// <summary>Preview the same atomic one-corner step that the radius-zero brush commits.</summary>
        internal bool TryPreviewElevationStep(int nodeId, int delta, out Dictionary<int, int> levels)
        {
            if (!TerrainElevationPlanner.TryCreate(data, nodeId, delta, settings.MaxHeight, out levels)) return false;
            var valid = new WorkResult<bool>();
            SimulationWork.Complete(ValidateRoadsAgainstPendingTerrainWork(levels, valid));
            if (!valid.Value) levels.Clear();
            return valid.Value;
        }

        internal IEnumerable<int> EditElevationAtNodeWork(int nodeId, int delta, int radius, int strength, WorkResult<int[]> result)
        {
            result.Value = Array.Empty<int>();
            if ((uint)nodeId >= (uint)nodes.Length) yield break;
            actualNode = nodes[nodeId];
            if (delta == 0 || radius < 0 || strength <= 0) yield break;
            radius = Math.Min(radius, Math.Max(nodeCols, nodeRows) * 2);
            foreach (int unit in ApplyElevationWork(BrushWork(actualNode, delta, radius, strength), result, actualNode))
                yield return unit;
        }

        private IEnumerable<int> BrushWork(Node center, int delta, int radius, int strength)
        {
            for (int du = Math.Max(-radius, -center.U); du <= Math.Min(radius, nodeCols - 1 - center.U); du++)
                for (int dv = Math.Max(-radius, -center.V); dv <= Math.Min(radius, nodeRows - 1 - center.V); dv++)
                {
                    yield return 1;
                    if ((long)du * du + (long)dv * dv > (long)radius * radius) continue;
                    Node node = GetNode(center.U + du, center.V + dv);
                    for (int s = 0; s < strength; s++)
                        foreach (int unit in RaiseOrLowerWork(node, delta)) yield return unit;
                }
        }

        // OpenTTD-stílusú terraform (terraform_cmd.cpp): egy sarkot delta-val mozdít, és
        // rekurzívan a cél felé 1-gyel közelíti a szomszéd-sarkokat, amíg minden ÉL-
        // szomszédos sarok eltérése ≤1 (a szemközti sarok 2-vel is → meredek, érvényes).
        // A változásokat előbb egy pending-térképbe gyűjti; ha bármelyik a [0, MaxHeight]
        // korláton kívülre esne, az EGÉSZ művelet elbukik és semmi nem változik (atomikus).
        private IEnumerable<int> RaiseOrLowerWork(Node corner, int delta)
        {
            var planned = new WorkResult<Dictionary<int, int>>();
            foreach (int unit in TerrainElevationPlanner.CreateWork(data, corner.Id, delta, settings.MaxHeight, planned, elevationPlan)) yield return unit;
            var pending = planned.Value;
            if (pending == null) yield break;
            var valid = new WorkResult<bool>();
            foreach (int unit in ValidateRoadsAgainstPendingTerrainWork(pending, valid)) yield return unit;
            if (!valid.Value) yield break;

            List<Node> changed = generatingTerrain ? null : new List<Node>(pending.Count);
            foreach (KeyValuePair<int, int> kv in pending)
            {
                yield return 1;
                Node nd = data.Nodes[kv.Key];
                if (nd.W == kv.Value) continue;
                nd.W = kv.Value;
                nd.zPos = nd.W * tileSizeM;   // zPos szinkron a hidrológiához
                changed?.Add(nd);
            }
            if (!generatingTerrain) foreach (int unit in ApplyNodeChangesWork(changed)) yield return unit;
        }

        private IEnumerable<int> ValidateRoadsAgainstPendingTerrainWork(Dictionary<int, int> pending, WorkResult<bool> result, bool allowVegetation = false)
        {
            result.Value = true;
            if (roads.Count == 0 && SkidTrailCount == 0 && buildingTiles.Count == 0 && GroundReserved == null && VegetationOccupied == null && MobileOccupied == null) yield break;

            int HeightOf(Node nd) => pending.TryGetValue(nd.Id, out int v) ? v : nd.W;
            Tile[] nodeTiles = new Tile[4];

            var affectedRoadTiles = new HashSet<int>();
            foreach (var (nodeId, height) in pending)
            {
                yield return 1;
                Node node = data.Nodes[nodeId];
                int count = data.GetTilesByNode(node, nodeTiles);
                for (int i = 0; i < count; i++)
                {
                    int id = nodeTiles[i].Id;
                    if (node.W != height && IsTerrainEditBlocked(id, allowVegetation))
                    { result.Value = false; yield break; }
                    if (roads.Has(id)) affectedRoadTiles.Add(id);
                }
            }

            foreach (int tileId in affectedRoadTiles)
                if (!ValidateExistingRoadAgainstTerrain(tiles[tileId], HeightOf))
                { result.Value = false; yield break; }

            yield break;
        }

        private bool ValidateExistingRoadAgainstTerrain(Tile t, Func<Node, int> heightOf)
        {
            int w = heightOf(t.W);
            int s = heightOf(t.S);
            int e = heightOf(t.E);
            int n = heightOf(t.N);
            if (!RoadTerrainStaysAboveWater(w, s, e, n)) return false;

            if (TryGetFullLockedRoadSurface(t, out int sw, out int ss, out int se, out int sn))
                return ValidateLockedRoadPlacement(roads.GetEdges(t.Id), w, s, e, n, sw, ss, se, sn, followGround: true).IsValid;

            return AnalyzeRoadPlacement(t, roads.GetEdges(t.Id), heightOf).IsValid;
        }
    }
}
