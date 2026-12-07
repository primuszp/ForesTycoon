using System;
using System.Collections.Generic;

namespace ForesTycoon.Map
{
    /// <summary>
    /// Vízállapot számítása a terep magasságából: álló víz (tó/tenger) BFS-medencékkel,
    /// gravitációs spill-szint (Dijkstra) per node, valamint a nedvesség-térkép.
    /// GL-mentes; a renderer csak olvassa a kimeneti kollekciókat és a prediktátumokat.
    /// </summary>
    sealed class Hydrology
    {
        internal const int ModelVersion = 3;
        private readonly TerrainData data;
        private readonly TerrainSettings settings;
        private float[] standingDepths;
        private Dictionary<int,float> inletStages = new();
        /// <summary>Standing (lake) water depth per node, without the moving river layer.</summary>
        internal float[] StandingDepths => standingDepths;
        internal float InletStage(int id) => inletStages.TryGetValue(id,out float head) ? head : data.Nodes[id].zPos + RiverWaterHeight;

        // ── Kimeneti állapot (a renderer ezeket olvassa) ─────────────────────
        public HashSet<int> RiverNodeIds { get; } = new HashSet<int>();
        public HashSet<int> StandingWaterTileIds { get; private set; } = new HashSet<int>();
        public float[] TileMoisture { get; private set; }
        public float[] NodeWaterDepth { get; private set; }

        private float MinimumWaterDepth => settings.MinimumWaterDepth;
        private float RiverWaterHeight => settings.RiverWaterHeight;
        private int TileSizeM => data.TileSizeM;

        public Hydrology(TerrainData data, TerrainSettings settings)
        {
            this.data = data;
            this.settings = settings;
            TileMoisture = new float[data.Tiles.Length];
        }

        // ── Teljes újraszámítás ──────────────────────────────────────────────
        public void Rebuild() => SimulationWork.Complete(RebuildWork());

        internal IEnumerable<int> RebuildWork(float[] retainedDepths = null, IReadOnlyDictionary<int,float> savedInlets = null, bool settle = false)
        {
            // A sliced rebuild spans rendered frames. Keep the published water intact
            // until every basin, moisture value and node depth has been calculated.
            var next = new Hydrology(data, settings);
            foreach (int id in RiverNodeIds) { next.RiverNodeIds.Add(id); yield return 1; }
            // settle: new lake volumes on unchanged terrain, so the river inlets keep their current stages.
            foreach (int unit in next.RebuildCoreWork(retainedDepths ?? standingDepths,
                retainedDepths == null || settle ? inletStages : savedInlets, retainedDepths != null && !settle)) yield return unit;
            standingDepths = next.standingDepths;
            inletStages = next.inletStages;
            StandingWaterTileIds = next.StandingWaterTileIds;
            TileMoisture = next.TileMoisture;
            NodeWaterDepth = next.NodeWaterDepth;
        }

        private IEnumerable<int> RebuildCoreWork(float[] retainedDepths, IReadOnlyDictionary<int,float> knownInlets, bool restoring)
        {
            Tile[] tiles = data.Tiles;
            StandingWaterTileIds.Clear();
            Array.Clear(TileMoisture, 0, TileMoisture.Length);

            foreach (int unit in BuildGravityWaterFromTerrainWork(retainedDepths,knownInlets,restoring)) yield return unit;

            Tile[] adjacentTiles = new Tile[4];
            for (int i = 0; i < tiles.Length; i++)
            {
                yield return 1;
                Tile tile = tiles[i];
                float ground = (tile.W.zPos + tile.S.zPos + tile.E.zPos + tile.N.zPos) * .25f;
                float moisture = ShouldDrawStandingWater(tile) ? 1.0f : HasDynamicWater(tile) ? BankMoisture(tile,ground,.8f) : 0.0f;

                int riverCorners = CountRiverCorners(tile);
                if (riverCorners >= 2) moisture = Math.Max(moisture, 0.8f);

                int adjacentCount = data.GetAdjacentTiles(tile, adjacentTiles);
                for (int j = 0; j < adjacentCount; j++)
                {
                    Tile adjacent = adjacentTiles[j];
                    if (ShouldDrawStandingWater(adjacent))
                        moisture = Math.Max(moisture, BankMoisture(adjacent,ground,.6f));
                    else if (HasDynamicWater(adjacent))
                        moisture = Math.Max(moisture, BankMoisture(adjacent,ground,.45f));
                    else if (CountRiverCorners(adjacent) >= 2)
                        moisture = Math.Max(moisture, 0.45f);
                }

                if (tile.Low <= 2) moisture = Math.Max(moisture, 0.35f);
                TileMoisture[i] = moisture;
            }
        }

