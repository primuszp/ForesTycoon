using System;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        private const float RoadShoulderWidthFactor = 1f;
        private const float RoadSurfaceWidthFactor = 0.86f;
        internal float RoadLaneWidth => Math.Min(tileSizeH,tileSizeV)*RoadSurfaceWidthFactor;
        /// <summary>
        /// The running surface as a share of the tile. A tile is 6.25 m at the scale of road vehicles: asphalt is the
        /// first-class road where two timber trucks just pass, macadam and earth are single lanes of about 3.5 and 3 m
        /// on a crown of about 5 m (the 2015 design guide for Hungarian forest roads: 3.0 or 3.5 m on a 5 m crown).
        /// </summary>
        private float SurfaceWidthFactor(int tileId) => roads.GetPaving(tileId) switch {
            RoadPaving.Asphalt => RoadSurfaceWidthFactor, RoadPaving.Macadam => .56f, _ => .48f };
        private float ShoulderWidthFactor(int tileId) => Math.Min(RoadShoulderWidthFactor, SurfaceWidthFactor(tileId) + .24f);

        internal void DrawRoads()
        {
            if (roads.Count == 0 && previewTiles.Count == 0) return;
            if (previewSkidTrail) {
                if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.Plain;
                DrawSkidTrailPreview(); if (roads.Count == 0) return;
            }

            if (roads.Count > 0)
            {
                if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.RoadShoulder;
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                {
                    foreach (Tile tile in VisibleNetwork.Roads)
                    {
                        RoadSurface(tile, map.GetNetworkEdges(tile.Id), ShoulderWidthFactor(tile.Id), RoadShoulder);
                        RoadTapers(tile, ShoulderWidthFactor, RoadShoulder);
                        DrawRoadTrailAprons(tile, ShoulderWidthFactor(tile.Id), RoadShoulder);
                    }
                });

                // A continuous border follows bends and junctions without tile seams.
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                    foreach(Tile tile in VisibleNetwork.Roads) {
                        RoadSurface(tile,map.GetNetworkEdges(tile.Id),SurfaceWidthFactor(tile.Id)*1.04f,Color.FromArgb(91,87,76));
                        RoadTapers(tile, id => SurfaceWidthFactor(id) * 1.04f, Color.FromArgb(91,87,76));
                        DrawRoadTrailAprons(tile, SurfaceWidthFactor(tile.Id) * 1.04f, Color.FromArgb(91,87,76));
                    }
                });

                foreach (RoadPaving paving in new[] { RoadPaving.Asphalt, RoadPaving.Macadam, RoadPaving.Dirt })
                {
                    if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = paving == RoadPaving.Asphalt ? SurfaceKind.Road : paving == RoadPaving.Macadam ? SurfaceKind.Macadam : SurfaceKind.Track;
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                    {
                        foreach (Tile tile in VisibleNetwork.Roads)
                        {
                            if (roads.GetPaving(tile.Id) != paving) continue;
                            RoadSurface(tile, map.GetNetworkEdges(tile.Id), SurfaceWidthFactor(tile.Id), RoadColor(tile.Id));
                            RoadTapers(tile, SurfaceWidthFactor, RoadColor(tile.Id));
                            DrawRoadTrailAprons(tile, SurfaceWidthFactor(tile.Id), RoadColor(tile.Id));
                        }
                    });
                }

                // Potholes and ruts on worn tiles: darker patches that grow with the damage.
                if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.Track;
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                {
                    foreach (Tile tile in VisibleNetwork.Roads)
                    {
                        float damage = 1 - roads.GetCondition(tile.Id);
                        if (damage > 0.2f) DrawRoadPotholes(tile, damage, roads.GetPaving(tile.Id));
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
                            RoadSurface(tiles[step.TileId], roads.GetEdges(step.TileId), RoadShoulderWidthFactor,
                                worn ? Color.FromArgb(120, 255, 196, 64) : Color.FromArgb(50, 255, 255, 255));
                        }
                    });
            }
            else if (previewTiles.Count > 0)
            {
                // The shared selection palette: moss builds, sand needs earthwork, clay removes or cannot be built.
                // A new road shows as a ghost of its own surface, as city builders do: moss alone vanishes on grass.
                Color okFill = previewSurface is { } surface && !previewRemove
                    ? Color.FromArgb(190, surface == RoadPaving.Asphalt ? RoadSurfaceColor : surface == RoadPaving.Dirt ? Color.FromArgb(145, 108, 70) : MacadamColor)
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
                            if (bad) RoadSurface(tiles[step.TileId], shown, RoadShoulderWidthFactor, badFill);
                            else RoadSurface(tiles[step.TileId], shown, RoadShoulderWidthFactor, foundation ? foundationFill : okFill, placement);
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
        private static readonly Color MacadamColor = Color.FromArgb(166, 153, 126);
        private readonly float[] potholeRadii = new float[7];

        /// <summary>A short paved exit narrows from the road junction into the trail's two wheel ruts.</summary>
        private void DrawRoadTrailAprons(Tile road, float widthFactor, Color color)
        {
            Span<int> neighbours = stackalloc int[4];
            int count = map.GetNetworkNeighbours(road.Id, neighbours);
            int size = settings.TileRows;
            for (int i = 0; i < count; i++)
            {
                int id = neighbours[i];
                if (roads.Has(id) || !map.IsSkidTrail(id)) continue;
                TrailCorners(tiles[id], out Vector3 W, out Vector3 S, out Vector3 E, out Vector3 N);
                // The midpoint of the trail edge shared with this road, in the trail's UV coordinates.
                float eu = 0.5f, ev = 0.5f;
                if (road.Id / size < id / size) eu = 0;
                else if (road.Id / size > id / size) eu = 1;
                else if (road.Id % size < id % size) ev = 0;
                else ev = 1;
                float du = 1 - 2 * eu, dv = 1 - 2 * ev;
                float pu = -dv, pv = du;
                float side = pu != 0 ? DistXY(W, S) : DistXY(W, N);
                float half = Math.Min(tileSizeH, tileSizeV) * widthFactor * 0.5f / side;
                const float length = 0.22f, taper = 0.72f;
                DynamicPrimitiveBatch.Color4(color);
                Quad(TileUV(W, S, E, N, eu + pu * half, ev + pv * half),
                    TileUV(W, S, E, N, eu - pu * half, ev - pv * half),
                    TileUV(W, S, E, N, eu + du * length - pu * half * taper, ev + dv * length - pv * half * taper),
                    TileUV(W, S, E, N, eu + du * length + pu * half * taper, ev + dv * length + pv * half * taper));
            }
        }

        /// <summary>Asphalt is grey, macadam a light gravel; both fade toward dusty earth as they wear.</summary>
        private Color RoadColor(int tileId)
        {
            Color baseColor = roads.GetPaving(tileId) == RoadPaving.Asphalt ? RoadSurfaceColor : roads.GetPaving(tileId) == RoadPaving.Dirt ? Color.FromArgb(145, 108, 70) : MacadamColor;
            float damage = 1 - roads.GetCondition(tileId);
            if (damage <= 0) return baseColor;
            Color worn = roads.GetPaving(tileId) == RoadPaving.Asphalt ? Color.FromArgb(132, 128, 118) : Color.FromArgb(128, 108, 82);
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
            var edges = map.GetNetworkEdges(t.Id);
            float wear = Math.Clamp((damage - 0.2f) / 0.8f, 0, 1);
            uint seed = (uint)t.Id * 2654435761u;
            float Next() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / 16777216f; }
            Vector3 lift = new(0, 0, 0.012f);
            // Earth-road ruts belong to its surface detail (TrafficRuts): here an earth road only potholes.
            if (surface == RoadPaving.Macadam)
            {
                // Rutting: a darker, slightly wider pair of wheel tracks pressed into the gravel or earth.
                Color rut = Color.FromArgb(138, 124, 100);
                DrawRuts(edges, Color.FromArgb(rut.A, rut), .05f + .07f * wear, ForestMachineRenderer.MetreScale * 2.2f, W, S, E, N);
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
                float u = 0.36f + 0.28f * Next(), v = 0.36f + 0.28f * Next();
                float size = (0.022f + 0.03f * damage) * (0.7f + 0.6f * Next());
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

        private void RoadSurface(Tile t, RoadEdge edges, float widthFactor, Color color)
        {
            // A befagyasztott vezetőfelület magasságán renderelünk (foundation), nem a
            // jelenlegi terepen; a nyitott földmű-éleken a lábnyom a rézsű felső éléig
            // húzódik be → az út a lapos platform-tetőn ül, túllógás/rés nélkül.
            map.GetSurfaceCorners(t, out Vector3 W, out Vector3 S, out Vector3 E, out Vector3 N);
            RoadSurface(t, edges, widthFactor, color, W, S, E, N);
        }

        private void RoadSurface(Tile t, RoadEdge edges, float widthFactor, Color color, RoadPlacement placement)
        {
            Vector3 W = new Vector3(t.W.xPos, t.W.yPos, placement.W * tileSizeM);
            Vector3 S = new Vector3(t.S.xPos, t.S.yPos, placement.S * tileSizeM);
            Vector3 E = new Vector3(t.E.xPos, t.E.yPos, placement.E * tileSizeM);
            Vector3 N = new Vector3(t.N.xPos, t.N.yPos, placement.N * tileSizeM);
            RoadSurface(t, edges, widthFactor, color, W, S, E, N);
        }

        private void RoadSurface(Tile t, RoadEdge edges, float widthFactor, Color color, Vector3 W, Vector3 S, Vector3 E, Vector3 N)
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
                RoadArcBand(W, S, E, N, startDeg, 0.5f - hwuv, 0.5f + hwuv);
                return;
            }

            // Egyenes / zsákutca / T / +: ágak minden bekötött él felé, mindegyik a
            // csempe-középponttól az él KÖZEPÉIG → a szomszéd út karjával pontosan
            // illeszkedik (nincs hézag). Két szemközti ág egy teljes átmenő sávot ad,
            // így T-nél (3 él) és +-nál (4 él) is tömör, hézagmentes a csomópont; a
            // nyitott él fűként/padkaként marad → ez adja a T/+ formát.
            if ((edges & RoadEdge.WS) != 0) RoadArm(C, (W + S) * 0.5f, width);
            if ((edges & RoadEdge.SE) != 0) RoadArm(C, (S + E) * 0.5f, width);
            if ((edges & RoadEdge.EN) != 0) RoadArm(C, (E + N) * 0.5f, width);
            if ((edges & RoadEdge.NW) != 0) RoadArm(C, (N + W) * 0.5f, width);

            // Belső lekerekítés MINDEN olyan csempe-saroknál, ahol a két szomszédos él
            // is út (T-nél 2, +-nál 4 sarok). A fűsarkot a CSEMPE-SAROK köré centrált
            // negyedkör kerekíti (sugár 0.5−hw); mindkét réteg ugyanaz a középpont →
            // koncentrikus ívek → a padka vonalai mindenhol párhuzamosak.
            float jSide = DistXY(W, S);
            float hw = (width * 0.5f) / jSide;
            float rf = 0.5f - hw;
            if ((edges & RoadEdge.SE) != 0 && (edges & RoadEdge.EN) != 0)  // E sarok
                RoadInnerFillet(W, S, E, N, 0.5f + hw, 0.5f + hw, 1f, 1f, rf, 270f, 180f);
            if ((edges & RoadEdge.EN) != 0 && (edges & RoadEdge.NW) != 0)  // N sarok
                RoadInnerFillet(W, S, E, N, 0.5f - hw, 0.5f + hw, 0f, 1f, rf, 360f, 270f);
            if ((edges & RoadEdge.NW) != 0 && (edges & RoadEdge.WS) != 0)  // W sarok
                RoadInnerFillet(W, S, E, N, 0.5f - hw, 0.5f - hw, 0f, 0f, rf, 90f, 0f);
            if ((edges & RoadEdge.WS) != 0 && (edges & RoadEdge.SE) != 0)  // S sarok
                RoadInnerFillet(W, S, E, N, 0.5f + hw, 0.5f - hw, 1f, 0f, rf, 180f, 90f);
        }

        private void RoadInnerFillet(Vector3 W, Vector3 S, Vector3 E, Vector3 N,
            float apexU, float apexV, float cu, float cv, float rf, float degA, float degB)
        {
            Vector3 P = TileUV(W, S, E, N, apexU, apexV);
            const int seg = 3;
            for (int i = 0; i < seg; i++)
            {
                float t0 = (float)((degA + (degB - degA) * i / seg) * Math.PI / 180.0);
                float t1 = (float)((degA + (degB - degA) * (i + 1) / seg) * Math.PI / 180.0);
                Vector3 a = TileUV(W, S, E, N, cu + rf * (float)Math.Cos(t0), cv + rf * (float)Math.Sin(t0));
                Vector3 b = TileUV(W, S, E, N, cu + rf * (float)Math.Cos(t1), cv + rf * (float)Math.Sin(t1));
                DynamicPrimitiveBatch.Vertex3(P); DynamicPrimitiveBatch.Vertex3(a); DynamicPrimitiveBatch.Vertex3(b); DynamicPrimitiveBatch.Vertex3(P);
            }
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


        private void RoadArcBand(Vector3 W, Vector3 S, Vector3 E, Vector3 N,
            float startDeg, float rInner, float rOuter)
        {
            // Az ív-középpont (sarok) uv-koordinátája a kezdőszögből.
            float cu = startDeg < 90f ? 0f : startDeg < 180f ? 1f : startDeg < 270f ? 1f : 0f;
            float cv = startDeg < 90f ? 0f : startDeg < 180f ? 0f : startDeg < 270f ? 1f : 1f;

            const int seg = 6;
            for (int i = 0; i < seg; i++)
            {
                float t0 = (float)((startDeg + 90f * i / seg) * Math.PI / 180.0);
                float t1 = (float)((startDeg + 90f * (i + 1) / seg) * Math.PI / 180.0);
                float c0 = (float)Math.Cos(t0), s0 = (float)Math.Sin(t0);
                float c1 = (float)Math.Cos(t1), s1 = (float)Math.Sin(t1);

                DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, cu + rInner * c0, cv + rInner * s0));
                DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, cu + rOuter * c0, cv + rOuter * s0));
                DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, cu + rOuter * c1, cv + rOuter * s1));
                DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, cu + rInner * c1, cv + rInner * s1));
            }
        }

        /// <summary>
        /// Where a narrower road meets a wider one its end flares out to the neighbour's width: the mouth of a side road
        /// at a junction, and the taper at both ends of a passing place.
        /// </summary>
        private void RoadTapers(Tile t, Func<int, float> factor, Color color)
        {
            float own = factor(t.Id), unit = Math.Min(tileSizeH, tileSizeV);
            Span<int> neighbours = stackalloc int[4];
            int count = map.GetNetworkNeighbours(t.Id, neighbours);
            bool placed = false;
            Vector3 W = default, S = default, E = default, N = default;
            for (int i = 0; i < count; i++)
            {
                if (!map.IsRoadTile(neighbours[i]) || factor(neighbours[i]) <= own + .001f) continue;
                if (!placed) { map.GetSurfaceCorners(t, out W, out S, out E, out N); DynamicPrimitiveBatch.Color4(color); placed = true; }
                Tile other = tiles[neighbours[i]];
                var towards = new Vector3((other.W.xPos + other.S.xPos + other.E.xPos + other.N.xPos) * .25f,
                    (other.W.yPos + other.S.yPos + other.E.yPos + other.N.yPos) * .25f, 0);
                Vector3 mid = (W + S) * .5f;
                foreach (var edge in new[] { (S + E) * .5f, (E + N) * .5f, (N + W) * .5f })
                    if (DistXY(edge, towards) < DistXY(mid, towards)) mid = edge;
                // The flare takes the last 0.3 tile before the shared edge, where a bend already runs square to it.
                Vector3 start = Vector3.Lerp(mid, (W + S + E + N) * .25f, .6f);
                float dx = mid.X - start.X, dy = mid.Y - start.Y, length = MathF.Sqrt(dx * dx + dy * dy);
                if (length < 1e-4f) continue;
                float px = -dy / length * unit * .5f, py = dx / length * unit * .5f, wide = factor(neighbours[i]);
                DynamicPrimitiveBatch.Vertex3(start.X + px * own, start.Y + py * own, start.Z);
                DynamicPrimitiveBatch.Vertex3(start.X - px * own, start.Y - py * own, start.Z);
                DynamicPrimitiveBatch.Vertex3(mid.X - px * wide, mid.Y - py * wide, mid.Z);
                DynamicPrimitiveBatch.Vertex3(mid.X + px * wide, mid.Y + py * wide, mid.Z);
            }
        }

        private void RoadArm(Vector3 c, Vector3 m, float width)
        {
            float dx = m.X - c.X, dy = m.Y - c.Y;
            float len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) return;
            float px = -dy / len * width * 0.5f;
            float py = dx / len * width * 0.5f;

            DynamicPrimitiveBatch.Vertex3(c.X + px, c.Y + py, c.Z);
            DynamicPrimitiveBatch.Vertex3(c.X - px, c.Y - py, c.Z);
            DynamicPrimitiveBatch.Vertex3(m.X - px, m.Y - py, m.Z);
            DynamicPrimitiveBatch.Vertex3(m.X + px, m.Y + py, m.Z);
        }

    }
}

