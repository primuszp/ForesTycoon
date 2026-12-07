using System;
using System.Collections.Generic;
using ForesTycoon.Ecology;

namespace ForesTycoon.Map
{
    internal sealed partial class TerrainMap
    {
        /// <summary>Lake volume moved by the last hourly exchange (m³ per tile area, +in / −out), for diagnostics and tests.</summary>
        internal double LastLakeExchange { get; private set; }
        // shortcut: a fixed game value, not yet a rule-graph parameter; expose it as a tuning value when players need to tweak it.
        internal const double PondThresholdMillimetres = 150;

        // The bank zone: tiles within reach of standing water, for the bank seepage rule and the water lens.
        internal const int BankReach = 3;
        internal const double NoBank = 99;
        private byte[] bankDistance;
        private float[] bankStage;

        /// <summary>Tiles from the nearest lake, pond or canal tile (0 on the water); <see cref="NoBank"/> beyond <see cref="BankReach"/>.</summary>
        public double BankDistance(int tileId) => bankDistance != null && IsValidTileId(tileId) && bankDistance[tileId] <= BankReach ? bankDistance[tileId] : NoBank;
        /// <summary>Height of the tile's ground above that water's surface (m, not below 0); 0 beyond reach.</summary>
        public double BankHeight(int tileId)
        {
            if (BankDistance(tileId) == NoBank) return 0;
            Tile t = tiles[tileId];
            return Math.Max(0, (t.W.zPos + t.S.zPos + t.E.zPos + t.N.zPos) / 4f - bankStage[tileId]);
        }

        // Breadth-first from every water tile in id order, so ties always resolve the same way.
        private IEnumerable<int> BankFieldWork()
        {
            var distance = new byte[tiles.Length];
            var stage = new float[tiles.Length];
            Array.Fill(distance, byte.MaxValue);
            var queue = new Queue<int>();
            for (int id = 0; id < tiles.Length; id++)
            {
                yield return 1;
                Tile t = tiles[id];
                if (!ShouldDrawStandingWater(t)) continue;
                float sum = 0; int wet = 0;
                foreach (Node n in new[] { t.W, t.S, t.E, t.N })
                    if (hydro.NodeWaterDepth[n.Id] > 0) { sum += n.zPos + hydro.NodeWaterDepth[n.Id]; wet++; }
                distance[id] = 0; stage[id] = wet > 0 ? sum / wet : t.Low * tileSizeM;
                queue.Enqueue(id);
            }
            var adjacent = new Tile[8];
            while (queue.TryDequeue(out int id))
            {
                yield return 1;
                if (distance[id] >= BankReach) continue;
                int count = data.GetAdjacentTiles(tiles[id], adjacent);
                for (int i = 0; i < count; i++)
                {
                    int next = adjacent[i].Id;
                    if (distance[next] != byte.MaxValue) continue;
                    distance[next] = (byte)(distance[id] + 1); stage[next] = stage[id];
                    queue.Enqueue(next);
                }
            }
            bankDistance = distance; bankStage = stage;
        }

        IEnumerable<int> IForestHabitat.ExchangeStandingWaterWork(EnvironmentSystem environment, double hours) =>
            ExchangeStandingWaterWork(environment, hours);

        // Rain and runoff that reached a lake tile wait in its surface store; lakes no longer export them.
        // A tile's water is spread over its four corner nodes, each node standing for one tile area.
        internal IEnumerable<int> ExchangeStandingWaterWork(EnvironmentSystem environment, double hours)
        {
            float[] standing = hydro.StandingDepths;
            if (standing == null) yield break;
            // Settling redistributes every basin of the map (measured 2.5–3 s of sliced work on 256² in rain).
            // Larger maps settle less often; rain meanwhile waits in the saved surface stores.
            int every = SettleEveryHours;
            if (every > 1) {
                long hour = (long)Math.Floor(environment.Time / EnvironmentSystem.LakeSettleSeconds);
                if (hour % every != 0) yield break;
                hours *= every;
            }
            var depths = (float[])standing.Clone();
            double moved = 0;
            for (int id = 0; id < tiles.Length; id++)
            {
                yield return 1;
                Tile tile = tiles[id];
                bool lake = ShouldDrawStandingWater(tile);
                double inflow = environment.SurfaceDepth(id);
                // A deep puddle (water gathered in a hollow, slow to soak into clay) becomes a pond; settling
                // spills it on to lower ground when the tile is not a closed hollow.
                if (!lake && inflow < PondThresholdMillimetres) continue;
                // The sea and lakes at the groundwater line stay at that line: rain on them joins the groundwater,
                // evaporation is replaced from it. Settling them would only redistribute the whole map each hour.
                if (lake && HeldByGroundwater(tile, standing)) {
                    if (inflow > 0) environment.SetWater(id, EnvironmentSystem.WaterStore.Surface, 0);
                    continue;
                }
                // shortcut: open-water evaporation runs at the full potential even while the surface rule also
                // evaporates the rain on this tile; split the two if wet-weather lake levels look too low.
                double loss = lake ? environment.PotentialEvaporation(id) * hours : 0;
                if (inflow > 0) environment.SetWater(id, EnvironmentSystem.WaterStore.Surface, 0);
                if (!lake) pondSources.Add(id);
                float perCorner = (float)((inflow - loss) / 1000 / 4);
                if (perCorner == 0) continue;
                foreach (Node n in new[] { tile.W, tile.S, tile.E, tile.N })
                {
                    float before = depths[n.Id];
                    depths[n.Id] = Math.Max(0, before + perCorner);
                    moved += depths[n.Id] - before;
                }
            }
            LastLakeExchange = moved;
            if (Math.Abs(moved) < 1e-5) yield break;
            var wasWater = new bool[tiles.Length];
            for (int id = 0; id < tiles.Length; id++) { wasWater[id] = ShouldDrawStandingWater(tiles[id]); yield return 1; }
            foreach (int unit in RebuildHydrologyWork(depths, null, settle: true)) yield return unit;
            int firstNew = -1, pondTile = -1;
            for (int id = 0; id < tiles.Length; id++)
            {
                yield return 1;
                if (wasWater[id] || !ShouldDrawStandingWater(tiles[id])) continue;
                if (firstNew < 0) firstNew = id;
                if (pondTile < 0 && pondSources.Contains(id)) pondTile = id;
            }
            // New water on dry ground: a pond where a deep puddle settled, otherwise a lake spilling over its rim.
            if (pondTile >= 0) { PondsFormed++; LastPondTile = pondTile; }
            else if (firstNew >= 0) { FloodsStarted++; LastFloodTile = firstNew; }
            pondSources.Clear();
        }

        /// <summary>Water hours between lake settlements: 1 up to 64² tiles, growing with the area (16 on 256²).</summary>
        internal int SettleEveryHours => Math.Max(1, tiles.Length / 4096);

        private bool HeldByGroundwater(Tile tile, float[] standing)
        {
            float line = settings.GroundwaterLevel + 1e-3f;
            foreach (Node n in new[] { tile.W, tile.S, tile.E, tile.N })
                if (standing[n.Id] > 0 && n.zPos + standing[n.Id] > line) return false;
            return true;
        }

        // Presentation counters for the forest journal; they are not saved and restart at zero after loading.
        internal int FloodsStarted { get; private set; }
        internal int PondsFormed { get; private set; }
        internal int LastFloodTile { get; private set; } = -1;
        internal int LastPondTile { get; private set; } = -1;
        private readonly HashSet<int> pondSources = new();
    }
}
