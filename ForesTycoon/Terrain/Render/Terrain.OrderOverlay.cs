using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    internal enum OrderTargetState { Pending, Valid, Invalid }

    /// <summary>
    /// What the order tool shows on the ground: the tiles it may pick, the tile under the cursor (green if it is a
    /// valid pick, red if not), and routes — the preview of the order being given and the routes of vehicles at work.
    /// </summary>
    internal sealed class OrderOverlay
    {
        internal readonly List<int> Candidates = new();
        internal int Hover = -1;
        internal OrderTargetState HoverState;
        internal readonly List<(int[] Tiles, Color Colour, bool Strong)> Routes = new();
        internal RailPlan RailPreview;
        internal bool Network;
        internal uint[] RoadPlan;
        internal readonly Dictionary<(int From, int To), bool> Flow = new();
        internal readonly HashSet<int> Bays = new(), Blocked = new();
        internal readonly Dictionary<int, int> Queue = new();
        internal void Clear()
        {
            Candidates.Clear(); Hover = -1; Routes.Clear();
            RailPreview = null; Network = false; RoadPlan = null; Flow.Clear(); Bays.Clear(); Queue.Clear(); Blocked.Clear();
        }
    }

    partial class Terrain
    {
        internal OrderOverlay Orders { get; } = new();

        /// <summary>A compacted gravel apron with a softer shoulder. The stakes and timber show its working state.</summary>
        internal void DrawStackSites(ForestryLogistics logistics, TimberInventory inventory = null)
        {
            if (logistics == null || (inventory?.Stacks.Count ?? logistics.Stacks.Count) == 0) return;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                if (inventory != null) foreach (int tile in inventory.Stacks.Keys) Apron(tile);
                else foreach (var stack in logistics.Stacks) Apron(stack.Tile);
                void Apron(int id) {
                    Tile tile = tiles[id];
                    DynamicPrimitiveBatch.Color4(Color.FromArgb(90, 141, 123, 91));
                    Frame(tile, .045f, .045f);
                    DynamicPrimitiveBatch.Color4(Color.FromArgb(205, 170, 153, 120));
                    InsetQuad(tile, .09f, .04f);
                }
            });
        }

        internal void DrawOrderOverlay(double time)
        {
            var o = Orders;
            // Planned roads can cross standing timber. Keep their translucent preview above the canopy.
            if (o.RoadPlan != null)
                using (RenderDevice.CreateStateScope().Disable(RenderCapability.DepthTest)) DrawTileOverlay(o.RoadPlan);
            if (o.Candidates.Count == 0 && o.Hover < 0 && o.Routes.Count == 0 && o.Flow.Count == 0 && o.Bays.Count == 0) return;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            if (o.Flow.Count > 0 || o.Bays.Count > 0) DrawTraffic(o);
            float pulse = 0.55f + 0.45f * MathF.Sin((float)time * 4f);
            if (o.Candidates.Count > 0)
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                {
                    DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(150 * pulse), 255, 236, 140));
                    foreach (int id in o.Candidates) Frame(tiles[id], 0.02f, 0.07f);
                });
            if (o.Hover >= 0 && o.Hover < tiles.Length)
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
                {
                    var tile = tiles[o.Hover];
                    if (o.HoverState == OrderTargetState.Pending) {
                        DynamicPrimitiveBatch.Color4(SelectionStyle.Sand);
                        Frame(tile, .12f, .04f);
                    } else {
                        var colour = SelectionStyle.Plan(o.HoverState == OrderTargetState.Valid);
                        DynamicPrimitiveBatch.Color4(SelectionStyle.Fill(colour, 85));
                        InsetQuad(tile, .02f, .035f);
                        DynamicPrimitiveBatch.Color4(colour);
                        Frame(tile, .02f, .055f);
                    }
                });
            foreach (var (route, colour, strong) in o.Routes) {
                if (o.RailPreview != null && route == o.RailPreview.Tiles) DrawGhostTrack(route, o.RailPreview.Problem == null);
                else DrawRoute(route, colour, strong, time);
            }
        }

        /// <summary>
        /// The planned railway as a see-through track, as the road tool shows a ghost road: bed, sleepers and two rails
        /// along the curve the train will run, red when the section cannot be built.
        /// </summary>
        private void DrawGhostTrack(int[] route, bool valid)
        {
            if (route.Length < 2) return;
            var points = SmoothRoute(route);
            // The track's measures are in tiles (RailwayTrack scales its cross-section by the tile).
            float g = RailwayTrack.HalfGauge * Math.Min(tileSizeH, tileSizeV);
            Color bed = valid ? Color.FromArgb(165, 150, 141, 124) : Color.FromArgb(165, 196, 98, 82);
            Color sleeper = valid ? Color.FromArgb(205, 98, 72, 50) : Color.FromArgb(170, 120, 60, 50);
            Color rail = valid ? Color.FromArgb(235, 218, 220, 224) : Color.FromArgb(235, 244, 176, 164);
            using var overCanopy = RenderDevice.CreateStateScope().Disable(RenderCapability.DepthTest);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                Vector3 Side(int i)
                {
                    Vector3 d = points[Math.Min(i + 1, points.Length - 1)] - points[Math.Max(i - 1, 0)];
                    float l = d.Xy.Length;
                    return l < 1e-5f ? Vector3.Zero : new Vector3(-d.Y, d.X, 0) / l;
                }
                Ribbon(0, g * 2.5f, bed);
                DynamicPrimitiveBatch.Color4(sleeper);
                float spacing = g * 1.9f, next = spacing * .5f, travelled = 0;
                for (int i = 1; i < points.Length; i++)
                {
                    Vector3 a = points[i - 1], b = points[i];
                    float length = (b - a).Xy.Length;
                    if (length < 1e-6f) continue;
                    Vector3 along = new Vector3(b.X - a.X, b.Y - a.Y, 0) / length;
                    while (next <= travelled + length)
                    {
                        float t = (next - travelled) / length;
                        Vector3 p = Vector3.Lerp(a, b, t), s = Vector3.Lerp(Side(i - 1), Side(i), t);
                        if (s.LengthSquared > 1e-8f) s.Normalize();
                        Vector3 across = s * g * 1.55f, width = along * g * .28f;
                        DynamicPrimitiveBatch.Vertex3(p - across - width); DynamicPrimitiveBatch.Vertex3(p + across - width);
                        DynamicPrimitiveBatch.Vertex3(p + across + width); DynamicPrimitiveBatch.Vertex3(p - across + width);
                        next += spacing;
                    }
                    travelled += length;
                }
                Ribbon(g, g * .15f, rail);
                Ribbon(-g, g * .15f, rail);

                void Ribbon(float offset, float half, Color colour)
                {
                    DynamicPrimitiveBatch.Color4(colour);
                    for (int i = 1; i < points.Length; i++)
                    {
                        Vector3 sa = Side(i - 1), sb = Side(i);
                        Vector3 a = points[i - 1] + sa * offset, b = points[i] + sb * offset;
                        DynamicPrimitiveBatch.Vertex3(a - sa * half); DynamicPrimitiveBatch.Vertex3(b - sb * half);
                        DynamicPrimitiveBatch.Vertex3(b + sb * half); DynamicPrimitiveBatch.Vertex3(a + sa * half);
                    }
                }
            });
        }

        private void DrawTraffic(OrderOverlay o)
        {
            float size = Math.Min(tileSizeH, tileSizeV);
            Vector3 Centre(int id) {
                map.TryGetTileCenter(id, out var p);
                if (TryGetVisualDrivingSurface(p.X, p.Y, out float z)) p.Z = z;
                return p + Vector3.UnitZ * .15f;
            }
            // A translucent trace remains readable even under forest canopies.
            using (RenderDevice.CreateStateScope().Disable(RenderCapability.DepthTest))
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                    DynamicPrimitiveBatch.Color4(Color.FromArgb(110, 97, 234, 202));
                    foreach (var edge in o.Flow.Keys)
                        RoadArm(Centre(edge.From), Centre(edge.To), size * .057f);
                });
            // The network tint shares the road plane. Bias it toward the camera without
            // drawing it over passing vehicles or the canopy.
            using var offset = RenderDevice.CreateStateScope().PolygonOffset(-1, -1);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                if (o.Network) {
                    foreach (var t in VisibleNetwork.Roads)
                        RoadSurface(t, map.GetNetworkEdges(t.Id), .54f, Color.FromArgb(95, 29, 86, 90));
                }
                foreach (var (edge, selected) in o.Flow) {
                    var p = Centre(edge.From);
                    var d = Centre(edge.To) - p;
                    var side = new Vector3(-d.Y, d.X, 0);
                    var a = p + side * .14f;
                    var tip = a + d * .72f;
                    DynamicPrimitiveBatch.Color4(selected ? Color.FromArgb(206, 22, 204, 172) : Color.FromArgb(154, 87, 181, 200));
                    RoadArm(a, a + d, size * (selected ? .16f : .105f));
                    DynamicPrimitiveBatch.Color4(Color.FromArgb(240, 239, 255, 222));
                    RoadArm(tip, tip - d * .11f + side * .066f, size * .036f);
                    RoadArm(tip, tip - d * .11f - side * .066f, size * .036f);
                }
                DynamicPrimitiveBatch.Color4(Color.FromArgb(246, 255, 220, 127));
                foreach (int id in o.Bays) {
                    var p = Centre(id);
                    var last = p + Vector3.UnitX * (.4f * size);
                    for (int i = 1; i <= 20; i++) {
                        float angle = i * MathF.PI / 10;
                        var point = p + new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0) * (.4f * size);
                        RoadArm(last, point, size * .055f);
                        last = point;
                    }
                }
                DynamicPrimitiveBatch.Color4(Color.FromArgb(245, 255, 152, 49));
                foreach (int id in o.Queue.Keys) {
                    var p = Centre(id);
                    for (int i = -2; i <= 2; i++)
                        RoadArm(p + new Vector3(.13f * i - .10f, -.31f, .04f) * size,
                            p + new Vector3(.13f * i + .10f, .31f, .04f) * size, .075f * size);
                }
                DynamicPrimitiveBatch.Color4(SelectionStyle.Clay);
                foreach (int id in o.Blocked) Frame(tiles[id], .08f, .11f);
            });
        }

        /// <summary>
        /// The route as a smooth line: through the edge midpoints, bending inside each tile on a quadratic curve round its
        /// centre — the same rounded corner the vehicles drive.
        /// </summary>
        private Vector3[] SmoothRoute(int[] route)
        {
            var heights = Orders.RailPreview?.Tiles == route ? Orders.RailPreview.BedHeights : null;
            var centres = new Vector2[route.Length];
            for (int i = 0; i < route.Length; i++) { map.TryGetTileCenter(route[i], out Vector3 c); centres[i] = c.Xy; }
            const int Steps = 8;
            var points = new List<Vector3>(route.Length * Steps + 1);
            for (int k = 0; k < route.Length; k++)
            {
                Vector2 c = centres[k];
                var cell = tiles[route[k]];
                Vector2 entry = k > 0 ? (centres[k - 1] + c) * 0.5f : c;
                Vector2 exit = k + 1 < route.Length ? (centres[k + 1] + c) * 0.5f : c;
                for (int s = k == 0 ? 0 : 1; s <= Steps; s++)
                {
                    float t = s / (float)Steps;
                    Vector2 p = (1 - t) * (1 - t) * entry + 2 * t * (1 - t) * c + t * t * exit;
                    float z = heights != null
                        ? map.LockedSurfaceZ(cell, (p.X-cell.W.xPos)/tileSizeH, (p.Y-cell.W.yPos)/tileSizeV, heights)
                        : TryGetVisualDrivingSurface(p.X, p.Y, out float ground) ? ground : 0;
                    points.Add(new Vector3(p.X, p.Y, z + 0.12f));
                }
            }
            return points.ToArray();
        }

        // A rounded ribbon with dashes drifting toward the destination, and an arrowhead at its end.
        private void DrawRoute(int[] route, Color colour, bool strong, double time)
        {
            if (route == null || route.Length < 2) return;
            float width = Math.Min(tileSizeH, tileSizeV) * (strong ? 0.11f : 0.07f);
            var points = SmoothRoute(route);
            float alpha = strong ? 1f : 0.55f;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () =>
            {
                // Joined segments: each quad uses the averaged side direction at its ends, so bends have no gaps or notches.
                Vector3 Side(int i)
                {
                    Vector3 d = points[Math.Min(i + 1, points.Length - 1)] - points[Math.Max(i - 1, 0)];
                    float l = d.Xy.Length;
                    return l < 1e-5f ? Vector3.Zero : new Vector3(-d.Y, d.X, 0) / l * width * 0.5f;
                }
                float travelled = 0, tile = Math.Min(tileSizeH, tileSizeV);
                for (int i = 1; i < points.Length; i++)
                {
                    Vector3 a = points[i - 1], b = points[i];
                    float length = (b - a).Xy.Length;
                    // Dashes drift toward the destination: the route reads as a direction, not only a line.
                    float phase = (float)(((travelled + length * 0.5f) / tile * 2 - time * 0.8) % 1.0);
                    if (phase < 0) phase += 1;
                    float shade = phase < 0.5f ? 1f : 0.62f;
                    DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(220 * alpha), (int)(colour.R * shade), (int)(colour.G * shade), (int)(colour.B * shade)));
                    Vector3 sa = Side(i - 1), sb = Side(i);
                    DynamicPrimitiveBatch.Vertex3(a - sa); DynamicPrimitiveBatch.Vertex3(b - sb);
                    DynamicPrimitiveBatch.Vertex3(b + sb); DynamicPrimitiveBatch.Vertex3(a + sa);
                    travelled += length;
                }
            });
            // Arrowhead into the destination tile.
            Vector3 end = points[^1], from = points[^2];
            Vector3 dir = end - from; if (dir.Xy.LengthSquared < 1e-8f) return;
            dir = new Vector3(dir.X, dir.Y, 0).Normalized();
            Vector3 normal = new(-dir.Y, dir.X, 0);
            float size = width * 2.2f;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () =>
            {
                DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(240 * alpha), colour));
                Vector3 tip = end - dir * width * 0.5f;
                DynamicPrimitiveBatch.Vertex3(tip); DynamicPrimitiveBatch.Vertex3(tip - dir * size + normal * size * 0.6f);
                DynamicPrimitiveBatch.Vertex3(tip - dir * size - normal * size * 0.6f);
            });
        }

        // The tile's ground shrunk toward its centre by `inset` (of the tile), lifted a little.
        private void InsetQuad(Tile t, float inset, float lift)
        {
            Vector3 up = new(0, 0, lift);
            DynamicPrimitiveBatch.Vertex3(SelectionPoint(t.Id, inset, inset) + up);
            DynamicPrimitiveBatch.Vertex3(SelectionPoint(t.Id, 1 - inset, inset) + up);
            DynamicPrimitiveBatch.Vertex3(SelectionPoint(t.Id, 1 - inset, 1 - inset) + up);
            DynamicPrimitiveBatch.Vertex3(SelectionPoint(t.Id, inset, 1 - inset) + up);
        }

        // A frame band along the tile's edges: from `inset` to `inset + band` (fractions of the tile).
        private void Frame(Tile t, float inset, float band)
        {
            Vector3 up = new(0, 0, 0.04f);
            float a = inset, b = inset + band, c = 1 - inset - band, d = 1 - inset;
            void Q(float u0, float v0, float u1, float v1)
            {
                DynamicPrimitiveBatch.Vertex3(SelectionPoint(t.Id, u0, v0) + up); DynamicPrimitiveBatch.Vertex3(SelectionPoint(t.Id, u1, v0) + up);
                DynamicPrimitiveBatch.Vertex3(SelectionPoint(t.Id, u1, v1) + up); DynamicPrimitiveBatch.Vertex3(SelectionPoint(t.Id, u0, v1) + up);
            }
            Q(a, a, d, b); Q(a, c, d, d); Q(a, b, b, c); Q(c, b, d, c);
        }
    }
}