        private float BankMoisture(Tile water, float ground, float saturation)
        {
            // A bank one elevation step above the water receives half the moisture
            // of a bank at the waterline, even when both share a tile with the lake.
            int wet = 0;
            float stages = 0;
            Accumulate(water.W); Accumulate(water.S); Accumulate(water.E); Accumulate(water.N);
            if (wet == 0) return 0;
            float exposure = wet / 4f;
            return saturation * exposure / (1 + Math.Max(0,ground-stages/wet)/TileSizeM);
            void Accumulate(Node n) {
                if (NodeWaterDepth[n.Id] < MinimumWaterDepth) return;
                stages += n.zPos + NodeWaterDepth[n.Id];
                wet++;
            }
        }

        // A node's spill elevation is the lowest crest on any route to an open boundary.
        // Below sea level the boundary receives water at sea level. Elsewhere it drains freely.
        private IEnumerable<int> BuildGravityWaterFromTerrainWork(float[] retainedDepths, IReadOnlyDictionary<int,float> knownInlets, bool restoring)
        {
            var nodes = data.Nodes;
            int count = nodes.Length;
            NodeWaterDepth = new float[count];
            var spill = new float[count];
            var receiver = new int[count];

            var supplied = new bool[count];
            var heads = new float[count];
            var queue = new PriorityQueue<Node, float>();
            for (int id = 0; id < count; id++)
            {
                yield return 1;
                var node = nodes[id];
                bool border = node.U == 0 || node.V == 0 || node.U == data.NodeCols-1 || node.V == data.NodeRows-1;
                spill[id] = border ? Math.Max(settings.SeaLevel, node.zPos) : float.PositiveInfinity;
                receiver[id] = -1;
                heads[id] = float.NegativeInfinity;

                if (border) queue.Enqueue(node, spill[id]);
            }

            var neighbors = new Node[8];
            var passes = new float[8];

            while (queue.TryDequeue(out var node, out float head))
            {
                yield return 1;
                if (head != spill[node.Id]) continue;

                int n = DrainageNeighbours(node, neighbors, passes);
                for (int i = 0; i < n; i++)
                {
                    int id = neighbors[i].Id;
                    float candidate = Math.Max(head, passes[i]);
                    if (candidate >= spill[id]) continue;
                    spill[id] = candidate;
                    receiver[id] = node.Id;
                    queue.Enqueue(neighbors[i], candidate);
                }
            }

            // A river enters at its own hydraulic head. A connection to a deeper
            // basin cannot increase that head to the receiving basin's outer rim.
            // Freshly generated sources initialise their local lake; established
            // sources carry their last absolute stage across a terrain edit.
            foreach (int id in RiverNodeIds)
            {
                yield return 1;
                float bed = nodes[id].zPos;
                // Stored lake water drains as a finite volume. Only the local
                // stream depth is a continuing supply after the first generation.
                float inlet = bed + RiverWaterHeight;
                if (knownInlets != null && knownInlets.TryGetValue(id,out float surveyed)) {
                    inletStages[id] = surveyed;
                    Offer(id,Math.Min(surveyed,inlet));
                } else {
                    inletStages[id] = inlet;
                    Offer(id,Math.Max(inlet,spill[id]-TerrainSettings.ShoreFreeboard));
                }
            }
            while (queue.TryDequeue(out var node,out float priority))
            {
                yield return 1;
                int id = node.Id;
                float head = heads[id];
                if (-priority != head) continue;
                int n = DrainageNeighbours(node,neighbors,passes);
                for (int j=0; j<n; j++)
                {
                    var next = neighbors[j];
                    if (head < passes[j]-TerrainSettings.ShoreFreeboard) continue;
                    bool downstream = receiver[id] == next.Id;
                    bool submerged = next.zPos < head && next.zPos < spill[next.Id]-TerrainSettings.ShoreFreeboard;
                    if (downstream || submerged) Offer(next.Id,head);
                }
            }

            void Offer(int id,float incoming)
            {
                float bed = nodes[id].zPos;
                float cap = spill[id]-TerrainSettings.ShoreFreeboard;
                float head = Math.Min(incoming,cap > bed ? cap : bed+RiverWaterHeight);
                if (head <= heads[id]) return;
                heads[id] = head;
                supplied[id] = true;
                queue.Enqueue(nodes[id],-head);
            }

            bool hasStoredWater = false;
            for (int id=0; id<count; id++)
            {
                yield return 1;
                float bed = nodes[id].zPos, cap = spill[id]-TerrainSettings.ShoreFreeboard;
                float stage = Math.Min(cap,Math.Max(settings.GroundwaterLevel,heads[id]));
                if (stage-bed >= MinimumWaterDepth) NodeWaterDepth[id] = stage-bed;
                // Checkpoints also contain the moving river layer. On their own
                // saved geometry only a depression can contain retained lake water.
                if (retainedDepths != null && (!restoring || cap > bed) && retainedDepths[id] > NodeWaterDepth[id]) {
                    NodeWaterDepth[id] = retainedDepths[id];
                    hasStoredWater = true;
                }
            }
            // Most edits leave the wet part of the map alone. A stored column is
            // already at rest if it cannot spill outside or over any adjacent pass
            // toward a lower surface. Only build the basin tree for an actual spill.
            bool redistribute = false;
            for (int id=0; hasStoredWater && !redistribute && id<count; id++)
            {
                yield return 1;
                if (NodeWaterDepth[id] <= 0) continue;
                var node = nodes[id];
                float stage = node.zPos+NodeWaterDepth[id];
                if (stage > spill[id]-TerrainSettings.ShoreFreeboard+1e-6f) { redistribute = true; break; }
                int n = DrainageNeighbours(node,neighbors,passes);
                for (int j=0; j<n; j++) {
                    var other = neighbors[j];
                    if (stage <= passes[j]-TerrainSettings.ShoreFreeboard+1e-6f) continue;
                    if (NodeWaterDepth[other.Id] > 0 && stage <= other.zPos+NodeWaterDepth[other.Id]+1e-6f) continue;
                    redistribute = true;
                    break;
                }
            }
            if (redistribute)
            {
                var storage = new BasinStorage(count);
                for (int id=0; id<count; id++)
                {
                    yield return 1;
                    var node = nodes[id];
                    storage.AddColumn(id,node.zPos,NodeWaterDepth[id]);
                    int n = DrainageNeighbours(node,neighbors,passes);
                    for (int j=0; j<n; j++)
                        if (neighbors[j].Id > id) storage.AddPass(id,neighbors[j].Id,passes[j]-TerrainSettings.ShoreFreeboard);
                    if (node.U == 0 || node.V == 0 || node.U == data.NodeCols-1 || node.V == data.NodeRows-1)
                        storage.AddPass(id,count,Math.Max(settings.SeaLevel,node.zPos)-TerrainSettings.ShoreFreeboard);
                }
                foreach (int unit in storage.SettleWork(NodeWaterDepth)) yield return unit;
            }
            foreach (var tile in data.Tiles)
            {
                yield return 1;
                if (HasDynamicWater(tile)) StandingWaterTileIds.Add(tile.Id);
            }

            standingDepths = NodeWaterDepth;
            if (RiverNodeIds.Count == 0) yield break;
            NodeWaterDepth = new float[count];
            var openChannel = new bool[count];
            for (int id=0; id<count; id++)
            {
                yield return 1;
                NodeWaterDepth[id] = standingDepths[id];
                if (standingDepths[id] > 0) continue;
                float layer = heads[id]-nodes[id].zPos;
                if (layer >= MinimumWaterDepth) {
                    NodeWaterDepth[id] = layer;
                    openChannel[id] = true;
                }
            }
            // Flow still reaches its downstream receiver on a flat meadow. Only water
            // confined by banks can maintain a standing surface above that meadow.
            // A level reach shares its lowest side bank, independently of traversal order.
            foreach (int unit in LimitChannelLevelsWork(openChannel,supplied)) yield return unit;
        }

