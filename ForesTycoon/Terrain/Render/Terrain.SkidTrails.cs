using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        internal float SkidTrailTrackWidthWorld { get; set; } = 2.5f * ForestMachineRenderer.MetreScale;
        internal static float RutGaugeFraction(float wheelTrackWorld, float tileSpanWorld) =>
            Math.Clamp(wheelTrackWorld / (2 * Math.Max(.01f, tileSpanWorld)), .01f, .4f);
        /// <summary>The wear at which each further pair of wheel tracks appears beside the first.</summary>
        private static readonly float[] TrackWear = [0, .12f, .26f, .42f, .6f];
        internal static float TrackStrength(int track, float wear) =>
            wear <= TrackWear[track] ? 0 : Math.Min(1, (track == 0 ? .3f : 0) + (wear - TrackWear[track]) / .16f); // The very first pass already shows.

        private sealed class TrailGeometry : IDisposable
        {
            internal readonly VertexBuffer Tracks = new(PrimitiveTopology.Triangles);
            internal (ulong Navigation, ulong Wear) Version;
            internal int Look;
            internal bool Ready;
            public void Dispose() => Tracks.Dispose();
        }
        private readonly Dictionary<TerrainChunk, TrailGeometry> trailGeometry = new();

        /// <summary>
        /// Skid trails are a route over the forest floor, not a road. A marked one is a dashed line; every pass presses its
        /// wheels a little beside the last ones, so use adds tracks until the ground between them is churned up.
        /// At a road the tracks swing out over the verge and leave fading mud on it.
        /// </summary>
        internal void DrawSkidTrails()
        {
            if (map.SkidTrailCount == 0) return;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            var version = (map.NavigationVersion, map.NetworkWearVersion);
            foreach (var chunk in visibleChunks) {
                if (!trailGeometry.TryGetValue(chunk, out var mesh)) trailGeometry.Add(chunk, mesh = new());
                if (!mesh.Ready || mesh.Version != version) {
                    // Traffic anywhere changes the wear version; only a visible change here is worth new geometry.
                    var look = new HashCode();
                    foreach (int id in chunk.TileIds) if (map.IsSkidTrail(id)) { look.Add((int)(map.GetSkidTrailWear(id) * 64)); look.Add((int)(map.GetSkidTrailDrag(id) * 64)); }
                    bool same = mesh.Ready && mesh.Version.Navigation == version.NavigationVersion && mesh.Look == look.ToHashCode();
                    mesh.Version = version; mesh.Look = look.ToHashCode();
                    if (!same) mesh.Tracks.SetData(DynamicPrimitiveBatch.BuildGeometry(PrimitiveTopology.Quads, () => {
                        foreach (int id in chunk.TileIds) if (map.IsSkidTrail(id)) TrailTile(id);
                    }), false);
                    mesh.Ready = true;
                }
                if (mesh.Tracks.VertexCount > 0) mesh.Tracks.DrawArray();
            }
        }

        private static readonly RoadEdge[] Sides = [RoadEdge.WS, RoadEdge.SE, RoadEdge.EN, RoadEdge.NW];
        private int Beyond(int id, int side) => id + side switch { 0 => -1, 1 => settings.TileRows, 2 => 1, _ => -settings.TileRows };

        private void TrailTile(int id)
        {
            var arms = map.GetVisibleArms(id);
            if (arms == RoadEdge.None) arms = RoadEdge.WS | RoadEdge.EN;
            float own = map.GetSkidTrailWear(id);
            int count = TerrainMap.CountEdges(arms);
            TrailCorners(tiles[id], out var W, out var S, out var E, out var N);
            for (int a = 0; a < 4; a++) {
                if ((arms & Sides[a]) == 0) continue;
                if (count == 1) TrackPair(id, a, -1, own, own, 1, true, W, S, E, N);
                for (int b = a + 1; b < 4; b++)
                    if ((arms & Sides[b]) != 0) TrackPair(id, a, b, WearAt(a), WearAt(b), count - 1, false, W, S, E, N);
                int road = Beyond(id, a);
                if ((map.GetNetworkEdges(id) & Sides[a]) != 0 && map.IsRoadTile(road)) Mouth(road, (a + 2) % 4, own);
            }
            // Neighbours share the wear of their common edge, so no tile border shows.
            float WearAt(int side) => (map.GetNetworkEdges(id) & Sides[side]) != 0 && map.IsSkidTrail(Beyond(id, side))
                ? (own + map.GetSkidTrailWear(Beyond(id, side))) * .5f : own;
        }

        // On the road tile: a turn into each way the road goes, or straight across to a trail on the other side.
        private void Mouth(int road, int from, float wear)
        {
            TrailCorners(tiles[road], out var W, out var S, out var E, out var N);
            var arms = map.GetNetworkEdges(road);
            int count = TerrainMap.CountEdges(arms);
            for (int to = 0; to < 4; to++) {
                if (to == from || (arms & Sides[to]) == 0) continue;
                int next = Beyond(road, to);
                bool fade = map.IsRoadTile(next);
                if (!fade && to < from) continue; // Two trails that meet here share one set of tracks.
                TrackPair(road, from, to, wear, fade ? wear : map.GetSkidTrailWear(next), count - 1, fade, W, S, E, N);
            }
        }

        /// <summary>
        /// All tracks from the middle of side <paramref name="a"/> to side <paramref name="b"/> (-1: they end in the tile).
        /// Where a track crosses a side depends on that side alone, so it runs on in the next tile.
        /// </summary>
        private void TrackPair(int id, int a, int b, float wearA, float wearB, int overlap, bool fade, Vector3 W, Vector3 S, Vector3 E, Vector3 N) =>
            Draped(tiles[id], W, S, E, N, () => FlatTrackPair(id, a, b, wearA, wearB, overlap, fade, W, S, E, N));

        private void FlatTrackPair(int id, int a, int b, float wearA, float wearB, int overlap, bool fade, Vector3 W, Vector3 S, Vector3 E, Vector3 N)
        {
            const int Steps = 12;
            float gauge = RutGaugeFraction(SkidTrailTrackWidthWorld, Math.Min(DistXY(W, S), DistXY(W, N)));
            bool route = !map.IsRoadTile(id);
            float worn = Math.Max(wearA, wearB);
            // What the skidders drag scours a smooth furrow between the wheels, with the grooves of the single tails in it.
            float dragged = map.GetSkidTrailDrag(route ? id : Beyond(id, a));
            if (dragged > .01f) {
                float bare = 255 * MathF.Sqrt(dragged);
                foreach (float half in new[] { 1.1f, .6f }) Ribbon(0, 0, gauge * half, Color.FromArgb(146, 112, 74), _ => bare, false);
                foreach (float tail in new[] { -.42f, .04f, .46f }) Ribbon(0, tail * gauge, .016f, Color.FromArgb(82, 60, 38), _ => bare * .8f, false);
            }
            if (worn > .3f) Ribbon(0, 0, .3f, Color.FromArgb(116, 90, 58), wear => 120 * Math.Clamp((wear - .3f) / .6f, 0, 1), false);
            for (int track = 0; track < TrackWear.Length; track++) {
                int k = track;
                if (worn <= TrackWear[k]) break;
                var soil = Color.FromArgb(98 - 5 * k, 76 - 4 * k, 48 - 2 * k);
                foreach (float side in new[] { -gauge, gauge })
                    Ribbon(k, side, .034f, soil, wear => 215 * TrackStrength(k, wear), true);
            }
            if (route && worn < .16f && dragged <= .01f)
                for (int i = 0; i < 3; i++) Dash((i + .3f) / 3, (i + .7f) / 3, 220 * (1 - worn / .16f));

            Vector3 At(float t, int track, float across)
            {
                float offA = Wander(id, a, track), offB = b < 0 ? 0 : Wander(id, b, track), s = t * t * (3 - 2 * t);
                if (b < 0 || (a + 2) % 4 == b) {
                    float lateral = offA + (offB - offA) * s + across, depth = b < 0 ? t * .7f : t;
                    var (u, v) = a switch { 0 => (.5f + lateral, depth), 1 => (1 - depth, .5f + lateral), 2 => (.5f + lateral, 1 - depth), _ => (depth, .5f + lateral) };
                    return TileUV(W, S, E, N, u, v);
                }
                // A quarter turn about the corner between the two sides.
                float cu = a == 1 || b == 1 ? 1 : 0, cv = a == 2 || b == 2 ? 1 : 0;
                float Radius(int edge, float off) => .5f + (edge % 2 == 0 ? cu : cv) switch { 0 => off, _ => -off };
                float radius = Radius(a, offA) + (Radius(b, offB) - Radius(a, offA)) * s + across;
                var (sin, cos) = MathF.SinCos(t * MathF.PI / 2);
                var (alongU, alongV) = a % 2 == 0 ? (cos, sin) : (sin, cos);
                return TileUV(W, S, E, N, cu + (cu == 0 ? 1 : -1) * radius * alongU, cv + (cv == 0 ? 1 : -1) * radius * alongV);
            }
            void Ribbon(int track, float side, float width, Color colour, Func<float, float> strength, bool tread)
            {
                for (int i = 0; i < Steps; i++) {
                    float t0 = (float)i / Steps, t1 = (i + 1f) / Steps, lug = tread && i % 2 == 1 ? .8f : 1;
                    var c0 = Tone(t0); var c1 = Tone(t1); var clear = Color.FromArgb(0, colour);
                    Vector3 m0 = At(t0, track, side), m1 = At(t1, track, side);
                    foreach (float edge in new[] { -width, width }) {
                        Vector3 e0 = At(t0, track, side + edge), e1 = At(t1, track, side + edge), lift = new(0, 0, .02f);
                        DynamicPrimitiveBatch.Color4(clear); DynamicPrimitiveBatch.Vertex3(e0 + lift);
                        DynamicPrimitiveBatch.Color4(c0); DynamicPrimitiveBatch.Vertex3(m0 + lift);
                        DynamicPrimitiveBatch.Color4(c1); DynamicPrimitiveBatch.Vertex3(m1 + lift);
                        DynamicPrimitiveBatch.Color4(clear); DynamicPrimitiveBatch.Vertex3(e1 + lift);
                    }
                    Color Tone(float t)
                    {
                        float alpha = strength(wearA + (wearB - wearA) * t) / 255 * lug;
                        if (fade) alpha *= 1 - t * t;
                        // Branches lie on each other at a side: together they are as dark there as the single track beyond.
                        float share = 1f / overlap;
                        alpha = 1 - MathF.Pow(1 - alpha, share + (1 - share) * MathF.Sin(t * MathF.PI));
                        return Color.FromArgb((int)(255 * alpha), colour);
                    }
                }
            }
            void Dash(float from, float to, float alpha)
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb((int)alpha, 232, 220, 160));
                float middle = (from + to) / 2;
                Quad(At(from, 0, -.03f), At(from, 0, .03f), At(middle, 0, .03f), At(middle, 0, -.03f));
                Quad(At(middle, 0, -.03f), At(middle, 0, .03f), At(to, 0, .03f), At(to, 0, -.03f));
            }
        }

        /// <summary>How far a track passes from the middle of a tile's side, the same seen from both tiles.</summary>
        internal float Wander(int id, int side, int track)
        {
            if (side is 1 or 2) { id = Beyond(id, side); side = (side + 2) % 4; }
            uint hash = (uint)(id * 73856093) ^ (uint)((side + 1) * 19349663) ^ (uint)((track + 1) * 83492791);
            hash = (hash ^ hash >> 13) * 1274126177; hash ^= hash >> 16;
            return ((hash & 1023) / 511.5f - 1) * (track == 0 ? .02f : .06f + .025f * track);
        }

        /// <summary>While a felling tool is in hand the marked trails show in the plan colour, like the stroke that made them.</summary>
        internal bool HighlightSkidTrails;

        internal void DrawSkidTrailHighlight()
        {
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            var colour = Color.FromArgb(170, SelectionStyle.Sand);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                foreach (int id in map.SkidTrailTiles) DrawRuts(tiles[id], map.GetNetworkEdges(id), colour, .05f);
            });
        }

        private void DrawSkidTrailPreview()
        {
            if (previewTiles.Count == 0) return;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                foreach (TerrainMap.RoadPlanStep step in previewTiles)
                {
                    if (previewCanal) {
                        DrawRuts(tiles[step.TileId], step.Edges, Color.FromArgb(220, canalValid ? CanalPreviewWater : SelectionStyle.Clay), 0.08f);
                        continue;
                    }
                    bool ok = !previewRemove && map.CanCarrySkidTrail(step.TileId);
                    if (previewRemove && !map.IsSkidTrail(step.TileId)) continue;
                    if (!ok && !previewRemove && roads.Has(step.TileId)) continue; // crossing a road is fine, nothing to draw
                    var colour = Color.FromArgb(200, SelectionStyle.Plan(ok, previewRemove));
                    DrawRuts(tiles[step.TileId], step.Edges | map.GetSkidTrailEdges(step.TileId), colour, 0.05f);
                }
            });
        }

        // Two ruts per connected edge, from the tile centre to the edge midpoint, a wheel track apart.
        private void DrawRuts(Tile tile, RoadEdge edges, Color colour, float widthFraction)
        {
            TrailCorners(tile, out Vector3 W, out Vector3 S, out Vector3 E, out Vector3 N);
            Draped(tile, W, S, E, N, () => DrawRuts(edges, colour, widthFraction, SkidTrailTrackWidthWorld, W, S, E, N));
        }

        /// <summary>Wheel ruts over any surface quad: skid trails on the ground, worn unbound roads on their footprint.</summary>
        private void DrawRuts(RoadEdge edges, Color colour, float widthFraction, float trackWidthWorld, Vector3 W, Vector3 S, Vector3 E, Vector3 N)
        {
            if (edges == RoadEdge.None) edges = RoadEdge.WS | RoadEdge.EN;
            DynamicPrimitiveBatch.Color4(colour);
            void Arm(float eu, float ev, bool through = false)
            {
                // (eu, ev) is the edge midpoint in tile (u, v) coordinates; ruts run parallel to centre → edge.
                float du = eu - 0.5f, dv = ev - 0.5f;
                float pu = -dv * 2, pv = du * 2;      // unit perpendicular in tile coordinates
                float gauge = RutGaugeFraction(trackWidthWorld, pu != 0 ? DistXY(W, S) : DistXY(W, N));
                foreach (float side in new[] { -gauge, gauge })
                {
                    float w = widthFraction * 0.5f;
                    float a0u = 0.5f + pu * (side - w), a0v = 0.5f + pv * (side - w);
                    float a1u = 0.5f + pu * (side + w), a1v = 0.5f + pv * (side + w);
                    // A straight track is a single quad so its translucent centre is never drawn twice.
                    float back = through ? .5f : gauge + w;
                    Quad(TileUV(W, S, E, N, a0u - du * 2 * back, a0v - dv * 2 * back), TileUV(W, S, E, N, a1u - du * 2 * back, a1v - dv * 2 * back),
                        TileUV(W, S, E, N, a1u + du, a1v + dv), TileUV(W, S, E, N, a0u + du, a0v + dv));
                }
            }
            // Quarter arcs round a tile corner: how a trail turns left or right, in a bend or at a junction.
            void Arc(float startDeg)
            {
                float cu = startDeg < 90f ? 0f : startDeg < 270f ? 1f : 0f;
                float cv = startDeg < 180f ? 0f : 1f;
                float w = widthFraction * 0.5f;
                float gauge = RutGaugeFraction(trackWidthWorld, Math.Min(DistXY(W, S), DistXY(W, N)));
                const int Segments = 8;
                foreach (float side in new[] { -gauge, gauge })
                {
                    float inner = 0.5f + side - w, outer = 0.5f + side + w;
                    for (int i = 0; i < Segments; i++)
                    {
                        float a0 = MathHelper.DegreesToRadians(startDeg + 90f * i / Segments);
                        float a1 = MathHelper.DegreesToRadians(startDeg + 90f * (i + 1) / Segments);
                        Quad(TileUV(W, S, E, N, cu + inner * MathF.Cos(a0), cv + inner * MathF.Sin(a0)),
                            TileUV(W, S, E, N, cu + outer * MathF.Cos(a0), cv + outer * MathF.Sin(a0)),
                            TileUV(W, S, E, N, cu + outer * MathF.Cos(a1), cv + outer * MathF.Sin(a1)),
                            TileUV(W, S, E, N, cu + inner * MathF.Cos(a1), cv + inner * MathF.Sin(a1)));
                    }
                }
            }
            bool ws = (edges & RoadEdge.WS) != 0, se = (edges & RoadEdge.SE) != 0, en = (edges & RoadEdge.EN) != 0, nw = (edges & RoadEdge.NW) != 0;
            int count = TerrainMap.CountEdges(edges);
            if (count == 1)
            {
                // A dead end: the ruts run in to the tile centre.
                if (ws) Arm(0.5f, 0f); if (se) Arm(1f, 0.5f); if (en) Arm(0.5f, 1f); if (nw) Arm(0f, 0.5f);
                return;
            }
            // Straight through where two opposite edges meet …
            if (ws && en) Arm(.5f, 0f, through: true);
            if (se && nw) Arm(1f, .5f, through: true);
            // … and an arc for every turn a vehicle can take: a bend, or each branch of a junction off the through line.
            bool Turn(bool a, bool b, bool aOpposite, bool bOpposite) => a && b && (count == 2 || count == 4 || !aOpposite || !bOpposite);
            if (Turn(nw, ws, se, en)) Arc(0f);    // W corner
            if (Turn(ws, se, en, nw)) Arc(90f);   // S corner
            if (Turn(se, en, nw, ws)) Arc(180f);  // E corner
            if (Turn(en, nw, ws, se)) Arc(270f);  // N corner
        }

        private static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 lift = new(0, 0, 0.02f);
            DynamicPrimitiveBatch.Vertex3(a + lift); DynamicPrimitiveBatch.Vertex3(b + lift);
            DynamicPrimitiveBatch.Vertex3(c + lift); DynamicPrimitiveBatch.Vertex3(d + lift);
        }

        // The trail lies on the natural ground (it is no built surface).
        private void TrailCorners(Tile t, out Vector3 W, out Vector3 S, out Vector3 E, out Vector3 N)
        {
            map.GetTrailSurfaceCorners(t.Id, out W, out S, out E, out N);
        }
    }
}
