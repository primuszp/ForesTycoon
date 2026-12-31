using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon.Map
{
    internal sealed partial class TerrainMap
    {
        public int RoadCount => roads.Count;
        // Rails share the earthwork and its locked corners, never the driving graph.
        private readonly Dictionary<int, RoadEdge> railEdges = new();
        internal bool IsRail(int id) => railEdges.ContainsKey(id);
        internal bool HasRailBed(int id) => railEdges.GetValueOrDefault(id) != RoadEdge.None;
        internal bool HasTransportSurface(int id) => roads.Has(id) || HasRailBed(id);
        internal bool HasTransportSurfaces => roads.Count != 0 || railEdges.Count != 0;
        internal bool HasTransportDeck(int id) => HasTransportSurface(id) || IsSkidTrail(id);
        private RoadEdge SurfaceEdges(int id) => roads.Has(id) ? roads.GetEdges(id) : railEdges.GetValueOrDefault(id);
        public bool IsRoadTile(int tileId) => IsValidTileId(tileId) && roads.Has(tileId);

        internal RoadEdge RailEdges(int id) => railEdges.GetValueOrDefault(id);

        /// <summary>The two edges of <paramref name="id"/> a track or road passing from one neighbour to the other uses.</summary>
        internal RoadEdge PassEdges(int previous, int id, int next)
        {
            int size = nodeRows - 1;
            return EdgeToNeighbor(id / size, id % size, previous / size, previous % size) |
                EdgeToNeighbor(id / size, id % size, next / size, next % size);
        }

        /// <summary>A road and a track cross on a tile only square on, as two straights over a level surface.</summary>
        internal bool LevelCrossingFits(int id, RoadEdge road, RoadEdge rail)
        {
            static bool Straight(RoadEdge e) => e == (RoadEdge.WS | RoadEdge.EN) || e == (RoadEdge.SE | RoadEdge.NW);
            if (!Straight(road) || !Straight(rail) || (road & rail) != 0) return false;
            var t = tiles[id];
            int Z(Node n) => roadSurfaceW.TryGetValue(n.Id, out int h) ? h : n.W;
            return Z(t.W) == Z(t.S) && Z(t.S) == Z(t.E) && Z(t.E) == Z(t.N);
        }

        public int[] FindDemoRoadRoute() => RoadPathfinder.FindDemoRoute(roads, nodeRows - 1);

        /// <summary>Centre and slope (dz/dx, dz/dy) of the frozen road surface of a road tile.</summary>
        public bool TryGetRoadSurface(int tileId, out Vector3 center, out Vector2 gradient)
        {
            gradient = Vector2.Zero;
            if (!TryGetRoadTileCenter(tileId, out center)) return false;
            Tile tile = tiles[tileId];
            Vector3 w = RoadCorner(tile.W), s = RoadCorner(tile.S), n = RoadCorner(tile.N);
            Vector3 normal = Vector3.Cross(s - w, n - w);
            gradient = new Vector2(-normal.X / normal.Z, -normal.Y / normal.Z);
            return true;
        }

        public bool TryGetRoadTileCenter(int tileId, out Vector3 center)
        {
            if (!IsValidTileId(tileId) || !roads.Has(tileId))
            {
                center = Vector3.Zero;
                return false;
            }

            Tile tile = tiles[tileId];
            center = (RoadCorner(tile.W) + RoadCorner(tile.S) + RoadCorner(tile.E) + RoadCorner(tile.N)) * 0.25f;
            return true;
        }

        public bool AddRoadTile(Tile t)
        {
            RoadEdge edges = RoadEdge.WS | RoadEdge.EN | GetNetworkEdges(t.Id);
            RoadPlacement placement = AnalyzeRoadPlacement(t, edges);
            if (!placement.IsValid) return false;

            bool added = roads.Add(t.Id, edges);
            if (added)
            {
                skidTrails.Remove(t.Id);
                CaptureRoadSurface(t, placement); InvalidateSurface();
                chunkIndex.MarkTileAndNeighboursDirty(t.Id, ChunkDirtyFlags.Roads | ChunkDirtyFlags.Foundations);
            }
            return added;
        }

        // OpenTTD-stílusú útépítés: az elemzés eldönti, hogy az út a természetes
        // terepre ülhet-e, vagy flat foundation vezetőfelületet kell befagyasztani.
        public bool IsRoadBuildable(Tile t) => IsRoadBuildable(t, RoadEdge.WS | RoadEdge.EN);

        private bool IsRoadBuildable(Tile t, RoadEdge edges)
        {
            return AnalyzeRoadPlacement(t, edges).IsValid;
        }

        internal RoadPlacement AnalyzeRoadPlacement(Tile t, RoadEdge requestedEdges)
        {
            return AnalyzeRoadPlacement(t, requestedEdges, n => n.W);
        }

        // Roads follow the ground: a road never raises earthwork by itself, only the player's terraforming under a
        // fixed road surface does. Rails grade like OpenTTD: natural ground, else an inclined, else a level foundation.
        private RoadPlacement AnalyzeRoadPlacement(Tile t, RoadEdge requestedEdges, Func<Node, int> heightOf,
            Dictionary<int, int> planned = null, RoadEdge earlier = RoadEdge.None, bool rail = false)
        {
            if (t == null) return RoadPlacement.Invalid;
            // A road may cross a plain straight track square on: a level crossing.
            bool crossing = !rail && IsRail(t.Id) && GroundReserved?.Invoke(t.Id) != true && (roads.Has(t.Id) || CrossingRefused?.Invoke(t.Id) != true) &&
                LevelCrossingFits(t.Id, earlier | requestedEdges | GetNetworkEdges(t.Id), railEdges[t.Id]);
            if (IsBuildingTile(t.Id) || HasGroundReservation(t.Id) && !crossing || !roads.Has(t.Id) && HasMobileObject(t.Id)) return RoadPlacement.Invalid;
            if (hydro.ShouldDrawStandingWater(t)) return RoadPlacement.Invalid;

            RoadEdge mergedEdges = earlier | requestedEdges | GetNetworkEdges(t.Id);
            if (mergedEdges == RoadEdge.None) return RoadPlacement.Invalid;

            int w = heightOf(t.W);
            int s = heightOf(t.S);
            int e = heightOf(t.E);
            int n = heightOf(t.N);
            if (!RoadTerrainStaysAboveWater(w, s, e, n)) return RoadPlacement.Invalid;

            if (!rail)
            {
                // A corner another road already fixed keeps its height; every other corner is the ground.
                int Surface(Node node, int ground) => TryRoadLock(node, planned, out int locked) ? locked : ground;
                return ValidateLockedRoadPlacement(mergedEdges, w, s, e, n,
                    Surface(t.W, w), Surface(t.S, s), Surface(t.E, e), Surface(t.N, n), followGround: true);
            }

            if ((earlier != RoadEdge.None || roads.Has(t.Id)) &&
                TryGetFullLockedRoadSurface(t, out int lw, out int ls, out int le, out int ln, planned))
                return ValidateLockedRoadPlacement(mergedEdges, w, s, e, n, lw, ls, le, ln);

            TileShapeInfo shape = TileShapeInfo.FromCorners(w, s, e, n);

            // The track follows the natural ground only when it is flat or a ramp along the track.
            bool naturalAllowed = shape.Kind == TileShapeKind.Flat
                || (shape.Kind == TileShapeKind.Ramp && IsSimpleRoadShape(mergedEdges) && IsRampAligned(shape, mergedEdges));
            if (naturalAllowed && RoadSurfaceLocksMatch(t, w, s, e, n, planned))
                return new RoadPlacement(RoadPlacementKind.NaturalSurface, w, s, e, n);

            // A straight raises its lower end into a ramp along the track (OpenTTD's inclined foundation).
            if (IsSimpleRoadShape(mergedEdges) && InclinedFoundation(mergedEdges, w, s, e, n) is (int fw, int fs, int fe, int fn)
                && RoadSurfaceLocksMatch(t, fw, fs, fe, fn, planned)
                && BankFits(t.W, w, fw) && BankFits(t.S, s, fs) && BankFits(t.E, e, fe) && BankFits(t.N, n, fn))
                return new RoadPlacement(RoadPlacementKind.FoundationSurface, fw, fs, fe, fn);

            // Otherwise a level foundation at the highest corner (OpenTTD's leveled foundation).
            if (!TryResolveFlatFoundationLevel(t, shape.Max, w, s, e, n, planned, out int level))
                return RoadPlacement.Invalid;

            return new RoadPlacement(RoadPlacementKind.FoundationSurface, level, level, level, level);
        }

        // The deck of a straight: each end edge level at its higher corner, at most one step apart.
        private static (int W, int S, int E, int N)? InclinedFoundation(RoadEdge edges, int w, int s, int e, int n)
        {
            if ((edges & (RoadEdge.WS | RoadEdge.EN)) != 0)
            {
                int a = Math.Max(w, s), b = Math.Max(e, n);
                return Math.Abs(a - b) <= 1 ? (a, a, b, b) : null;
            }
            int c = Math.Max(s, e), d = Math.Max(n, w);
            return Math.Abs(c - d) <= 1 ? (d, c, c, d) : null;
        }

        private RoadPlacement ValidateLockedRoadPlacement(
            RoadEdge edges,
            int terrainW, int terrainS, int terrainE, int terrainN,
            int surfaceW, int surfaceS, int surfaceE, int surfaceN, bool followGround = false)
        {
            LockedRoadSurfaceResult result = RoadPlacementRules.ValidateLockedSurface(edges,
                terrainW, terrainS, terrainE, terrainN, surfaceW, surfaceS, surfaceE, surfaceN, followGround);
            RoadPlacementKind kind = result switch
            {
                LockedRoadSurfaceResult.NaturalSurface => RoadPlacementKind.NaturalSurface,
                LockedRoadSurfaceResult.FoundationSurface => RoadPlacementKind.FoundationSurface,
                _ => RoadPlacementKind.Invalid
            };
            return kind == RoadPlacementKind.Invalid
                ? RoadPlacement.Invalid
                : new RoadPlacement(kind, surfaceW, surfaceS, surfaceE, surfaceN);
        }

        private bool RoadTerrainStaysAboveWater(int w, int s, int e, int n)
        {
            int min = Math.Min(Math.Min(w, s), Math.Min(e, n));
            return min * tileSizeM >= settings.GroundwaterLevel;
        }

        private static bool IsSimpleRoadShape(RoadEdge edges)
            => RoadPlacementRules.IsSimple(edges);

        // Csak Ramp esetén: a rámpa iránya egyezik-e az út irányával.
        // WS+EN irány: W==S és E==N kell (WS él vízszintes, EN él vízszintes).
        // SE+NW irány: S==E és N==W kell (SE él vízszintes, NW él vízszintes).
        private static bool IsRampAligned(TileShapeInfo shape, RoadEdge edges)
            => RoadPlacementRules.IsRampAligned(shape, edges);

        private bool TryRoadLock(Node node, Dictionary<int, int> planned, out int height) =>
            planned != null && planned.TryGetValue(node.Id, out height) || roadSurfaceW.TryGetValue(node.Id, out height);

        private bool TryGetFullLockedRoadSurface(Tile t, out int w, out int s, out int e, out int n,
            Dictionary<int, int> planned = null)
        {
            bool ok = TryRoadLock(t.W, planned, out w);
            ok &= TryRoadLock(t.S, planned, out s);
            ok &= TryRoadLock(t.E, planned, out e);
            ok &= TryRoadLock(t.N, planned, out n);
            return ok;
        }

        private bool RoadSurfaceLocksMatch(Tile t, int w, int s, int e, int n, Dictionary<int, int> planned)
        {
            bool Matches(Node node, int height) => !TryRoadLock(node, planned, out int locked) || locked == height;
            return Matches(t.W, w) && Matches(t.S, s) && Matches(t.E, e) && Matches(t.N, n);
        }

        private bool TryResolveFlatFoundationLevel(Tile t, int minimumLevel, int terrainW, int terrainS, int terrainE, int terrainN,
            Dictionary<int, int> planned, out int level)
        {
            level = minimumLevel;
            bool hasLockedLevel = false;
            int lockedLevel = 0;

            bool AddLock(Node node, int terrain)
            {
                if (!TryRoadLock(node, planned, out int lockedW)) return true;
                if (lockedW < terrain || lockedW < minimumLevel) return false;
                if (!hasLockedLevel)
                {
                    lockedLevel = lockedW;
                    hasLockedLevel = true;
                    return true;
                }
                return lockedLevel == lockedW;
            }

            if (!AddLock(t.W, terrainW)) return false;
            if (!AddLock(t.S, terrainS)) return false;
            if (!AddLock(t.E, terrainE)) return false;
            if (!AddLock(t.N, terrainN)) return false;

            if (hasLockedLevel) level = lockedLevel;
            return BankFits(t.W, terrainW, level) && BankFits(t.S, terrainS, level) && BankFits(t.E, terrainE, level) && BankFits(t.N, terrainN, level);
        }

        private bool BankFits(Node corner, int ground, int grade)
        {
            if (grade == ground) return true;
            if (grade != ground + 1) return false;
            // The bank shares this corner with its neighbours. Never tilt a finished building pad.
            foreach (var adjacent in data.GetTilesByNode(corner))
                if (IsBuildingTile(adjacent.Id)) return false;
            return true;
        }

        /// <summary>How many of <paramref name="ids"/> a planned surface lifts off the ground (each needs a foundation).</summary>
        internal int FoundationTiles(IEnumerable<int> ids, IReadOnlyDictionary<int, int> heights)
        {
            bool Raised(Node n) => heights.TryGetValue(n.Id, out int h) && h != n.W;
            return ids.Count(id => Raised(tiles[id].W) || Raised(tiles[id].S) || Raised(tiles[id].E) || Raised(tiles[id].N));
        }

        internal const float MinimumRepairDamage = .005f;
        internal static bool NeedsRepair(float condition, double minimumService) =>
            1 - condition >= MinimumRepairDamage || condition < minimumService;

        public RoadPaving GetRoadPaving(int tileId) => roads.GetPaving(tileId);
        /// <summary>Surface condition of a road tile: 1 = new, 0 = ruined.</summary>
        public float GetRoadCondition(int tileId) => roads.GetCondition(tileId);
        // Wear can cut off a parcel without changing the route geometry.
        internal ulong NetworkWearVersion { get; private set; }
        internal void SetRoadCondition(int tileId, float condition)
        {
            condition = Math.Clamp(condition, 0, 1);
            if (!roads.Has(tileId) || roads.GetCondition(tileId) == condition) return;
            roads.SetCondition(tileId, condition);
            NetworkWearVersion++;
        }
        internal float GetRuleMoisture(int tileId) => Math.Clamp(hydro.TileMoisture[tileId], 0, 1);
        public IEnumerable<int> RoadTiles => roads.Tiles;

        /// <summary>Wears the surface of a road tile by <paramref name="amount"/> (traffic).</summary>
        public void WearRoad(int tileId, float amount)
        {
            if (amount > 0) SetRoadCondition(tileId, roads.GetCondition(tileId) - amount);
        }

        public (int Tile, float Damage)[] RepairRoadTilePath(int start, int end, double minimumService = 0) =>
            RoadRepairs(start, end, minimumService, apply: true);

        public (int Tile, float Damage)[] PlanRoadRepair(int start, int end, double minimumService = 0) =>
            RoadRepairs(start, end, minimumService, apply: false);

        private (int Tile, float Damage)[] RoadRepairs(int start, int end, double minimumService, bool apply)
        {
            var result = new WorkResult<(int Tile, float Damage)[]>();
            SimulationWork.Complete(RepairRoadPathWork(start, end, result, minimumService, apply));
            return result.Value;
        }

        /// <summary>
        /// Builds the a → b road with the given surface. Road tiles already on the path that carry the other surface are
        /// resurfaced. Returns every tile newly built or resurfaced.
        /// </summary>
        public int[] BuildRoadTilePath(Tile a, Tile b, RoadPaving surface = RoadPaving.Asphalt) { var result = new WorkResult<int[]>(); SimulationWork.Complete(BuildRoadTilePathWork(a, b, surface, result)); return result.Value; }

        private IEnumerable<int> BuildRoadTilePathWork(Tile a, Tile b, RoadPaving surface, WorkResult<int[]> result, RoadBend bend = RoadBend.Natural)
        {
            List<int> changed = new();
            foreach (RoadPlanStep step in RoadPlanSteps(a, b, bend))
            {
                yield return 1;
                Tile tile = tiles[step.TileId];
                RoadEdge edges = step.Edges | GetNetworkEdges(step.TileId);
                RoadPlacement placement = AnalyzeRoadPlacement(tile, edges);
                if (!placement.IsValid) continue;
                // A lesser road that only joins or crosses a two-lane one leaves its junction as it is.
                bool resurfaced = !(GetRoadPaving(step.TileId).TwoLanes() && !surface.TwoLanes() && !HasRoadStep(step))
                    && roads.Resurface(step.TileId, surface);
                bool added = roads.Add(step.TileId, edges, surface);
                if (!resurfaced && !added) continue;
                yield return 1;
                changed.Add(step.TileId);
                var dirty = ChunkDirtyFlags.Roads;
                if (added)
                {
                    skidTrails.Remove(step.TileId);
                    CaptureRoadSurface(tile, placement);
                    dirty |= ChunkDirtyFlags.Foundations;
                }
                InvalidateSurface();
                chunkIndex.MarkTileAndNeighboursDirty(step.TileId, dirty);
            }
            if (changed.Count > 0) foreach (int unit in RebuildFlippedDiagonalTilesWork()) yield return unit;
            result.Value = changed.ToArray();
        }

        public int[] BuildRoadTilePath(int startTileId, int endTileId, RoadPaving surface = RoadPaving.Asphalt)
        {
            if (!IsValidTileId(startTileId) || !IsValidTileId(endTileId)) return Array.Empty<int>();
            return BuildRoadTilePath(tiles[startTileId], tiles[endTileId], surface);
        }

        public int[] RemoveRoadTilePath(Tile a, Tile b) { var result = new WorkResult<int[]>(); SimulationWork.Complete(RemoveRoadTilePathWork(a, b, result)); return result.Value; }

        private IEnumerable<int> RemoveRoadTilePathWork(Tile a, Tile b, WorkResult<int[]> result, RoadBend bend = RoadBend.Natural)
        {
            List<int> changed = new();
            foreach (RoadPlanStep step in RoadPlanSteps(a, b, bend))
            {
                yield return 1;
                if (!IsLaneTile(step.TileId) && roads.Remove(step.TileId, step.Edges))
                {
                    yield return 1;
                    changed.Add(step.TileId);
                    ReleaseRoadSurface(tiles[step.TileId]);
                    InvalidateSurface();
                    chunkIndex.MarkTileAndNeighboursDirty(step.TileId, ChunkDirtyFlags.Roads | ChunkDirtyFlags.Foundations);
                }
            }
            if (changed.Count > 0) foreach (int unit in RebuildFlippedDiagonalTilesWork()) yield return unit;
            result.Value = changed.ToArray();
        }

        /// <summary>Bulldozing: every road piece on the given tiles goes, whatever its direction. Neighbours end at the cut.</summary>
        internal IEnumerable<int> ClearRoadTilesWork(int[] ids, WorkResult<int[]> result)
        {
            var changed = new List<int>();
            foreach (int id in ids) {
                yield return 1;
                if (!IsValidTileId(id) || IsLaneTile(id) || !roads.Has(id) || !roads.Remove(id, roads.GetEdges(id))) continue;
                changed.Add(id);
                ReleaseRoadSurface(tiles[id]);
                InvalidateSurface();
                chunkIndex.MarkTileAndNeighboursDirty(id, ChunkDirtyFlags.Roads | ChunkDirtyFlags.Foundations);
            }
            if (changed.Count > 0) foreach (int unit in RebuildFlippedDiagonalTilesWork()) yield return unit;
            result.Value = changed.ToArray();
        }

        public int[] RemoveRoadTilePath(int startTileId, int endTileId)
        {
            if (!IsValidTileId(startTileId) || !IsValidTileId(endTileId)) return Array.Empty<int>();
            return RemoveRoadTilePath(tiles[startTileId], tiles[endTileId]);
        }

        internal IEnumerable<int> RebuildFlippedDiagonalTilesWork()
        {
            flippedDiagonalTiles.Clear();
            int tpc = nodeRows - 1;
            foreach (int id in SurfaceTiles())
            {
                yield return 1;
                RoadEdge e = SurfaceEdges(id);
                int u = id / tpc, v = id % tpc;
                if ((e & RoadEdge.NW) != 0 && (e & RoadEdge.WS) != 0) AddFlipTile(u - 1, v - 1);
                if ((e & RoadEdge.WS) != 0 && (e & RoadEdge.SE) != 0) AddFlipTile(u + 1, v - 1);
                if ((e & RoadEdge.SE) != 0 && (e & RoadEdge.EN) != 0) AddFlipTile(u + 1, v + 1);
                if ((e & RoadEdge.EN) != 0 && (e & RoadEdge.NW) != 0) AddFlipTile(u - 1, v + 1);
            }
            foreach (int id in flippedDiagonalTiles) { RoadDiagonalPrepared?.Invoke(id); yield return 1; }
            RoadDiagonalsChanged?.Invoke();

            IEnumerable<int> SurfaceTiles()
            {
                foreach (int id in roads.Tiles) yield return id;
                foreach (int id in railEdges.Keys) yield return id;
            }
        }

        internal IEnumerable<int> RoadPathWork(int start, int end, bool remove, RoadPaving surface, WorkResult<int[]> result, RoadBend bend = RoadBend.Natural)
        {
            result.Value = Array.Empty<int>();
            if (!IsValidTileId(start) || !IsValidTileId(end)) yield break;
            var work = remove ? RemoveRoadTilePathWork(tiles[start], tiles[end], result, bend) : BuildRoadTilePathWork(tiles[start], tiles[end], surface, result, bend);
            foreach (int unit in work) yield return unit;
        }

        internal IEnumerable<int> RoadStrokeTilesWork(int start, int end, WorkResult<int[]> result, RoadBend bend = RoadBend.Natural)
        {
            result.Value = Array.Empty<int>();
            if (!IsValidTileId(start) || !IsValidTileId(end)) yield break;
            var ids = new List<int>();
            foreach (var step in RoadPlanSteps(tiles[start], tiles[end], bend)) { ids.Add(step.TileId); yield return 1; }
            result.Value = ids.ToArray();
        }

        internal IEnumerable<int> RepairRoadPathWork(int start, int end, WorkResult<(int Tile, float Damage)[]> result, double minimumService, bool apply = true)
        {
            result.Value = Array.Empty<(int, float)>();
            if (!IsValidTileId(start) || !IsValidTileId(end)) yield break;
            var repaired = new List<(int, float)>();
            foreach (var step in RoadPlanSteps(tiles[start], tiles[end]))
            {
                yield return 1;
                if (!roads.Has(step.TileId)) continue;
                float condition = roads.GetCondition(step.TileId);
                if (!NeedsRepair(condition, minimumService)) continue;
                float damage = 1 - condition;
                if (apply) SetRoadCondition(step.TileId, 1);
                repaired.Add((step.TileId, damage));
            }
            result.Value = repaired.ToArray();
        }

        private void AddFlipTile(int iu, int iv)
        {
            if (!CheckTile(iu, iv)) return;
            Tile inner = GetTile(iu, iv);
            if (HasTransportSurface(inner.Id)) return;
            flippedDiagonalTiles.Add(inner.Id);
        }

        // Az út-csempe 4 sarkának aktuális magasságát befagyasztjuk vezetőfelületnek
        // (csak ha még nincs rögzítve, hogy a meglévő szomszéd-úttal folytonos maradjon).
        private void CaptureRoadSurface(Tile t, RoadPlacement placement)
        {
            // MINDEN út-csempe befagy: az út szintje soha nem változik. A terep alatta/
            // körülötte szabadon alakítható; a különbséget a földmű tölti ki (lejjebb →
            // töltés, feljebb → bevágás).
            if (!placement.IsValid) return;
            CaptureRoadSurfaceNode(t.W, placement.W);
            CaptureRoadSurfaceNode(t.S, placement.S);
            CaptureRoadSurfaceNode(t.E, placement.E);
            CaptureRoadSurfaceNode(t.N, placement.N);
        }

        private void CaptureRoadSurfaceNode(Node n, int w)
        {
            if (!roadSurfaceW.ContainsKey(n.Id)) roadSurfaceW[n.Id] = w;
        }

        // Bontáskor a sarok felület-magasságát elengedjük, ha már egyetlen szomszédos
        // csempe sem út (különben a maradék út folytonosságát megőrizzük).
        private void ReleaseRoadSurface(Tile t)
        {
            Tile[] nodeTiles = new Tile[4];
            ReleaseRoadSurfaceNode(t.W, nodeTiles);
            ReleaseRoadSurfaceNode(t.S, nodeTiles);
            ReleaseRoadSurfaceNode(t.E, nodeTiles);
            ReleaseRoadSurfaceNode(t.N, nodeTiles);
        }

        private void ReleaseRoadSurfaceNode(Node node, Tile[] nodeTiles)
        {
            bool stillRoad = false;
            int nodeTileCount = data.GetTilesByNode(node, nodeTiles);
            for (int i = 0; i < nodeTileCount; i++)
            {
                if (!HasTransportSurface(nodeTiles[i].Id)) continue;
                stillRoad = true;
                break;
            }

            if (!stillRoad) roadSurfaceW.Remove(node.Id);
        }

        // Az út vezetőfelületének z-je egy sarokban: a befagyasztott magasság, ha van,
        // különben a jelenlegi terep (még szerkesztetlen út, vagy nem-út sarok).
        internal int RoadSurfaceZ(Node n) =>
            (roadSurfaceW.TryGetValue(n.Id, out int w) ? w : n.W) * tileSizeM;

        /// <summary>The corner's height in the rounded relief: a road lies on the land there. Only a railway, or a road
        /// that has to stay above water, keeps the graded level.</summary>
        internal int LandSurfaceZ(Node n)
        {
            if (!roadSurfaceW.TryGetValue(n.Id, out int w) || w == n.W) return n.zPos;
            for (int u = n.U - 1; u <= n.U; u++)
                for (int v = n.V - 1; v <= n.V; v++)
                    if (CheckTile(u, v) && GetTile(u, v) is var tile && HasTransportSurface(tile.Id) &&
                        (IsRail(tile.Id) || !IsDryForestFloor(tile.Id))) return w * tileSizeM;
            return n.zPos;
        }

        // The deck and every adjoining bank use one height per node. The original ground
        // stays intact, so removing the last surface releases the entire slope.
        internal bool HasEarthwork(Tile t) => roadSurfaceW.Count > 0 &&
            (RoadSurfaceZ(t.W) != t.W.zPos || RoadSurfaceZ(t.S) != t.S.zPos ||
             RoadSurfaceZ(t.E) != t.E.zPos || RoadSurfaceZ(t.N) != t.N.zPos);

        internal Vector3 RoadCorner(Node n) => new Vector3(n.xPos, n.yPos, RoadSurfaceZ(n));

        // Csempe-útvonal bejárása a rácson (egyenes lépcsős út a → b között).
        internal readonly record struct RoadPlanStep(int TileId, RoadEdge Edges);

        internal List<RoadPlanStep> BuildRoadPlan(Tile a, Tile b, bool remove = false, RoadBend bend = RoadBend.Natural)
        {
            if (!remove) return new(RoadPlanSteps(a, b, bend));
            List<RoadPlanStep> affected = new();
            foreach (var step in RoadPlanSteps(a, b, bend)) {
                var edges = step.Edges & roads.GetEdges(step.TileId);
                if (edges != RoadEdge.None) affected.Add(new(step.TileId, edges));
            }
            return affected;
        }

        // A foundation fixes shared corner heights for the next tile and later crossing strokes.
        // Replay those constraints in construction order without writing to the live map.
        internal bool CanBuildRoadSequence(IEnumerable<RoadPlanStep> steps) => FirstInvalidRoadTile(steps) < 0;
        internal int FirstInvalidRoadTile(IEnumerable<RoadPlanStep> steps) => PlanSurfaces(steps);

        internal int FirstInvalidRailTile(IReadOnlyList<int> path, Dictionary<int, int> preview = null) =>
            PlanSurfaces(RailSteps(path), rail: true, heights: preview);

        private IEnumerable<RoadPlanStep> RailSteps(IReadOnlyList<int> path)
        {
            int size = nodeRows - 1;
            RoadEdge entry = RoadEdge.None;
            for (int i = 0; i < path.Count; i++) {
                int id = path[i];
                RoadEdge exit = i + 1 == path.Count ? RoadEdge.None :
                    EdgeToNeighbor(id / size, id % size, path[i+1] / size, path[i+1] % size);
                yield return new(id, entry | exit);
                entry = Opposite(exit);
            }
        }

        private int PlanSurfaces(IEnumerable<RoadPlanStep> steps, bool rail = false, bool apply = false,
            Dictionary<int, int> heights = null)
        {
            heights ??= new();
            var edges = new Dictionary<int, RoadEdge>();
            foreach (var step in steps) {
                var tile = tiles[step.TileId];
                var earlier = edges.GetValueOrDefault(tile.Id);
                var surface = rail && HasRailBed(tile.Id)
                    ? ValidateLockedRoadPlacement(step.Edges, tile.W.W, tile.S.W, tile.E.W, tile.N.W,
                        roadSurfaceW[tile.W.Id], roadSurfaceW[tile.S.Id], roadSurfaceW[tile.E.Id], roadSurfaceW[tile.N.Id])
                    : AnalyzeRoadPlacement(tile, step.Edges, n => n.W, heights, earlier, rail);
                if (!surface.IsValid) return tile.Id;
                edges[tile.Id] = earlier | step.Edges;
                heights[tile.W.Id] = surface.W;
                heights[tile.S.Id] = surface.S;
                heights[tile.E.Id] = surface.E;
                heights[tile.N.Id] = surface.N;
            }
            if (apply) {
                foreach (var (node, height) in heights) roadSurfaceW.TryAdd(node, height);
                foreach (var (id, added) in edges) {
                    // Lines share the trunk: a branch adds its side of the switch to the edges already there.
                    var value = railEdges.GetValueOrDefault(id) | added;
                    if (railEdges.GetValueOrDefault(id) == value) continue;
                    railEdges[id] = value;
                    chunkIndex.MarkTileAndNeighboursDirty(id, ChunkDirtyFlags.Roads | ChunkDirtyFlags.Foundations);
                }
            }
            return -1;
        }

        internal void BuildRailBed(int[] path)
        {
            if (PlanSurfaces(RailSteps(path), rail: true, apply: true) >= 0)
                throw new InvalidOperationException("Invalid rail foundation");
            InvalidateSurface();
        }

        /// <summary>Leaves only the given track; the ground under the rest is released.</summary>
        internal IEnumerable<int> ReplaceRailsWork(IReadOnlyList<int[]> paths)
        {
            var before = new Dictionary<int, RoadEdge>(railEdges);
            railEdges.Clear();
            foreach (var path in paths)
                foreach (var step in RailSteps(path)) {
                    // An old line without a bed of its own stays so.
                    railEdges[step.TileId] = before[step.TileId] == RoadEdge.None ? RoadEdge.None : railEdges.GetValueOrDefault(step.TileId) | step.Edges;
                    yield return 1;
                }
            foreach (var (id, edges) in before) {
                if (railEdges.TryGetValue(id, out var left) && left == edges) continue;
                if (!railEdges.ContainsKey(id)) ReleaseRoadSurface(tiles[id]);
                chunkIndex.MarkTileAndNeighboursDirty(id, ChunkDirtyFlags.Roads | ChunkDirtyFlags.Foundations);
                yield return 1;
            }
            InvalidateSurface();
            foreach (int unit in RebuildFlippedDiagonalTilesWork()) yield return unit;
        }

        internal void RestoreRailBed(int[] path)
        {
            // Old lines predate foundation locks. Keep even a legacy route that cannot be graded.
            if (Array.TrueForAll(path, id => TryGetFullLockedRoadSurface(tiles[id], out _, out _, out _, out _))) {
                foreach (var step in RailSteps(path)) railEdges[step.TileId] = railEdges.GetValueOrDefault(step.TileId) | step.Edges;
            }
            else if (PlanSurfaces(RailSteps(path), rail: true, apply: true) >= 0) {
                foreach (int id in path) railEdges.TryAdd(id, RoadEdge.None);
            }
        }

        internal bool CanBuildRoadStep(RoadPlanStep step) => AnalyzeRoadPlacement(tiles[step.TileId], step.Edges).IsValid;
        internal bool ChangesRoad(RoadPlanStep step, RoadPaving surface) =>
            !HasRoadStep(step) || GetRoadPaving(step.TileId) != surface;
        internal bool HasRoadStep(RoadPlanStep step) => (roads.GetEdges(step.TileId) & step.Edges) == step.Edges;

        /// <summary>The bend a stroke takes when the cursor first leaves <paramref name="start"/> for <paramref name="next"/>.</summary>
        public RoadBend BendToward(int start, int next)
        {
            if (!IsValidTileId(start) || !IsValidTileId(next) || start == next) return RoadBend.Natural;
            int tpc = nodeRows - 1;
            bool alongU = next / tpc != start / tpc, alongV = next % tpc != start % tpc;
            return alongU && !alongV ? RoadBend.UFirst : alongV && !alongU ? RoadBend.VFirst : RoadBend.Natural;
        }

        /// <summary>The explicit bend a Natural stroke between the two tiles takes, so a flip knows which way it turns.</summary>
        public RoadBend ResolveBend(int start, int end, RoadBend bend)
        {
            if (bend != RoadBend.Natural || !IsValidTileId(start) || !IsValidTileId(end)) return bend;
            int tpc = nodeRows - 1;
            return Math.Abs(end / tpc - start / tpc) >= Math.Abs(end % tpc - start % tpc) ? RoadBend.UFirst : RoadBend.VFirst;
        }

        /// <summary>True when the stroke turns at all, so a bend choice would change it.</summary>
        public bool StrokeBends(int start, int end)
        {
            if (!IsValidTileId(start) || !IsValidTileId(end)) return false;
            int tpc = nodeRows - 1;
            return end / tpc != start / tpc && end % tpc != start % tpc;
        }

        internal IEnumerable<RoadPlanStep> RoadPlanSteps(Tile a, Tile b, RoadBend bend = RoadBend.Natural)
        {
            if (a == null || b == null) yield break;
            int tpc = nodeRows - 1;
            int startU = a.Id / tpc, startV = a.Id % tpc;
            int endU = b.Id / tpc, endV = b.Id % tpc;
            int du = endU - startU;
            int dv = endV - startV;

            if (du == 0 && dv == 0)
            {
                RoadEdge existing = roads.GetEdges(a.Id);
                if (existing == RoadEdge.None) {
                    var neighbours = new int[4];
                    int count = GetTileNeighbours(a.Id, neighbours);
                    for (int i = 0; i < count; i++) {
                        int tile = neighbours[i];
                        var direction = EdgeToNeighbor(startU, startV, tile / tpc, tile % tpc);
                        if ((roads.GetEdges(tile) & Opposite(direction)) != 0) existing |= direction;
                    }
                }
                yield return new RoadPlanStep(a.Id, existing != RoadEdge.None ? existing : RoadEdge.WS | RoadEdge.EN);
                yield break;
            }

            // L-alakú útvonal: előbb a domináns tengely mentén a törésig, majd a másik
            // tengely mentén a célig. A töréscsempe így 2 szomszédos élt kap → ív-kanyar.
            bool uFirst = bend == RoadBend.Natural ? Math.Abs(du) >= Math.Abs(dv) : bend == RoadBend.UFirst;

            int u = startU, v = startV;
            RoadEdge previousEntry = RoadEdge.None;
            while (true)
            {
                int nextU = u;
                int nextV = v;
                if (uFirst)
                {
                    if (u != endU) nextU += Math.Sign(endU - u);
                    else if (v != endV) nextV += Math.Sign(endV - v);
                }
                else
                {
                    if (v != endV) nextV += Math.Sign(endV - v);
                    else if (u != endU) nextU += Math.Sign(endU - u);
                }

                // A csempe élei = ahonnan jöttünk | ahová tovább lépünk. A végpontokon
                // nincs fantom-egyenes: 1 él = zsákutca-csonk. Így amikor egy másik húzás
                // ráfut, a tényleges élek összegződnek (2 szomszédos = ív, 3 = T, 4 = +).
                RoadEdge exit = nextU != u || nextV != v ? EdgeToNeighbor(u, v, nextU, nextV) : RoadEdge.None;
                RoadEdge edges = previousEntry | exit;
                if (edges != RoadEdge.None)
                    yield return new RoadPlanStep(GetTile(u, v).Id, edges);

                if (u == endU && v == endV) break;

                previousEntry = Opposite(exit);
                u = nextU;
                v = nextV;
            }

            yield break;
        }

        private static RoadEdge Opposite(RoadEdge edge) => edge switch
        {
            RoadEdge.WS => RoadEdge.EN,
            RoadEdge.SE => RoadEdge.NW,
            RoadEdge.EN => RoadEdge.WS,
            RoadEdge.NW => RoadEdge.SE,
            _ => RoadEdge.None
        };

        private static RoadEdge EdgeToNeighbor(int u, int v, int neighborU, int neighborV)
        {
            if (neighborU == u + 1 && neighborV == v) return RoadEdge.SE;
            if (neighborU == u - 1 && neighborV == v) return RoadEdge.NW;
            if (neighborU == u && neighborV == v + 1) return RoadEdge.EN;
            if (neighborU == u && neighborV == v - 1) return RoadEdge.WS;
            return RoadEdge.None;
        }

        internal static int CountEdges(RoadEdge edges) => System.Numerics.BitOperations.PopCount((uint)edges & 15);
    }
}