        private IEnumerable<int> LimitChannelLevelsWork(bool[] openChannel, bool[] flowPath)
        {
            var reach = new List<int>();
            var neighbors = new Node[4];
            for (int id = 0; id < openChannel.Length; id++)
            {
                yield return 1;
                if (!openChannel[id]) continue;
                int bed = data.Nodes[id].zPos;
                float lowestBank = float.PositiveInfinity;
                reach.Clear();
                reach.Add(id);
                openChannel[id] = false;
                for (int i = 0; i < reach.Count; i++)
                {
                    yield return 1;
                    int n = data.GetNeighbours(data.Nodes[reach[i]],neighbors);
                    for (int j = 0; j < n; j++) {
                        var other = neighbors[j];
                        if (other.zPos == bed && openChannel[other.Id]) {
                            openChannel[other.Id] = false;
                            reach.Add(other.Id);
                        }
                        else if (!flowPath[other.Id] && NodeWaterDepth[other.Id] == 0)
                            lowestBank = Math.Min(lowestBank,other.zPos);
                    }
                }
                float capacity = lowestBank - TerrainSettings.ShoreFreeboard - bed;
                if (capacity >= RiverWaterHeight) continue;
                foreach (int member in reach) {
                    yield return 1;
                    NodeWaterDepth[member] = capacity < MinimumWaterDepth ? 0 : Math.Min(NodeWaterDepth[member],capacity);
                }
            }
        }

