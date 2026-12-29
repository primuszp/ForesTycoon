using System;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        internal float RoadLaneWidth => 2 * WorldScale.LaneWidth;
        internal static float SurfaceWidth(RoadPaving paving) => TerrainMap.SurfaceWidth(paving);
        internal static float CrownWidth(RoadPaving paving) => TerrainMap.CrownWidth(paving);
        private float WidthFactor(float width) => Math.Min(1, width / Math.Min(tileSizeH, tileSizeV));
        private float SurfaceWidthFactor(int tileId) => WidthFactor(map.PavedWidth(tileId));
        private float ShoulderWidthFactor(int tileId) => WidthFactor(map.RoadWidth(tileId));

        private readonly System.Collections.Generic.HashSet<int> ungraded = new(), unpaved = new();

        // The build command owns routing and costs. Only the new surface follows the two machines.
        internal void PrepareRoadWorks(Effects.WorldEffectSystem effects, float alpha)
        {
            ungraded.Clear(); unpaved.Clear();
            if (effects.Count == 0) return;
            foreach (var effect in effects.Active) {
                if (effect.Road is not { } road) continue;
                var (dozer, truck) = road.Positions(effect.Timeline.SampleProgress(alpha));
                foreach (int i in road.Fresh) {
                    int id = road.Tiles[i];
                    if (i <= truck || !map.IsRoadTile(id) || map.IsRail(id) || map.HasMobileObject(id)) continue;
                    unpaved.Add(id);
                    if (i > dozer) ungraded.Add(id);
                }
            }
        }

        internal bool IsGraded(int id) => !ungraded.Contains(id);
        internal bool IsPaved(int id) => !unpaved.Contains(id);

        private readonly System.Collections.Generic.List<Tile> roadsInView = new();

        // VisibleNetwork works in whole chunks. Refine once per frame for the
        // shoulder, pavement, ruts and markings, including aprons on adjoining trails.
        private bool RoadTileVisible(Tile tile)
        {
            map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
            var min = Vector3.ComponentMin(Vector3.ComponentMin(w, s), Vector3.ComponentMin(e, n));
            var max = Vector3.ComponentMax(Vector3.ComponentMax(w, s), Vector3.ComponentMax(e, n));
            return RenderDevice.Visibility.SphereVisible((min + max) * .5f,
                (max - min).Length * .5f + Math.Max(tileSizeH, tileSizeV));
        }

        internal void DrawRoads()
        {
            if (roads.Count == 0 && previewTiles.Count == 0) return;
            if (previewSkidTrail) {
                if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.Plain;
                DrawSkidTrailPreview(); if (roads.Count == 0) return;
            }

            if (roads.Count > 0)
            {
                roadsInView.Clear();
                foreach (var tile in VisibleNetwork.Roads)
                    if (RoadTileVisible(tile)) roadsInView.Add(tile);

                if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.RoadShoulder;
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                {
                    foreach (Tile tile in roadsInView)
                    {
                        if (!IsGraded(tile.Id)) continue;
                        RoadSurface(tile, map.GetVisibleArms(tile.Id), ShoulderWidthFactor(tile.Id),
                            IsPaved(tile.Id) ? ShoulderColor(roads.GetPaving(tile.Id)) : RoadShoulder, RoadEnds(tile.Id, true));
                    }
                });

                // A continuous border follows bends and junctions without tile seams.
                // The same kerb and outline run round the yards (EstateYards).
                foreach (float edge in new[] { EstateYards.Outline, EstateYards.Kerb })
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                        foreach (Tile tile in roadsInView) {
                            if (!IsPaved(tile.Id)) continue;
                            var colour = edge == EstateYards.Outline ? EstateYards.OutlineColor : EstateYards.KerbColor(roads.GetPaving(tile.Id));
                            float width = SurfaceWidthFactor(tile.Id) + 2 * edge;
                            RoadSurface(tile, map.GetVisibleArms(tile.Id), width, colour,
                                RoadEnds(tile.Id, false) + new Vector4(2 * edge * Math.Min(tileSizeH, tileSizeV)));
                        }
                    });

                foreach (RoadPaving paving in Enum.GetValues<RoadPaving>())
                {
                    if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = PavingKind(paving);
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                    {
                        foreach (Tile tile in roadsInView)
                        {
                            if (roads.GetPaving(tile.Id) != paving || unpaved.Contains(tile.Id)) continue;
                            RoadSurface(tile, map.GetVisibleArms(tile.Id), SurfaceWidthFactor(tile.Id), RoadColor(tile.Id), RoadEnds(tile.Id, false));
                        }
                    });
                }

                // Potholes and ruts on worn tiles: darker patches that grow with the damage.
                if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.Track;
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                {
                    foreach (Tile tile in roadsInView)
                    {
                        float damage = 1 - roads.GetCondition(tile.Id);
                        if (damage > 0.2f) DrawRoadPotholes(tile, damage, roads.GetPaving(tile.Id).Surface());
                    }
                });
            }

            if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.Plain;

            if (roads.Count > 0) DrawPavingDetails();

            if (previewSkidTrail) { }
            else if (previewTiles.Count > 0 && previewRepair)
            {
                using (RenderDevice.CreateStateScope().AlphaBlend())
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                    {
                        foreach (TerrainMap.RoadPlanStep step in previewTiles)
                        {
                            if (!roads.Has(step.TileId)) continue;
                            bool worn = roads.GetCondition(step.TileId) < 0.995f;
                            RoadSurface(tiles[step.TileId], roads.GetEdges(step.TileId), ShoulderWidthFactor(step.TileId),
                                worn ? Color.FromArgb(120, 255, 196, 64) : Color.FromArgb(50, 255, 255, 255));
                        }
                    });
            }
            else if (previewTiles.Count > 0)
            {
                // The shared selection palette: moss builds, sand needs earthwork, clay removes or cannot be built.
                // A new road shows as a ghost of its own surface, as city builders do: moss alone vanishes on grass.
                Color okFill = previewSurface is { } surface && !previewRemove
                    ? Color.FromArgb(190, RoadBaseColor(surface))
                    : SelectionStyle.Fill(SelectionStyle.Moss, 70);
                Color okLine = SelectionStyle.Line(SelectionStyle.Moss);
                Color foundationFill = SelectionStyle.Fill(SelectionStyle.Sand, previewSurface == null ? 80 : 150), foundationLine = SelectionStyle.Line(SelectionStyle.Sand);
                Color badFill = SelectionStyle.Fill(SelectionStyle.Clay, previewSurface == null ? 85 : 150), badLine = SelectionStyle.Line(SelectionStyle.Clay);

                using (RenderDevice.CreateStateScope().AlphaBlend())
                {
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                    {
                        foreach (TerrainMap.RoadPlanStep step in previewTiles)
                        {
                            RoadPlacement placement = map.AnalyzeRoadPlacement(tiles[step.TileId], step.Edges);
                            bool bad = previewRemove || !placement.IsValid;
                            bool foundation = !bad && placement.Kind == RoadPlacementKind.FoundationSurface;
                            RoadEdge shown = previewRemove ? step.Edges : step.Edges | roads.GetEdges(step.TileId);
                            if (passingPreview is { Problem: null } passing) {
                                int id = step.TileId;
                                float wide = TerrainMap.SurfaceWidth(RoadPaving.Asphalt), narrow = TerrainMap.SurfaceWidth(roads.GetPaving(id));
                                bool taper = id == passing.From || id == passing.To;
                                Vector4 ends = new(taper ? narrow : wide);
                                if (taper && id == passing.From) ends[passing.Step == 1 ? 2 : 1] = wide;
                                if (taper && id == passing.To) ends[passing.Step == 1 ? 0 : 3] = wide;
                                RoadSurface(tiles[id], map.GetVisibleArms(id), WidthFactor(taper ? (narrow + wide) / 2 : wide), bad ? badFill : okFill, ends);
                            }
                            else if (bad) RoadSurface(tiles[step.TileId], shown, PreviewWidth(step.TileId), badFill);
                            else RoadSurface(tiles[step.TileId], shown, PreviewWidth(step.TileId), foundation ? foundationFill : okFill, placement);
                        }
                    });

                    using (RenderDevice.CreateStateScope().StrokeWidthPoints(DioramaScale.ToolOutlinePoints))
                    {
                        DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () =>
                        {
                            foreach (var step in previewTiles)
                            {
                                Tile tile = tiles[step.TileId];
                                var placement = map.AnalyzeRoadPlacement(tile, step.Edges);
                                bool bad = previewRemove || !placement.IsValid;
                                bool foundation = placement.Kind == RoadPlacementKind.FoundationSurface;
                                DynamicPrimitiveBatch.Color4(bad ? badLine : foundation ? foundationLine : okLine);
                                EmitTileOutline(tile);
                            }
                        });
                    }
                }
            }
        }
        private static readonly Color MacadamColor = Color.FromArgb(186, 171, 140);
        private readonly float[] potholeRadii = new float[7];

        internal static Color RoadBaseColor(RoadPaving paving) =>
            paving.Surface() == RoadPaving.Asphalt ? RoadSurfaceColor : paving == RoadPaving.Dirt ? DirtSurface : MacadamColor;

        private float PreviewWidth(int tile) =>
            WidthFactor(SurfaceWidth(!previewRemove && previewSurface is { } planned ? planned : roads.GetPaving(tile)));

        /// <summary>Crushed stone beside a main road, trodden gravel and earth beside a second class one.</summary>
        private static Color ShoulderColor(RoadPaving paving) => paving switch {
            RoadPaving.Macadam => Color.FromArgb(158, 148, 108), RoadPaving.Dirt => Color.FromArgb(140, 126, 76),
            _ => Color.FromArgb(172, 160, 130) };

        /// <summary>Asphalt is grey, macadam a light gravel; both fade toward dusty earth as they wear.</summary>
        private Color RoadColor(int tileId)
        {
            Color baseColor = RoadBaseColor(roads.GetPaving(tileId));
            float damage = 1 - roads.GetCondition(tileId);
            if (damage <= 0) return baseColor;
            Color worn = roads.GetPaving(tileId).Surface() == RoadPaving.Asphalt ? Color.FromArgb(132, 128, 118) : Color.FromArgb(128, 108, 82);
            float t = Math.Clamp(damage, 0, 1) * 0.85f;
            return Color.FromArgb((int)(baseColor.R + (worn.R - baseColor.R) * t), (int)(baseColor.G + (worn.G - baseColor.G) * t),
                (int)(baseColor.B + (worn.B - baseColor.B) * t));
        }

        /// <summary>
        /// Wear on the lane, deterministic per tile and growing with the damage. Unbound roads (macadam, dirt) first rut
        /// along the wheel paths, then pothole; asphalt cracks first (longitudinal and crazing), then breaks into potholes.
        /// </summary>
        private void DrawRoadPotholes(Tile t, float damage, RoadPaving surface)
        {
            map.GetSurfaceCorners(t, out Vector3 W, out Vector3 S, out Vector3 E, out Vector3 N);
            Draped(t, W, S, E, N, () => FlatRoadPotholes(t, damage, surface, W, S, E, N));
        }

        private void FlatRoadPotholes(Tile t, float damage, RoadPaving surface, Vector3 W, Vector3 S, Vector3 E, Vector3 N)
        {
            var edges = map.GetVisibleArms(t.Id);
            float wear = Math.Clamp((damage - 0.2f) / 0.8f, 0, 1);
            uint seed = (uint)t.Id * 2654435761u;
            float Next() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / 16777216f; }
            Vector3 lift = new(0, 0, 0.012f);
            // Earth-road ruts belong to its surface detail (TrafficRuts): here an earth road only potholes.
            if (surface == RoadPaving.Macadam)
            {
                // Rutting: a darker, slightly wider pair of wheel tracks pressed into the gravel or earth.
                Color rut = Color.FromArgb(138, 124, 100);
                DrawRuts(edges, Color.FromArgb(rut.A, rut), .025f + .025f * wear, ForestMachineRenderer.MetreScale * 2.2f, W, S, E, N);
            }
            else if (surface == RoadPaving.Asphalt)
            {
                // Cracks: short jittered polylines, mostly along the lane, crazing in the wheel paths when badly worn.
                DynamicPrimitiveBatch.Color4(Color.FromArgb(62, 62, 64));
                int cracks = 2 + (int)(wear * 7);
                for (int c = 0; c < cracks; c++)
                {
                    float u = 0.38f + 0.24f * Next(), v = 0.38f + 0.24f * Next();
                    float angle = Next() * MathF.Tau;
                    for (int k = 0; k < 4; k++)
                    {
                        angle += (Next() - 0.5f) * 1.4f;
                        float step = 0.035f + 0.03f * Next();
                        float nu = u + MathF.Cos(angle) * step, nv = v + MathF.Sin(angle) * step;
                        nu = Math.Clamp(nu, 0.32f, 0.68f); nv = Math.Clamp(nv, 0.32f, 0.68f);
                        float pu = -(nv - v), pv = nu - u, len = MathF.Max(1e-4f, MathF.Sqrt(pu * pu + pv * pv));
                        float half = 0.0035f + 0.003f * wear;
                        pu *= half / len; pv *= half / len;
                        DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u + pu, v + pv) + lift);
                        DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u - pu, v - pv) + lift);
                        DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, nu - pu, nv - pv) + lift);
                        DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, nu + pu, nv + pv) + lift);
                        u = nu; v = nv;
                    }
                }
            }
            // Potholes once the surface has failed: irregular, with a lighter broken rim and a dark, damp floor.
            if (damage < 0.4f) return;
            int count = (int)MathF.Ceiling((damage - 0.4f) * 8);
            Color rim = surface == RoadPaving.Asphalt ? Color.FromArgb(150, 146, 136) : Color.FromArgb(150, 130, 98);
            Color hole = surface == RoadPaving.Asphalt ? Color.FromArgb(58, 56, 54) : Color.FromArgb(84, 66, 46);
            for (int i = 0; i < count; i++)
            {
                float span = .65f * SurfaceWidthFactor(t.Id);
                float u = .5f + span * (Next() - .5f), v = .5f + span * (Next() - .5f);
                float size = span * (0.05f + 0.06f * damage) * (0.7f + 0.6f * Next());
                float[] radius = potholeRadii;
                for (int k = 0; k < radius.Length; k++) radius[k] = 0.7f + 0.5f * Next();
                Pothole(rim, 1.35f, lift * 0.8f);
                Pothole(hole, 1f, lift);
                void Pothole(Color colour, float scale, Vector3 z)
                {
                    DynamicPrimitiveBatch.Color4(colour);
                    Vector3 centre = TileUV(W, S, E, N, u, v) + z;
                    for (int k = 0; k < radius.Length; k++)
                    {
                        float a0 = k * MathF.Tau / radius.Length, a1 = (k + 1) * MathF.Tau / radius.Length;
                        float r0 = radius[k] * size * scale, r1 = radius[(k + 1) % radius.Length] * size * scale;
                        Vector3 p0 = TileUV(W, S, E, N, u + MathF.Cos(a0) * r0, v + MathF.Sin(a0) * r0) + z;
                        Vector3 p1 = TileUV(W, S, E, N, u + MathF.Cos(a1) * r1, v + MathF.Sin(a1) * r1) + z;
                        DynamicPrimitiveBatch.Vertex3(centre); DynamicPrimitiveBatch.Vertex3(p0);
                        DynamicPrimitiveBatch.Vertex3(p1); DynamicPrimitiveBatch.Vertex3(p1);
                    }
                }
            }
        }

        internal void RoadSurface(Tile t, RoadEdge edges, float widthFactor, Color color, Vector4 ends = default)
        {
            // A befagyasztott vezetőfelület magasságán renderelünk (foundation), nem a
            // jelenlegi terepen; a nyitott földmű-éleken a lábnyom a rézsű felső éléig
            // húzódik be → az út a lapos platform-tetőn ül, túllógás/rés nélkül.
            map.GetSurfaceCorners(t, out Vector3 W, out Vector3 S, out Vector3 E, out Vector3 N);
            RoadSurface(t, edges, widthFactor, color, W, S, E, N, ends);
        }

        private void RoadSurface(Tile t, RoadEdge edges, float widthFactor, Color color, RoadPlacement placement)
        {
            Vector3 W = new Vector3(t.W.xPos, t.W.yPos, placement.W * tileSizeM);
            Vector3 S = new Vector3(t.S.xPos, t.S.yPos, placement.S * tileSizeM);
            Vector3 E = new Vector3(t.E.xPos, t.E.yPos, placement.E * tileSizeM);
            Vector3 N = new Vector3(t.N.xPos, t.N.yPos, placement.N * tileSizeM);
            RoadSurface(t, edges, widthFactor, color, W, S, E, N);
        }

        private void RoadSurface(Tile t, RoadEdge edges, float widthFactor, Color color, Vector3 W, Vector3 S, Vector3 E, Vector3 N, Vector4 ends = default) =>
            Draped(t, W, S, E, N, () => FlatRoadSurface(edges, widthFactor, color, W, S, E, N, ends), surface: true);

        private void FlatRoadSurface(RoadEdge edges, float widthFactor, Color color, Vector3 W, Vector3 S, Vector3 E, Vector3 N, Vector4 ends)
        {
            Vector3 C = (W + S + E + N) * 0.25f;
            float width = Math.Min(tileSizeH, tileSizeV) * widthFactor;
            int n = TerrainMap.CountEdges(edges);

            DynamicPrimitiveBatch.Color4(color);

            // Kanyar (2 szomszédos él): negyedív a KÖZÖS sarok körül. Az ív az élek
            // közepénél merőlegesen lép ki → érintőfolytonosan illeszkedik a szomszéd
            // egyenes úthoz (mint az OpenTTD kerek kanyar-tile).
            if (n == 2 && TryCornerArc(edges, out float startDeg))
            {
                float side = DistXY(W, S);
                float hwuv = (width * 0.5f) / side;
                int first = (int)(startDeg / 90);
                RoadArcBand(W, S, E, N, startDeg, .5f - hwuv, .5f + hwuv,
                    Flare(ends[first]), Flare(ends[(first + 3) % 4]));
                float Flare(float end) => end == 0 ? 0 : (end - width) / (2 * side);
                return;
            }

            // Egyenes / zsákutca / T / +: ágak minden bekötött él felé, mindegyik a
            // csempe-középponttól az él KÖZEPÉIG → a szomszéd út karjával pontosan
            // illeszkedik (nincs hézag). Két szemközti ág egy teljes átmenő sávot ad,
            // így T-nél (3 él) és +-nál (4 él) is tömör, hézagmentes a csomópont; a
            // nyitott él fűként/padkaként marad → ez adja a T/+ formát.
            void Arm(Vector3 a, Vector3 b, float end)
            {
                // A cross slope must meet the bend at the same Z on both sides of the crown.
                RoadArm(C, (a + b) * .5f, width, end, (b.Z - a.Z) / DistXY(a, b));
            }
            if ((edges & RoadEdge.WS) != 0) Arm(W, S, ends.X);
            if ((edges & RoadEdge.SE) != 0) Arm(S, E, ends.Y);
            if ((edges & RoadEdge.EN) != 0) Arm(E, N, ends.Z);
            if ((edges & RoadEdge.NW) != 0) Arm(N, W, ends.W);
            if (n == 1) {
                // A dead end is rounded off beyond the middle of its last tile.
                var (a, b) = (edges & RoadEdge.WS) != 0 ? (W, S) : (edges & RoadEdge.SE) != 0 ? (S, E) : (edges & RoadEdge.EN) != 0 ? (E, N) : (N, W);
                var arm = (a + b) * .5f;
                var back = (C - arm) * (width * .5f / DistXY(C, arm));
                var across = new Vector3(-back.Y, back.X, (a.Z - b.Z) / DistXY(a, b) * width * .5f);
                for (int i = 0; i < 16; i++) {
                    var (s0, c0) = MathF.SinCos(i * MathF.PI / 16); var (s1, c1) = MathF.SinCos((i + 1) * MathF.PI / 16);
                    DynamicPrimitiveBatch.Vertex3(C); DynamicPrimitiveBatch.Vertex3(C + across * c0 + back * s0);
                    DynamicPrimitiveBatch.Vertex3(C + across * c1 + back * s1); DynamicPrimitiveBatch.Vertex3(C);
                }
            }
            if (n < 3) return;

            // At a junction each side of the fillet meets its own road mouth tangentially.
            float sideLength = DistXY(W, S);
            void Fillet(RoadEdge pair, float u, float v, float degrees, float from, float to)
            {
                if ((edges & pair) != pair) return;
                Vector3 previous = default;
                for (int i = 0; i <= 16; i++) {
                    float t = i / 16f;
                    float radius = .5f - .5f * TransitionWidth(from == 0 ? width : from, to == 0 ? width : to, t) / sideLength;
                    var (sin, cos) = MathF.SinCos((degrees - 90 * t) * MathF.PI / 180);
                    var point = TileUV(W, S, E, N, u + radius * cos, v + radius * sin);
                    if (i > 0) {
                        DynamicPrimitiveBatch.Vertex3(C); DynamicPrimitiveBatch.Vertex3(previous);
                        DynamicPrimitiveBatch.Vertex3(point); DynamicPrimitiveBatch.Vertex3(C);
                    }
                    previous = point;
                }
            }
            Fillet(RoadEdge.SE | RoadEdge.EN, 1, 1, 270, ends.Y, ends.Z);
            Fillet(RoadEdge.EN | RoadEdge.NW, 0, 1, 360, ends.Z, ends.W);
            Fillet(RoadEdge.NW | RoadEdge.WS, 0, 0, 90, ends.W, ends.X);
            Fillet(RoadEdge.WS | RoadEdge.SE, 1, 0, 180, ends.X, ends.Y);
        }

        private static float DistXY(Vector3 a, Vector3 b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static Vector3 TileUV(Vector3 W, Vector3 S, Vector3 E, Vector3 N, float u, float v) =>
            (1f - u) * (1f - v) * W + u * (1f - v) * S + u * v * E + (1f - u) * v * N;

        // Szomszédos élpár → a közös sarok (ív-középpont) uv-pozíciója és az ív
        // kezdőszöge (fokban). Minden ív +90°-ot söpör. Szemközti pár esetén false.
        private static bool TryCornerArc(RoadEdge edges, out float startDeg)
        {
            switch (edges)
            {
                case RoadEdge.NW | RoadEdge.WS: startDeg = 0f; return true;    // sarok = W
                case RoadEdge.WS | RoadEdge.SE: startDeg = 90f; return true;   // sarok = S
                case RoadEdge.SE | RoadEdge.EN: startDeg = 180f; return true;  // sarok = E
                case RoadEdge.EN | RoadEdge.NW: startDeg = 270f; return true;  // sarok = N
                default: startDeg = 0f; return false;
            }
        }


        // Edge order agrees with RoadEdge and the quarter turn start angles (WS, SE, EN, NW).
        internal Vector4 RoadEnds(int id, bool shoulder)
        {
            float Width(int i) => shoulder ? map.RoadWidth(i, centre: false) : map.PavedWidth(i, centre: false);
            var ends = new Vector4(Width(id));
            Span<int> neighbours = stackalloc int[4];
            int count = map.GetNetworkNeighbours(id, neighbours);
            foreach (int next in neighbours[..count]) {
                if (!map.IsRoadTile(next)) continue;
                int delta = next - id;
                int index = delta == -1 ? 0 : delta == 1 ? 2 : delta > 0 ? 1 : 3;
                ends[index] = Math.Max(ends[index], Width(next));
            }
            if (!shoulder) return ends;
            // A yard has a kerb but no shoulder: the road's own runs out to nothing at the gate.
            int size = map.Settings.TileRows;
            for (int side = 0; side < 4; side++)
                if (map.IsGate(id + side switch { 0 => -1, 1 => size, 2 => 1, _ => -size }, id)) ends[side] = map.PavedWidth(id, centre: false);
            return ends;
        }

        // Cubic Hermite with zero width derivative at both ends.
        internal static float TransitionWidth(float start, float end, float t) =>
            start + (end - start) * (t * t * (3 - 2 * t));

        private void RoadArcBand(Vector3 W, Vector3 S, Vector3 E, Vector3 N,
            float startDeg, float rInner, float rOuter, float entry = 0, float exit = 0, float sweep = 90)
        {
            float cu = startDeg >= 90 && startDeg < 270 ? 1 : 0;
            float cv = startDeg >= 180 ? 1 : 0;
            const int segments = 16;
            Vector3 inner = default, outer = default;
            for (int i = 0; i <= segments; i++) {
                float t = (float)i / segments;
                var (sin, cos) = MathF.SinCos((startDeg + sweep * t) * MathF.PI / 180);
                float flare = TransitionWidth(0, t < .5f ? entry : exit, Math.Abs(2 * t - 1));
                var a = TileUV(W, S, E, N, cu + (rInner - flare) * cos, cv + (rInner - flare) * sin);
                var b = TileUV(W, S, E, N, cu + (rOuter + flare) * cos, cv + (rOuter + flare) * sin);
                if (i != 0) {
                    DynamicPrimitiveBatch.Vertex3(inner); DynamicPrimitiveBatch.Vertex3(outer);
                    DynamicPrimitiveBatch.Vertex3(b); DynamicPrimitiveBatch.Vertex3(a);
                }
                inner = a; outer = b;
            }
        }

        private void RoadArm(Vector3 c, Vector3 m, float width, float mouth = 0, float crossSlope = 0)
        {
            var tangent = (m - c).Xy;
            if (tangent.Length < 1e-4f) return;
            var side = new Vector3(-tangent.Y, tangent.X, 0) * (.5f / tangent.Length);
            side.Z = crossSlope * .5f;
            if (mouth == 0) mouth = width;
            int steps = Math.Abs(mouth - width) > .0001f ? 8 : 1;
            var a = c;
            var half = side * width;
            for (int i = 1; i <= steps; i++) {
                float t = (float)i / steps;
                var b = Vector3.Lerp(c, m, t);
                var next = side * TransitionWidth(width, mouth, t);
                DynamicPrimitiveBatch.Vertex3(a + half); DynamicPrimitiveBatch.Vertex3(a - half);
                DynamicPrimitiveBatch.Vertex3(b - next); DynamicPrimitiveBatch.Vertex3(b + next);
                a = b; half = next;
            }
        }
    }
}
