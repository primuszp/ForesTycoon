using System;
using System.Drawing;
using OpenTK.Mathematics;
using ForesTycoon.Ecology;

namespace ForesTycoon
{
    // Natural disturbances on the diorama: charred ground, flames and smoke over burning stands, insect swarms over
    // defoliated crowns and the fire trucks. Windthrown trees lie down in the forest shader (dead-wood fall), and
    // defoliated crowns brown through the per-tree health the forest material already reads.
    partial class Terrain
    {
        // A developed fire climbs into the crowns (crown fire), so flames reach the canopy top and smoke rises above it.
        private const float FlameMetres = 30, SmokeMetres = 34, SwarmMetres = 32, TruckLengthMetres = 9, TruckWidthMetres = 2.6f, TruckHeightMetres = 3.2f;

        /// <summary>Burning and burnt tiles as a charcoal decal; it fades back to soil over the scorch recovery years.</summary>
        internal void DrawScorchedGround(DisasterSystem disasters, double year, double fadeYears)
        {
            if (disasters == null || disasters.Scorched.Count + disasters.Fires.Count == 0) return;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            DynamicPrimitiveBatch.Draw(TileFillTopology, () => {
                foreach (var (id, burnt) in disasters.Scorched) {
                    float fade = (float)Math.Clamp(1 - (year - burnt) / Math.Max(1e-3, fadeYears), 0, 1);
                    DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(210 * fade), 31, 26, 22));
                    TileQuad(tiles[id]);
                }
                foreach (var (id, fire) in disasters.Fires) {
                    DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(70 + 140 * fire.Burned), 52, 28, 18));
                    TileQuad(tiles[id]);
                }
            });
        }

        /// <summary>Flames, smoke, swarms and fire trucks. <paramref name="seconds"/> animates them; it is presentation time only.</summary>
        /// <summary>Burning tiles, swarming tiles and trucks drawn by the last <see cref="DrawDisasterEffects"/>.</summary>
        internal int DisasterElementsDrawn { get; private set; }

        internal void DrawDisasterEffects(DisasterSystem disasters, double seconds, double yearFraction)
        {
            DisasterElementsDrawn = 0;
            if (disasters == null) return;
            int swarms = 0;
            float metre = WorldScale.MetresToWorld, time = (float)seconds;
            bool summer = yearFraction % 1 is > .3 and < .7;
            using var state = RenderDevice.CreateStateScope().AlphaBlend().DepthWrite(false);
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Triangles, () => {
                foreach (var (id, fire) in disasters.Fires) {
                    if (!map.TryGetTileCenter(id, out var centre)) continue;
                    float spread = TileSpan(id) * .42f;
                    for (int i = 0; i < 7; i++) {
                        var at = centre + Jitter(id, i, spread);
                        float flicker = .7f + .3f * MathF.Sin(time * (7 + i) + id * 1.7f + i);
                        float height = FlameMetres * metre * (.35f + .65f * fire.Intensity) * flicker;
                        float half = height * .28f;
                        Flame(at, half, height, i);
                    }
                }
            });
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                foreach (var (id, fire) in disasters.Fires) {
                    if (!map.TryGetTileCenter(id, out var centre)) continue;
                    var drift = new Vector3(MathF.Cos(ForestTreeSites.PrevailingWindAngle), MathF.Sin(ForestTreeSites.PrevailingWindAngle), 0);
                    for (int i = 0; i < 5; i++) {
                        float phase = (time * .18f + i / 5f + id * .37f) % 1;
                        float rise = SmokeMetres * metre * (1 + 2.5f * phase) * (.5f + .5f * fire.Intensity);
                        float size = (4 + 10 * phase) * metre;
                        var at = centre + Jitter(id, 20 + i, TileSpan(id) * .3f) + new Vector3(0, 0, rise) + drift * (rise * .6f);
                        DynamicPrimitiveBatch.Color4(Color.FromArgb((int)(120 * (1 - phase) * fire.Intensity), 74, 70, 66));
                        Billboard(at, size);
                    }
                }
                if (summer)
                    foreach (var (id, pest) in PestTiles(disasters)) {
                        if (!map.TryGetTileCenter(id, out var centre)) continue;
                        bool beetle = pest == PestKind.BarkBeetle; swarms++;
                        DynamicPrimitiveBatch.Color4(beetle ? Color.FromArgb(220, 46, 30, 20) : Color.FromArgb(200, 150, 124, 86));
                        float span = TileSpan(id) * .4f, mote = (beetle ? .6f : .9f) * metre;
                        for (int i = 0; i < 28; i++) {
                            float orbit = time * (1.1f + (i % 5) * .23f) + i * 2.399f;
                            var at = centre + Jitter(id, 40 + i, span) + new Vector3(MathF.Cos(orbit), MathF.Sin(orbit * 1.3f), 0) * span * .25f
                                + new Vector3(0, 0, SwarmMetres * metre * (.8f + .4f * MathF.Sin(orbit * .7f)));
                            Billboard(at, mote);
                        }
                    }
                foreach (var truck in disasters.Trucks) Truck(truck, metre, time);
            });
            DisasterElementsDrawn = disasters.Fires.Count + swarms + disasters.Trucks.Count;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () => {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(200, 176, 214, 240));
                foreach (var truck in disasters.Trucks) {
                    if (truck.Phase != FireTruckPhase.Fighting || truck.Water <= 0 || truck.Target < 0) continue;
                    if (!map.TryGetTileCenter(truck.Tile, out var from) || !map.TryGetTileCenter(truck.Target, out var to)) continue;
                    from.Z += TruckHeightMetres * metre;
                    // A water jet as an arc: the parabola peaks a third of the span above the line between nozzle and fire.
                    Vector3 last = from;
                    for (int s = 1; s <= 12; s++) {
                        float t = s / 12f;
                        var point = Vector3.Lerp(from, to, t) + new Vector3(0, 0, 4 * t * (1 - t) * (to - from).Length / 3);
                        DynamicPrimitiveBatch.Vertex3(last); DynamicPrimitiveBatch.Vertex3(point); last = point;
                    }
                }
            });
        }

        private static System.Collections.Generic.IEnumerable<(int Tile, PestKind Kind)> PestTiles(DisasterSystem disasters)
        {
            foreach (int tile in disasters.OutbreakTiles()) yield return (tile, disasters.PestAt(tile));
        }

        private float TileSpan(int id)
        {
            var t = tiles[id];
            return MathF.Max(1, MathF.Abs(t.E.xPos - t.W.xPos) + MathF.Abs(t.E.yPos - t.W.yPos)) * .5f;
        }

        private static Vector3 Jitter(int tile, int index, float span)
        {
            uint h = unchecked((uint)tile * 0x9E3779B9u ^ (uint)index * 0x85EBCA6Bu); h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12;
            return new Vector3(((h & 0xFFFF) / 65535f - .5f) * 2 * span, ((h >> 16) / 65535f - .5f) * 2 * span, 0);
        }

        private static void Flame(Vector3 at, float half, float height, int seed)
        {
            // Two crossed triangles, a hot yellow core inside an orange tongue.
            for (int layer = 0; layer < 2; layer++) {
                float h = layer == 0 ? height : height * .55f, w = layer == 0 ? half : half * .5f;
                var colour = layer == 0 ? Color.FromArgb(210, 236, 112, 34) : Color.FromArgb(230, 255, 214, 92);
                for (int plane = 0; plane < 2; plane++) {
                    var side = plane == 0 ? new Vector3(w, 0, 0) : new Vector3(0, w, 0);
                    DynamicPrimitiveBatch.Color4(colour);
                    DynamicPrimitiveBatch.Vertex3(at - side); DynamicPrimitiveBatch.Vertex3(at + side);
                    DynamicPrimitiveBatch.Color4(Color.FromArgb(0, colour));
                    DynamicPrimitiveBatch.Vertex3(at + new Vector3(0, 0, h) + side * .15f * MathF.Sin(seed));
                }
            }
        }

        private static void Billboard(Vector3 at, float size)
        {
            // Two crossed vertical squares read as a puff from every map angle.
            for (int plane = 0; plane < 2; plane++) {
                var side = plane == 0 ? new Vector3(size, 0, 0) : new Vector3(0, size, 0);
                var up = new Vector3(0, 0, size);
                DynamicPrimitiveBatch.Vertex3(at - side - up); DynamicPrimitiveBatch.Vertex3(at + side - up);
                DynamicPrimitiveBatch.Vertex3(at + side + up); DynamicPrimitiveBatch.Vertex3(at - side + up);
            }
        }

        private void Truck(FireTruck truck, float metre, float time)
        {
            if (!map.TryGetTileCenter(truck.Tile, out var position)) return;
            var heading = Vector3.UnitX;
            bool moving = truck.Phase is FireTruckPhase.Driving or FireTruckPhase.Returning && truck.PathIndex < truck.Path.Length - 1;
            if (moving && map.TryGetTileCenter(truck.Path[truck.PathIndex + 1], out var next)) {
                float progress = (float)Math.Clamp(truck.Progress, 0, 1);
                heading = next - position; position = Vector3.Lerp(position, next, progress);
                if (heading.LengthSquared > 1e-6f) heading = heading.Normalized();
            }
            var right = new Vector3(-heading.Y, heading.X, 0);
            var forward = heading * (TruckLengthMetres * metre * .5f);
            right *= TruckWidthMetres * metre * .5f;
            float height = TruckHeightMetres * metre;
            Box(position, forward, right, height, Color.FromArgb(255, 196, 36, 30));
            // The cab's white stripe and the blue light on top, blinking on the way to a fire.
            Box(position + forward * .7f + new Vector3(0, 0, height * .55f), forward * .25f, right * 1.01f, height * .2f, Color.FromArgb(255, 236, 232, 224));
            if (truck.Phase == FireTruckPhase.Driving && (int)(time * 3) % 2 == 0)
                Box(position + new Vector3(0, 0, height), forward * .12f, right * .3f, height * .18f, Color.FromArgb(255, 70, 140, 255));
        }

        private static void Box(Vector3 bottom, Vector3 forward, Vector3 right, float height, Color colour)
        {
            var up = new Vector3(0, 0, height);
            Vector3 a = bottom - forward - right, b = bottom + forward - right, c = bottom + forward + right, d = bottom - forward + right;
            DynamicPrimitiveBatch.Color4(colour);
            Quad(a + up, b + up, c + up, d + up);
            DynamicPrimitiveBatch.Color4(Color.FromArgb(colour.A, colour.R * 3 / 4, colour.G * 3 / 4, colour.B * 3 / 4));
            Quad(a, b, b + up, a + up); Quad(b, c, c + up, b + up); Quad(c, d, d + up, c + up); Quad(d, a, a + up, d + up);
            static void Quad(Vector3 p, Vector3 q, Vector3 r, Vector3 s)
            {
                DynamicPrimitiveBatch.Vertex3(p); DynamicPrimitiveBatch.Vertex3(q); DynamicPrimitiveBatch.Vertex3(r); DynamicPrimitiveBatch.Vertex3(s);
            }
        }
    }
}
