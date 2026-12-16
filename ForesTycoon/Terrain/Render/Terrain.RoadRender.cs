using System;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        private const float RoadShoulderWidthFactor = 0.84f;
        private const float RoadSurfaceWidthFactor = 0.62f;
        internal float RoadLaneWidth => Math.Min(tileSizeH,tileSizeV)*RoadSurfaceWidthFactor;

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
                        RoadSurface(tile, map.GetNetworkEdges(tile.Id), RoadShoulderWidthFactor, RoadShoulder);
                        DrawRoadTrailAprons(tile, RoadShoulderWidthFactor, RoadShoulder);
                    }
                });

                // A continuous border follows bends and junctions without tile seams.
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                    foreach(Tile tile in VisibleNetwork.Roads) {
                        RoadSurface(tile,map.GetNetworkEdges(tile.Id),RoadSurfaceWidthFactor*1.04f,Color.FromArgb(91,87,76));
                        DrawRoadTrailAprons(tile, RoadSurfaceWidthFactor * 1.04f, Color.FromArgb(91,87,76));
                    }
                });

                foreach (RoadPaving paving in new[] { RoadPaving.Asphalt, RoadPaving.Macadam, RoadPaving.Dirt })
                {
                    if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = paving == RoadPaving.Asphalt ? SurfaceKind.Road : paving == RoadPaving.Macadam ? SurfaceKind.Macadam : SurfaceKind.SkidTrail;
                    DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                    {
                        foreach (Tile tile in VisibleNetwork.Roads)
                        {
                            if (roads.GetPaving(tile.Id) != paving) continue;
                            RoadSurface(tile, map.GetNetworkEdges(tile.Id), RoadSurfaceWidthFactor, RoadColor(tile.Id));
                            DrawRoadTrailAprons(tile, RoadSurfaceWidthFactor, RoadColor(tile.Id));
                        }
                    });
                }

                // Potholes and ruts on worn tiles: darker patches that grow with the damage.
                if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.SkidTrail;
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

            if (roads.Count > 0)
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                    foreach (Tile tile in VisibleNetwork.Roads) {
                        var edges = map.GetNetworkEdges(tile.Id);
                        bool across = edges == (RoadEdge.WS | RoadEdge.EN);
                        if (!across && edges != (RoadEdge.SE | RoadEdge.NW)) continue;
                        map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
                        var a = (across ? w + s : s + e) * .5f + Vector3.UnitZ * .045f;
                        var d = (across ? e + n : n + w) * .5f + Vector3.UnitZ * .045f - a;
                        var side = new Vector3(-d.Y, d.X, 0);
                        bool paved = roads.GetPaving(tile.Id) == RoadPaving.Asphalt;
                        if (paved) {
                            DynamicPrimitiveBatch.Color4(Color.FromArgb(235, 222, 181));
                            RoadArm(a + d * .32f, a + d * .68f, RoadLaneWidth * .033f);
                        }
                        DynamicPrimitiveBatch.Color4(paved ? Color.FromArgb(216, 209, 184) :
                            roads.GetPaving(tile.Id) == RoadPaving.Dirt ? Color.FromArgb(121, 91, 60) : Color.FromArgb(151, 139, 114));
                        var offset = side * (paved ? .278f : .17f);
                        float width = RoadLaneWidth * (paved ? .023f : .067f);
                        RoadArm(a + offset, a + d + offset, width);
                        RoadArm(a - offset, a + d - offset, width);
                    }
                });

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
                Color okFill = SelectionStyle.Fill(SelectionStyle.Moss, 70), okLine = SelectionStyle.Line(SelectionStyle.Moss);
                Color foundationFill = SelectionStyle.Fill(SelectionStyle.Sand, 80), foundationLine = SelectionStyle.Line(SelectionStyle.Sand);
                Color badFill = SelectionStyle.Fill(SelectionStyle.Clay, 85), badLine = SelectionStyle.Line(SelectionStyle.Clay);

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
            if (surface != RoadPaving.Asphalt)
            {
                // Rutting: a darker, slightly wider pair of wheel tracks pressed into the gravel or earth.
                Color rut = surface == RoadPaving.Dirt ? Color.FromArgb(112, 86, 58) : Color.FromArgb(138, 124, 100);
                DrawRuts(edges, Color.FromArgb(rut.A, rut), .05f + .07f * wear, ForestMachineRenderer.MetreScale * 2.2f, W, S, E, N);
            }
            else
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