        private int DrainageNeighbours(Node node, Node[] neighbors, float[] passes)
        {
            int n = data.GetNeighbours(node, neighbors);
            for (int i = 0; i < n; i++) passes[i] = Math.Max(node.zPos, neighbors[i].zPos);
            // Diagonally opposed hollows communicate only above the saddle separating them.
            foreach (var tile in data.GetTilesByNode(node))
            {
                bool we = node == tile.W || node == tile.E;
                var other = we ? (node == tile.W ? tile.E : tile.W) : (node == tile.N ? tile.S : tile.N);
                float a = we ? tile.N.zPos : tile.W.zPos, b = we ? tile.S.zPos : tile.E.zPos;
                if (Math.Min(a,b) <= Math.Max(node.zPos,other.zPos)) continue;
                neighbors[n] = other;
                passes[n++] = (a*b - (float)node.zPos*other.zPos) / (a+b-node.zPos-other.zPos);
            }
            return n;
        }
        // ── Prediktátumok ────────────────────────────────────────────────────
        public int CountRiverCorners(Tile tile)
        {
            int count = 0;
            if (RiverNodeIds.Contains(tile.W.Id)) count++;
            if (RiverNodeIds.Contains(tile.S.Id)) count++;
            if (RiverNodeIds.Contains(tile.E.Id)) count++;
            if (RiverNodeIds.Contains(tile.N.Id)) count++;
            return count;
        }

        public bool HasDynamicWater(Tile tile)
        {
            return NodeWaterDepth[tile.N.Id] >= MinimumWaterDepth
                || NodeWaterDepth[tile.S.Id] >= MinimumWaterDepth
                || NodeWaterDepth[tile.E.Id] >= MinimumWaterDepth
                || NodeWaterDepth[tile.W.Id] >= MinimumWaterDepth;
        }

