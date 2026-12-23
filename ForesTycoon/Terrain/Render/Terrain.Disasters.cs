using System;
using System.Drawing;
using OpenTK.Mathematics;
using ForesTycoon.Ecology;

namespace ForesTycoon
{
    // Natural disturbances on the diorama: charred ground (flames, smoke and dust are GPU particles, see
    // OpenGlParticleRenderer), insect swarms over
    // defoliated crowns and the fire trucks. Windthrown trees lie down in the forest shader (dead-wood fall), and
    // defoliated crowns brown through the per-tree health the forest material already reads.
    partial class Terrain
    {
        // A developed fire climbs into the crowns (crown fire), so flames reach the canopy top and smoke rises above it.
        private const float SwarmMetres = 32, TruckLengthMetres = 9, TruckWidthMetres = 2.6f, TruckHeightMetres = 3.2f;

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
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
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
            });
            // Solid, unlike the rest: its far side must not show through.
            using (RenderDevice.CreateStateScope().DepthWrite(true))
            {
                ForestMachineRenderer.SetKind(SurfaceKind.Vehicle);
                DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => { foreach (var truck in disasters.Trucks) Truck(truck, WorldScale.RoadMetre, time); });
                ForestMachineRenderer.SetKind(SurfaceKind.Plain);
            }
            DisasterElementsDrawn = disasters.Fires.Count + swarms + disasters.Trucks.Count;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Lines, () => {
                DynamicPrimitiveBatch.Color4(Color.FromArgb(200, 176, 214, 240));
                foreach (var truck in disasters.Trucks) {
                    if (truck.Phase != FireTruckPhase.Fighting || truck.Water <= 0 || truck.Target < 0) continue;
                    if (!map.TryGetTileCenter(truck.Tile, out var from) || !map.TryGetTileCenter(truck.Target, out var to)) continue;
                    from.Z += TruckHeightMetres * WorldScale.RoadMetre;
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

        private readonly System.Collections.Generic.List<(int Tile, float Age)> particleFalls = new();

        /// <summary>The visible tile with living trees nearest the middle of the view, or -1 (test buttons).</summary>
        internal int VisibleForestTileNearestCentre(ForestSystem forest)
        {
            GetVisibleWeatherBounds(out var min, out var max);
            var middle = (min + max) / 2;
            int best = -1; float bestDistance = float.MaxValue;
            foreach (Tile tile in visibleTiles) {
                if (forest.LivingTreesOn(tile.Id) == 0) continue;
                float distance = (new Vector2((tile.W.xPos + tile.E.xPos) / 2f, (tile.W.yPos + tile.E.yPos) / 2f) - middle).LengthSquared;
                if (distance < bestDistance) { bestDistance = distance; best = tile.Id; }
            }
            return best;
        }

        /// <summary>Flame, smoke, ember and dust emitters of the disturbances for the GPU particle pass.</summary>
        internal void CollectDisturbanceParticles(DisasterSystem disasters, int calendarSpeed, Vector3 focus, System.Collections.Generic.List<ParticleSource> into)
        {
            into.Clear();
            if (disasters == null) return;
            particleFalls.Clear();
            foreach (var (tile, step) in disasters.RecentFalls)
                particleFalls.Add((tile, (float)((disasters.CurrentStep - step) * DisasterSystem.StepSeconds / calendarSpeed)));
            ParticleSourceCollector.Collect(disasters.Fires, particleFalls,
                id => map.TryGetTileCenter(id, out var centre) ? (centre, TileSpan(id)) : null, focus, into);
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

        /// <summary>Place and heading between two tiles of a path; bends are rounded from one tile edge to the next.</summary>
        private (Vector3 At, Vector3 Heading) Along(int[] path, int index, float progress)
        {
            Vector3 Centre(int i) => map.TryGetTileCenter(path[Math.Clamp(i, 0, path.Length - 1)], out var c) ? c : Vector3.Zero;
            int bend = progress < .5f ? index : index + 1;
            float t = progress < .5f ? progress + .5f : progress - .5f;
            var middle = Centre(bend);
            // At either end of the path the missing neighbour is the mirror image of the other one.
            var before = bend > 0 ? Centre(bend - 1) : 2 * middle - Centre(bend + 1);
            var after = bend < path.Length - 1 ? Centre(bend + 1) : 2 * middle - Centre(bend - 1);
            Vector3 a = (before + middle) * .5f, b = (middle + after) * .5f;
            var heading = Vector3.Lerp(middle - a, b - middle, t);
            return (Vector3.Lerp(Vector3.Lerp(a, middle, t), Vector3.Lerp(middle, b, t), t),
                heading.LengthSquared > 1e-6f ? heading.Normalized() : Vector3.UnitX);
        }

        private void Truck(FireTruck truck, float metre, float time)
        {
            if (!map.TryGetTileCenter(truck.Tile, out var position)) return;
            var heading = Vector3.UnitX;
            bool moving = truck.Phase is FireTruckPhase.Driving or FireTruckPhase.Returning && truck.PathIndex < truck.Path.Length - 1;
            if (moving) {
                var way = Along(truck.Path, truck.PathIndex, (float)Math.Clamp(truck.Progress, 0, 1));
                position = way.At; heading = way.Heading;
            }
            var frame = new Matrix4(new Vector4(heading * (TruckLengthMetres * metre * .5f), 0),
                new Vector4(new Vector3(-heading.Y, heading.X, 0).Normalized() * (TruckWidthMetres * metre * .5f), 0),
                new Vector4(0, 0, TruckHeightMetres * metre, 0), new Vector4(position, 1));
            ModelParts.Put(frame, "fire-truck", "body");
            // The light on top blinks on the way to a fire.
            bool lit = truck.Phase == FireTruckPhase.Driving && (int)(time * 3) % 2 == 0;
            ModelParts.Put(frame, "fire-truck", "lamp", lit ? Color.FromArgb(70, 140, 255) : Color.FromArgb(48, 72, 112));
        }
    }
}
