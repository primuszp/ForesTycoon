using System;
using System.Drawing;
using ForesTycoon.Map;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    // Surface detail that tells the three road types apart at a glance, on every tile shape:
    // asphalt carries a yellow centre line and white edge lines (also through bends and junctions),
    // macadam a speckle of light and dark gravel, the earth road a full gravelly earth whose wheel ruts appear with the
    // first loads and deepen and multiply as the traffic wears it.
    partial class Terrain
    {
        private static readonly Color CentreLine = Color.FromArgb(235, 214, 120);
        private static readonly Color EdgeLine = Color.FromArgb(222, 218, 206);
        private static readonly Color EarthRut = Color.FromArgb(104, 78, 50);
        private static readonly Color GravelLight = Color.FromArgb(196, 186, 162);
        private static readonly Color GravelDark = Color.FromArgb(118, 108, 92);
        private static readonly Color DirtSurface = Color.FromArgb(145, 108, 70);
        private static readonly Color[] MacadamGrains = { GravelLight, GravelDark };
        private static readonly Color[] EarthClods = { Color.FromArgb(154, 115, 75), Color.FromArgb(132, 98, 63), Color.FromArgb(148, 112, 78) };
        private static readonly Color[] EarthPebbles =
            { Color.FromArgb(190, 178, 154), Color.FromArgb(150, 140, 122), Color.FromArgb(104, 80, 54), Color.FromArgb(208, 198, 174) };

        private void DrawPavingDetails()
        {
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (Tile tile in VisibleNetwork.Roads)
                {
                    var paving = roads.GetPaving(tile.Id);
                    var edges = map.GetNetworkEdges(tile.Id);
                    if (edges == RoadEdge.None) continue;
                    map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
                    var lift = Vector3.UnitZ * .04f;
                    Vector3 W = w + lift, S = s + lift, E = e + lift, N = n + lift;
                    float side = Math.Min(DistXY(W, S), DistXY(W, N));
                    float half = RoadLaneWidth * .5f / side;   // half road width in tile units
                    switch (paving)
                    {
                        case RoadPaving.Asphalt:
                            Band(edges, W, S, E, N, 0, RoadLaneWidth * .03f, CentreLine, dashed: true);
                            Band(edges, W, S, E, N, half * .86f, RoadLaneWidth * .022f, EdgeLine);
                            Band(edges, W, S, E, N, -half * .86f, RoadLaneWidth * .022f, EdgeLine);
                            break;
                        case RoadPaving.Macadam:
                            Speckle(tile.Id, edges, W, S, E, N, half, 18, .018f, MacadamGrains);
                            break;
                        default:
                            // Earth patches, then pebbles over them, then the wheel tracks pressed into both.
                            Speckle(tile.Id, edges, W, S, E, N, half * .72f, 12, .05f, EarthClods, 17u, diamond: true, jitter: true);
                            var layer = Vector3.UnitZ * .01f;
                            Speckle(tile.Id, edges, W + layer, S + layer, E + layer, N + layer, half, 34, .011f, EarthPebbles, 91u, jitter: true);
                            TrafficRuts(tile.Id, edges, W + layer * 2, S + layer * 2, E + layer * 2, N + layer * 2);
                            break;
                    }
                }
            });
        }

        /// <summary>A line parallel to the road axis at <paramref name="offset"/> (tile units, signed) on any tile shape.</summary>
        private void Band(RoadEdge edges, Vector3 W, Vector3 S, Vector3 E, Vector3 N, float offset, float width, Color colour, bool dashed = false)
        {
            DynamicPrimitiveBatch.Color4(colour);
            float side = Math.Min(DistXY(W, S), DistXY(W, N));
            float w = width * .5f / side;
            if (TerrainMap.CountEdges(edges) == 2 && TryCornerArc(edges, out float start))
            {
                // A bend: concentric with the road arc round the shared tile corner.
                if (!dashed) { RoadArcBand(W, S, E, N, start, .5f + offset - w, .5f + offset + w); return; }
                float cu = start < 90f ? 0f : start < 270f ? 1f : 0f, cv = start < 180f ? 0f : 1f;
                for (int i = 0; i < 6; i += 2)
                {
                    float a0 = MathHelper.DegreesToRadians(start + 90f * i / 6), a1 = MathHelper.DegreesToRadians(start + 90f * (i + 1) / 6);
                    float r0 = .5f + offset - w, r1 = .5f + offset + w;
                    DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, cu + r0 * MathF.Cos(a0), cv + r0 * MathF.Sin(a0)));
                    DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, cu + r1 * MathF.Cos(a0), cv + r1 * MathF.Sin(a0)));
                    DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, cu + r1 * MathF.Cos(a1), cv + r1 * MathF.Sin(a1)));
                    DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, cu + r0 * MathF.Cos(a1), cv + r0 * MathF.Sin(a1)));
                }
                return;
            }
            // Straight, end, T and cross: arms from the centre to each connected edge midpoint.
            bool straight = edges is (RoadEdge.WS | RoadEdge.EN) or (RoadEdge.SE | RoadEdge.NW);
            // Edge lines stop at a junction: they would cross the other road.
            if (offset != 0 && !straight && TerrainMap.CountEdges(edges) > 1) return;
            foreach (var (edge, eu, ev) in new[] { (RoadEdge.WS, .5f, 0f), (RoadEdge.SE, 1f, .5f), (RoadEdge.EN, .5f, 1f), (RoadEdge.NW, 0f, .5f) })
            {
                if ((edges & edge) == 0) continue;
                float du = eu - .5f, dv = ev - .5f;
                float pu = -dv * 2 * offset, pv = du * 2 * offset;
                // On a straight tile an edge line is one strip from edge to edge (drawn from the WS or SE arm).
                float from = straight && offset != 0 ? -1 : 0;
                if (straight && offset != 0 && (edge == RoadEdge.EN || edge == RoadEdge.NW)) continue;
                int dashes = dashed ? 2 : 1;
                for (int d = 0; d < dashes; d++)
                {
                    float t0 = dashed ? .1f + .5f * d : from, t1 = dashed ? .35f + .5f * d : 1;
                    var a = TileUV(W, S, E, N, .5f + du * t0 + pu, .5f + dv * t0 + pv);
                    var b = TileUV(W, S, E, N, .5f + du * t1 + pu, .5f + dv * t1 + pv);
                    RoadArm(a, b, w * side * 2);
                }
            }
        }

        /// <summary>
        /// Wheel tracks on an earth road: none on a fresh one, a faint pair after the first loads, then deeper, wider and
        /// more of them (each vehicle gauge presses its own pair) as the traffic wears the road.
        /// </summary>
        private void TrafficRuts(int tileId, RoadEdge edges, Vector3 W, Vector3 S, Vector3 E, Vector3 N)
        {
            float damage = 1 - roads.GetCondition(tileId);
            if (damage < RutsAppear) return;
            float traffic = Math.Clamp(damage / .6f, 0, 1);
            Color Rut(float depth)
            {
                float t = .35f + .65f * depth;
                return Color.FromArgb((int)(DirtSurface.R + (EarthRut.R - DirtSurface.R) * t),
                    (int)(DirtSurface.G + (EarthRut.G - DirtSurface.G) * t), (int)(DirtSurface.B + (EarthRut.B - DirtSurface.B) * t));
            }
            float metre = ForestMachineRenderer.MetreScale;
            DrawRuts(edges, Rut(traffic), .03f + .06f * traffic, metre * 2.2f, W, S, E, N);
            if (damage > .18f) DrawRuts(edges, Rut(traffic * .8f), .025f + .04f * traffic, metre * 1.8f, W, S, E, N);
            if (damage > .34f) DrawRuts(edges, Rut(traffic * .7f), .025f + .04f * traffic, metre * 2.6f, W, S, E, N);
        }

        internal const float RutsAppear = .02f;

        /// <summary>Grains scattered over the running surface, the same on every visit to a tile.</summary>
        private void Speckle(int tileId, RoadEdge edges, Vector3 W, Vector3 S, Vector3 E, Vector3 N, float half,
            int count, float size, Color[] palette, uint salt = 0, bool diamond = false, bool jitter = false)
        {
            uint seed = (uint)tileId * 2246822519u + 3266489917u + salt;
            float Next() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / 16777216f; }
            bool bend = TerrainMap.CountEdges(edges) == 2 && TryCornerArc(edges, out _);
            TryCornerArc(edges, out float start);
            float cu = start < 90f ? 0f : start < 270f ? 1f : 0f, cv = start < 180f ? 0f : 1f;
            Span<(RoadEdge Edge, float U, float V)> arms = stackalloc (RoadEdge, float, float)[4];
            int armCount = 0;
            foreach (var arm in new[] { (RoadEdge.WS, .5f, 0f), (RoadEdge.SE, 1f, .5f), (RoadEdge.EN, .5f, 1f), (RoadEdge.NW, 0f, .5f) })
                if ((edges & arm.Item1) != 0) arms[armCount++] = arm;
            for (int i = 0; i < count; i++)
            {
                float u, v, across = (Next() * 2 - 1) * half * .85f;
                if (bend)
                {
                    float a = MathHelper.DegreesToRadians(start + 90f * Next()), r = .5f + across;
                    u = cu + r * MathF.Cos(a); v = cv + r * MathF.Sin(a);
                }
                else
                {
                    var arm = arms[(int)(Next() * armCount) % armCount];
                    float du = arm.U - .5f, dv = arm.V - .5f, t = Next();
                    u = .5f + du * t - dv * 2 * across; v = .5f + dv * t + du * 2 * across;
                }
                DynamicPrimitiveBatch.Color4(palette[(int)(Next() * palette.Length) % palette.Length]);
                float s = jitter ? size * (.55f + .9f * Next()) : size;
                if (diamond) {
                    DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u - s, v));
                    DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u, v - s));
                    DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u + s, v));
                    DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u, v + s));
                    continue;
                }
                DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u - s, v - s));
                DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u + s, v - s));
                DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u + s, v + s));
                DynamicPrimitiveBatch.Vertex3(TileUV(W, S, E, N, u - s, v + s));
            }
        }
    }
}