        // Extend the local stage into the bank for clipping. All tiles incident on a
        // node use the same value, including tiles on opposite sides of a chunk seam.
        internal float RestWaterLevel(Node node)
        {
            if (NodeWaterDepth[node.Id] >= MinimumWaterDepth) return node.zPos + NodeWaterDepth[node.Id];
            float lowest = float.PositiveInfinity;
            int nearest = 3;
            for (int u = Math.Max(0,node.U-1); u <= Math.Min(data.NodeCols-1,node.U+1); u++)
            for (int v = Math.Max(0,node.V-1); v <= Math.Min(data.NodeRows-1,node.V+1); v++)
            {
                var near = data.GetNode(u,v);
                float depth = NodeWaterDepth[near.Id];
                int distance = Math.Abs(u-node.U)+Math.Abs(v-node.V);
                if (depth < MinimumWaterDepth || distance > nearest) continue;
                // A shared dry bank clips to the lower of two equally near pools.
                // A pool one diagonal away cannot tilt a shoreline touching this bank.
                float stage = near.zPos + depth;
                lowest = distance < nearest ? stage : Math.Min(lowest,stage);
                nearest = distance;
            }
            if (float.IsPositiveInfinity(lowest)) return Math.Min(node.zPos, settings.GroundwaterLevel);
            // A dry node on a flat floodplain bounds the channel even when the
            // adjacent stream surface stands slightly above its bed.
            return lowest > node.zPos ? node.zPos - RiverWaterHeight : lowest;
        }

        private int CountCornersBelowWater(Tile tile)
        {
            int count = 0;
            if (tile.W.zPos < settings.GroundwaterLevel) count++;
            if (tile.S.zPos < settings.GroundwaterLevel) count++;
            if (tile.E.zPos < settings.GroundwaterLevel) count++;
            if (tile.N.zPos < settings.GroundwaterLevel) count++;
            return count;
        }

        private bool HasAdjacentWetBankPair(Tile tile)
        {
            bool westWet = tile.W.zPos < settings.GroundwaterLevel;
            bool southWet = tile.S.zPos < settings.GroundwaterLevel;
            bool eastWet = tile.E.zPos < settings.GroundwaterLevel;
            bool northWet = tile.N.zPos < settings.GroundwaterLevel;

            return (westWet && southWet)
                || (southWet && eastWet)
                || (eastWet && northWet)
                || (northWet && westWet);
        }

        public bool ShouldDrawStandingWater(Tile tile)
        {
            return StandingWaterTileIds.Contains(tile.Id);
        }

        private bool HasAdjacentRiverBankPair(Tile tile)
        {
            bool westRiver = RiverNodeIds.Contains(tile.W.Id);
            bool southRiver = RiverNodeIds.Contains(tile.S.Id);
            bool eastRiver = RiverNodeIds.Contains(tile.E.Id);
            bool northRiver = RiverNodeIds.Contains(tile.N.Id);

            return (westRiver && southRiver)
                || (southRiver && eastRiver)
                || (eastRiver && northRiver)
                || (northRiver && westRiver);
        }

        public bool CanRenderFallbackRiver(Tile tile)
        {
            if (!IsRiverWaterTile(tile)) return false;
            if (settings.GroundwaterLevel - tile.Low * TileSizeM < MinimumWaterDepth) return false;
            return CountCornersBelowWater(tile) >= 2 && HasAdjacentWetBankPair(tile);
        }

        public bool IsRiverWaterTile(Tile tile)
        {
            if (StandingWaterTileIds.Contains(tile.Id)) return false;
            int rc = CountRiverCorners(tile);
            if (rc < 2) return false;
            if (rc == 2 && !HasAdjacentRiverBankPair(tile)) return false;
            return true;
        }
    }
}
