using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>
    /// Boulders and cobbles of the diorama: river stones along water, rocks on slopes and on stony ground. They are part of
    /// a chunk's static terrain geometry, deterministic per tile and rebuilt with it, so they cost nothing per frame and follow
    /// terrain edits. Network tiles and their neighbours (stacks, landings), building plots and open water stay clear; a rock
    /// under a newly placed building disappears with the next occupancy change, so rocks never block or pierce construction.
    /// </summary>
    partial class Terrain
    {
        private static readonly Color RockLight = Color.FromArgb(168, 160, 146), RockDark = Color.FromArgb(118, 112, 102),
            RockMoss = Color.FromArgb(112, 126, 74), WetStone = Color.FromArgb(104, 102, 96);
        private const int RockPattern = 3, GravelPattern = 5;

        private bool groundDecor = true;
        /// <summary>Boulders, bank stones and wildflowers; switching it rebuilds the static ground.</summary>
        internal bool GroundDecor
        {
            get => groundDecor;
            set { if (groundDecor == value) return; groundDecor = value; InvalidateGround(); }
        }

        private void AppendChunkRocks(TerrainChunk chunk, List<Vertex> output)
        {
            if (!groundDecor) return;
            Span<int> next = stackalloc int[4];
            foreach (int id in chunk.TileIds)
            {
                Tile tile = tiles[id];
                if (map.IsNetworkTile(id) || map.IsWaterTile(id) || map.IsBuildingTile(id)) continue;
                int count = map.GetTileNeighbours(id, next);
                bool nearNetwork = false; int waterSide = -1;
                for (int i = 0; i < count; i++)
                {
                    if (map.IsNetworkTile(next[i])) nearNetwork = true;
                    if (waterSide < 0 && map.IsWaterTile(next[i])) waterSide = next[i];
                }
                if (nearNetwork) continue;
                var ground = GroundOf?.Invoke(id) ?? default;
                bool stony = ground.Pattern == RockPattern || ground.Pattern == GravelPattern
                    || ground.SteepPattern == RockPattern && ground.Steep > .3f;
                float slope = tile.Shape.IsPlanar ? 0 : 1;
                float roll = TreeRandom((uint)id, 9101);
                if (waterSide >= 0)
                {
                    // River and lake banks: a cluster of rounded cobbles on the water side, one larger stone now and then.
                    map.TryGetTileCenter(waterSide, out Vector3 water);
                    map.TryGetTileCenter(id, out Vector3 centre);
                    Vector2 toWater = (water.Xy - centre.Xy).Normalized();
                    int stones = 3 + (int)(TreeRandom((uint)id, 9102) * 4);
                    for (int s = 0; s < stones; s++)
                    {
                        float along = (TreeRandom((uint)id, 9110u + (uint)s) - .5f) * .9f, out_ = .28f + .18f * TreeRandom((uint)id, 9130u + (uint)s);
                        Vector2 at = centre.Xy + toWater * out_ * tileSizeH + new Vector2(-toWater.Y, toWater.X) * along * tileSizeH;
                        float size = tileSizeH * (s == 0 && roll < .45f ? .15f : .06f + .05f * TreeRandom((uint)id, 9150u + (uint)s));
                        AppendRock(output, at, size, .55f, (uint)(id * 31 + s), wet: true);
                    }
                    continue;
                }
                // Slopes and stony ground carry boulder groups; open meadow only the odd lone boulder (as in the concept art).
                float chance = stony ? .6f : slope > 0 ? .3f : .04f;
                if (roll >= chance) continue;
                int boulders = slope == 0 && !stony ? 1 : 1 + (int)(TreeRandom((uint)id, 9103) * (stony ? 3 : 2));
                for (int b = 0; b < boulders; b++)
                {
                    float u = .2f + .6f * TreeRandom((uint)id, 9170u + (uint)b), v = .2f + .6f * TreeRandom((uint)id, 9190u + (uint)b);
                    Vector3 p = (1 - u) * (1 - v) * N3(tile.W) + u * (1 - v) * N3(tile.S) + u * v * N3(tile.E) + (1 - u) * v * N3(tile.N);
                    float size = tileSizeH * (b == 0 ? .14f + .12f * TreeRandom((uint)id, 9210) : .06f + .06f * TreeRandom((uint)id, 9230u + (uint)b));
                    AppendRock(output, p.Xy, size, .72f, (uint)(id * 17 + b), wet: false);
                }
            }
        }

        private static readonly Color[] FlowerColours = { Color.FromArgb(236, 232, 218), Color.FromArgb(234, 198, 72),
            Color.FromArgb(152, 124, 196), Color.FromArgb(204, 76, 56) };

        /// <summary>
        /// Wildflower patches on open meadow: a few tiny blooms of one colour each, part of the ground layer so the season
        /// tint, wetness and snow treat them like the sward. Network tiles and their neighbours, buildings and water stay clear.
        /// </summary>
        private void AppendChunkFlowers(TerrainChunk chunk, List<Vertex> output)
        {
            if (!groundDecor) return;
            Span<int> next = stackalloc int[4];
            foreach (int id in chunk.TileIds)
            {
                if (TreeRandom((uint)id, 9601) >= .07f) continue;
                if (map.IsNetworkTile(id) || map.IsWaterTile(id) || map.IsBuildingTile(id)) continue;
                int count = map.GetTileNeighbours(id, next);
                bool nearNetwork = false;
                for (int i = 0; i < count; i++) nearNetwork |= map.IsNetworkTile(next[i]);
                if (nearNetwork) continue;
                Tile tile = tiles[id];
                var colour = FlowerColours[(int)(TreeRandom((uint)id, 9602) * FlowerColours.Length) % FlowerColours.Length];
                float u0 = .25f + .5f * TreeRandom((uint)id, 9603), v0 = .25f + .5f * TreeRandom((uint)id, 9604);
                int blooms = 8 + (int)(TreeRandom((uint)id, 9605) * 7);
                for (int b = 0; b < blooms; b++)
                {
                    float a = TreeRandom((uint)id, 9610u + (uint)b) * MathF.Tau, r = .16f * MathF.Sqrt(TreeRandom((uint)id, 9630u + (uint)b));
                    float u = Math.Clamp(u0 + MathF.Cos(a) * r, .05f, .95f), v = Math.Clamp(v0 + MathF.Sin(a) * r, .05f, .95f);
                    Vector3 p = (1 - u) * (1 - v) * N3(tile.W) + u * (1 - v) * N3(tile.S) + u * v * N3(tile.E) + (1 - u) * v * N3(tile.N);
                    if (!map.TryGetSurfaceZ(p.X, p.Y, out float ground)) continue;
                    float size = tileSizeH * (.022f + .014f * TreeRandom((uint)id, 9650u + (uint)b));
                    uint packed = ColorToUInt(Mix(colour, Color.White, .12f * TreeRandom((uint)id, 9670u + (uint)b)));
                    // A tiny four-sided bloom raised on its stalk height: reads as a dot of colour at diorama scale.
                    Vector3 top = new(p.X, p.Y, ground + size * 2.2f);
                    for (int k = 0; k < 4; k++)
                    {
                        float a0 = k * MathF.PI / 2, a1 = (k + 1) * MathF.PI / 2;
                        Vector3 c0 = new(p.X + MathF.Cos(a0) * size, p.Y + MathF.Sin(a0) * size, ground + size * 1.2f);
                        Vector3 c1 = new(p.X + MathF.Cos(a1) * size, p.Y + MathF.Sin(a1) * size, ground + size * 1.2f);
                        var n = Vector3.Normalize(Vector3.Cross(c1 - c0, top - c0));
                        if (n.Z < 0) { (c0, c1) = (c1, c0); n = -n; }
                        output.Add(new Vertex(c0, n, packed)); output.Add(new Vertex(c1, n, packed)); output.Add(new Vertex(top, n, packed));
                    }
                }
            }
        }

        private static Vector3 N3(Node n) => new(n.xPos, n.yPos, n.zPos);

        /// <summary>One faceted stone: a sunken base ring, a bulging middle, a narrower top and an apex; flat-shaded facets.</summary>
        private void AppendRock(List<Vertex> output, Vector2 at, float radius, float height, uint seed, bool wet)
        {
            if (!map.TryGetSurfaceZ(at.X, at.Y, out float ground)) return;
            const int Sides = 7;
            float h = radius * height * (1.6f + .8f * TreeRandom(seed, 1));
            float yaw = TreeRandom(seed, 2) * MathF.Tau;
            Vector2 stretch = new(1 + .35f * TreeRandom(seed, 3), 1 - .15f * TreeRandom(seed, 4));
            Span<Vector3> low = stackalloc Vector3[Sides], mid = stackalloc Vector3[Sides], top = stackalloc Vector3[Sides];
            for (int i = 0; i < Sides; i++)
            {
                float a = yaw + i * MathF.Tau / Sides + (TreeRandom(seed, 10u + (uint)i) - .5f) * .5f;
                Vector2 d = new(MathF.Cos(a) * stretch.X, MathF.Sin(a) * stretch.Y);
                float j = .8f + .4f * TreeRandom(seed, 20u + (uint)i);
                { var q = at + d * radius * .9f * j; low[i] = new Vector3(q.X, q.Y, ground - h * .25f); }
                { var q = at + d * radius * j; mid[i] = new Vector3(q.X, q.Y, ground + h * .35f); }
                { var q = at + d * radius * .55f * j; top[i] = new Vector3(q.X, q.Y, ground + h * (.78f + .12f * TreeRandom(seed, 30u + (uint)i))); }
            }
            Vector2 tip = at + new Vector2(TreeRandom(seed, 5) - .5f, TreeRandom(seed, 6) - .5f) * radius * .3f;
            Vector3 apex = new(tip.X, tip.Y, ground + h);
            Color stone = Mix(RockDark, RockLight, TreeRandom(seed, 7));
            if (wet) stone = Mix(stone, WetStone, .5f);
            for (int i = 0; i < Sides; i++)
            {
                int k = (i + 1) % Sides;
                Face(low[i], low[k], mid[k]); Face(low[i], mid[k], mid[i]);
                Face(mid[i], mid[k], top[k]); Face(mid[i], top[k], top[i]);
                Face(top[i], top[k], apex);
            }

            void Face(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.LengthSquared < 1e-12f) return;
                n.Normalize();
                if (n.Z < -.2f) { (b, c) = (c, b); n = -n; }
                // Upward faces of dry stones weather to moss and lichen; flanks keep the bare stone.
                Color colour = !wet && n.Z > .75f ? Mix(stone, RockMoss, .45f) : stone;
                uint packed = ColorToUInt(colour);
                output.Add(new Vertex(a, n, packed)); output.Add(new Vertex(b, n, packed)); output.Add(new Vertex(c, n, packed));
            }
        }

    }
}
