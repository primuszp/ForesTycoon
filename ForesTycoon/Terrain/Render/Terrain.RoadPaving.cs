using System;
using System.Drawing;
using ForesTycoon.Map;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    // Surface detail that tells the three road types apart at a glance, on every tile shape:
    // a two-lane road has a dashed centre line (also through bends), the public one edge lines as well,
    // macadam a speckle of light and dark gravel, the earth road a full gravelly earth whose wheel ruts appear with the
    // first loads and deepen and multiply as the traffic wears it.
    partial class Terrain
    {
        private static readonly Color EdgeLine = Color.FromArgb(222, 218, 206);
        private static readonly Color EarthRut = Color.FromArgb(104, 78, 50);
        private static readonly Color GravelLight = Color.FromArgb(202, 189, 160);
        private static readonly Color GravelDark = Color.FromArgb(158, 143, 114);
        private static readonly Color DirtSurface = Color.FromArgb(166, 128, 86);
        private static readonly Color[] MacadamGrains = { GravelLight, GravelDark };
        private static readonly Color[] EarthClods = { Color.FromArgb(173, 134, 91), Color.FromArgb(155, 118, 78), Color.FromArgb(168, 131, 93) };
        private static readonly Color[] EarthPebbles =
            { Color.FromArgb(184, 152, 112), Color.FromArgb(150, 122, 88), Color.FromArgb(132, 100, 66), Color.FromArgb(192, 164, 126) };

        // In the material of their road, so that light, rain and snow reach grains and lines as well.
        private void DrawPavingDetails()
        {
            foreach (var paving in Enum.GetValues<RoadPaving>()) DrawPavingDetails(paving);
            if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = SurfaceKind.Plain;
        }

        private static SurfaceKind PavingKind(RoadPaving paving) =>
            paving.Surface() == RoadPaving.Asphalt ? SurfaceKind.Road : paving == RoadPaving.Macadam ? SurfaceKind.Macadam : SurfaceKind.Track;

        private void DrawPavingDetails(RoadPaving paving)
        {
            if (RenderDevice.Visuals != null) RenderDevice.Visuals.Kind = PavingKind(paving);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (Tile tile in roadsInView)
                {
                    if (!IsPaved(tile.Id) || roads.GetPaving(tile.Id) != paving) continue;
                    var edges = map.GetVisibleArms(tile.Id);
                    if (edges == RoadEdge.None) continue;
                    map.GetSurfaceCorners(tile, out var w, out var s, out var e, out var n);
                    var lift = Vector3.UnitZ * .04f;
                    Vector3 W = w + lift, S = s + lift, E = e + lift, N = n + lift;
                    float side = Math.Min(DistXY(W, S), DistXY(W, N));
                    float half = Math.Min(tileSizeH, tileSizeV) * SurfaceWidthFactor(tile.Id) * .5f / side;   // half road width in tile units
                    Draped(tile, w, s, e, n, () => {
                    switch (paving)
                    {
                        case RoadPaving.Public:
                            float line = half - .55f * WorldScale.MetresToWorld / side;
                            LaneLine(tile.Id, edges, W, S, E, N, line, solid: true);
                            LaneLine(tile.Id, edges, W, S, E, N, -line, solid: true);
                            goto case RoadPaving.Asphalt;
                        case RoadPaving.Asphalt:
                            LaneLine(tile.Id, edges, W, S, E, N);
                            break;
                        case RoadPaving.NarrowAsphalt:
                            break;
                        case RoadPaving.Macadam:
                            Speckle(tile.Id, edges, W, S, E, N, half, 32, .013f, MacadamGrains);
                            break;
                        default:
                            // Earth patches, then pebbles over them, then the wheel tracks pressed into both.
                            Speckle(tile.Id, edges, W, S, E, N, half * .72f, 24, .018f, EarthClods, 17u, diamond: true, jitter: true);
                            var layer = Vector3.UnitZ * .01f;
                            Speckle(tile.Id, edges, W + layer, S + layer, E + layer, N + layer, half, 60, .011f, EarthPebbles, 91u, jitter: true);
                            TrafficRuts(tile.Id, edges, W + layer * 2, S + layer * 2, E + layer * 2, N + layer * 2);
                            break;
                    }
                    });
                }
            });
        }

        /// <summary>Three dashes a tile along the axis, or a solid line beside it; none across a junction, where the lanes part.</summary>
        private void LaneLine(int tileId, RoadEdge visible, Vector3 W, Vector3 S, Vector3 E, Vector3 N, float offset = 0, bool solid = false)
        {
            if (!solid && map.IsLaneTile(tileId)) return; // a receiving lane is one-way
            const float half = .011f;
            float dash = solid ? 1f / 3 : .17f;
            DynamicPrimitiveBatch.Color4(EdgeLine);
            // A driveway does not interrupt the line of a straight road.
            var edges = map.GetBuiltEdges(tileId);
            int count = TerrainMap.CountEdges(edges);
            bool bend = count == 2 && TryCornerArc(edges, out float _);
            if (count > 2 || edges != visible && (count == 1 || bend)) return;
            TryCornerArc(edges, out float start);
            for (int i = 0; i < 3; i++) {
                float from = (i + .5f) / 3 - dash / 2;
                if (bend) { RoadArcBand(W, S, E, N, start + 90 * from, .5f + offset - half, .5f + offset + half, sweep: 90 * dash); continue; }
                // An end keeps the dash of its only arm.
                bool alongV = (edges & (RoadEdge.WS | RoadEdge.EN)) != 0;
                if (count == 1 && i != ((edges & (RoadEdge.WS | RoadEdge.NW)) != 0 ? 0 : 2)) continue;
                Vector3 At(float along, float across) => alongV ? TileUV(W, S, E, N, .5f + across, along) : TileUV(W, S, E, N, along, .5f - across);
                Quad(At(from, offset - half), At(from, offset + half), At(from + dash, offset + half), At(from + dash, offset - half));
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
            DrawRuts(edges, Rut(traffic), .02f + .02f * traffic, metre * 2.2f, W, S, E, N);
            if (damage > .18f) DrawRuts(edges, Rut(traffic * .8f), .015f + .02f * traffic, metre * 1.8f, W, S, E, N);
            if (damage > .34f) DrawRuts(edges, Rut(traffic * .7f), .015f + .02f * traffic, metre * 2.6f, W, S, E, N);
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
