using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    partial class Terrain
    {
        private static readonly Color[] StonePalette = {
            Color.FromArgb(129, 133, 136), Color.FromArgb(164, 148, 130),
            Color.FromArgb(111, 119, 124), Color.FromArgb(173, 169, 151)
        };
        private static readonly Color RockMoss = Color.FromArgb(113, 126, 76);
        private static readonly Color WetStone = Color.FromArgb(88, 98, 101);
        private const int GrassPattern = 0, RockPattern = 3, MossPattern = 4, GravelPattern = 5;

        private bool groundDecor = true;
        internal bool GroundDecor
        {
            get => groundDecor;
            set { if (groundDecor == value) return; groundDecor = value; InvalidateGround(); }
        }

        // The same clearances apply to both kinds of scenery, including the tiles alongside a road or skid trail.
        private bool AllowsGroundDecor(int id, out int waterSide)
        {
            waterSide = -1;
            if (map.HasTransportDeck(id) || map.IsWaterTile(id) || map.IsBuildingTile(id)) return false;
            Span<int> next = stackalloc int[4];
            int count = map.GetTileNeighbours(id, next);
            for (int i = 0; i < count; i++)
            {
                if (map.HasTransportDeck(next[i])) return false;
                if (waterSide < 0 && map.IsWaterTile(next[i])) waterSide = next[i];
            }
            return true;
        }

        private void AppendChunkRocks(TerrainChunk chunk, List<Vertex> output)
        {
            if (!groundDecor) return;
            float tileSpan = Math.Min(tileSizeH, tileSizeV);
            foreach (int id in chunk.TileIds)
            {
                if (!AllowsGroundDecor(id, out int waterSide)) continue;
                Tile tile = tiles[id];
                uint seed = TreeHash(id, (uint)settings.Seed);
                float roll = TreeRandom(seed, 9101);
                bool bank = waterSide >= 0;
                var ground = GroundOf?.Invoke(id) ?? default;
                bool stony = ground.Pattern is RockPattern or GravelPattern
                    || ground.SteepPattern is RockPattern or GravelPattern && ground.Steep > .3f;
                if (!bank && roll >= (stony ? .6f : tile.Shape.IsFlat ? .04f : .30f)) continue;

                int count = bank ? 3 + (int)(TreeRandom(seed, 9102) * 4)
                    : 1 + (stony || !tile.Shape.IsFlat ? (int)(TreeRandom(seed, 9103) * (stony ? 3 : 2)) : 0);
                Vector2 towardWater = Vector2.Zero;
                if (bank)
                {
                    Tile water = tiles[waterSide];
                    towardWater = new Vector2(Math.Sign(water.W.xPos - tile.W.xPos), Math.Sign(water.W.yPos - tile.W.yPos));
                }
                Color bedrock = StonePalette[(int)(TreeRandom(seed, 9104) * StonePalette.Length)];
                for (int i = 0; i < count; i++)
                {
                    uint stoneSeed = TreeHash(i, seed);
                    float size = bank ? (i == 0 && roll < .45f ? .125f : .035f + .05f * TreeRandom(stoneSeed, 1))
                        : i == 0 ? .12f + .12f * TreeRandom(stoneSeed, 1) : .05f + .07f * TreeRandom(stoneSeed, 1);
                    Vector2 uv = new(TreeRandom(stoneSeed, 2), TreeRandom(stoneSeed, 3));
                    if (bank)
                        uv = new Vector2(.5f) + towardWater * (.31f + .13f * uv.X)
                            + new Vector2(-towardWater.Y, towardWater.X) * ((uv.Y - .5f) * .84f);
                    float margin = size * 1.10f;
                    uv = Vector2.Clamp(uv, new Vector2(margin), new Vector2(1 - margin));
                    ContactPoint(tile, uv.X, uv.Y, out float x, out float y, out float z);
                    AppendRock(output, tile, new(x, y, z), size * tileSpan, stoneSeed, bedrock, bank);
                }
            }
        }

        // Proportions of the footprint, exposed height, shoulder and upper ring relative to one stone's radius.
        private readonly record struct RockProfile(int Sides, float Width, float Height, float Shoulder, float Cap, float Lean);
        private static readonly RockProfile Cobble = new(9, .83f, .68f, .43f, .65f, .03f);
        private static readonly RockProfile Slab = new(6, .60f, .45f, .40f, .84f, .09f);
        private static readonly RockProfile Block = new(5, .86f, 1.17f, .34f, .76f, .12f);
        private static readonly RockProfile Wedge = new(6, .65f, 1.34f, .24f, .36f, .39f);

        private void AppendRock(List<Vertex> output, Tile tile, Vector3 centre, float radius, uint seed, Color bedrock, bool bank)
        {
            float form = TreeRandom(seed, 4);
            var shape = bank ? (form < .80f ? Cobble : Slab)
                : form < .27f ? Slab : form < .58f ? Block : form < .83f ? Wedge : Cobble;
            float height = radius * shape.Height * (.82f + .36f * TreeRandom(seed, 5));
            float width = shape.Width * (.85f + .15f * TreeRandom(seed, 6));
            float yaw = MathF.Tau * TreeRandom(seed, 7);
            Vector2 axis = new(MathF.Cos(yaw), MathF.Sin(yaw)), side = new(-axis.Y, axis.X);
            Vector2 lean = axis * (radius * shape.Lean);
            Span<Vector3> foot = stackalloc Vector3[shape.Sides], shoulder = stackalloc Vector3[shape.Sides], cap = stackalloc Vector3[shape.Sides];
            for (int i = 0; i < shape.Sides; i++)
            {
                float angle = (i + .32f * (TreeRandom(seed, 10u + (uint)i) - .5f)) * MathF.Tau / shape.Sides;
                float along = MathF.Cos(angle);
                Vector2 direction = axis * along + side * (MathF.Sin(angle) * width);
                Vector2 offset = direction * (radius * (.84f + .16f * TreeRandom(seed, 20u + (uint)i)));
                Vector2 toe = centre.Xy + offset * .90f;
                // Bury each toe against its own terrain triangle so flat slabs also meet the downhill side.
                ContactPoint(tile, (toe.X - tile.W.xPos) / tileSizeH, (toe.Y - tile.W.yPos) / tileSizeV, out _, out _, out float toeZ);
                foot[i] = new(toe.X, toe.Y, Math.Min(centre.Z, toeZ) - height * .12f);
                shoulder[i] = centre + new Vector3(offset.X, offset.Y, height * shape.Shoulder);
                float tilt = shape == Wedge ? .26f : .09f;
                Vector2 capOffset = lean + offset * shape.Cap;
                cap[i] = centre + new Vector3(capOffset.X, capOffset.Y,
                    height * (.78f + tilt * along + .06f * TreeRandom(seed, 30u + (uint)i)));
            }
            Vector3 crown = centre + new Vector3(lean.X, lean.Y, height);
            Color stone = Mix(bedrock, StonePalette[(int)(TreeRandom(seed, 40) * StonePalette.Length)], .32f);
            stone = Shade(stone, .91f + .18f * TreeRandom(seed, 41));
            if (bank) stone = Mix(stone, WetStone, .40f);
            float moss = bank ? 0 : Math.Max(0, TreeRandom(seed, 42) - .42f) * .9f;
            for (int i = 0; i < shape.Sides; i++)
            {
                int k = (i + 1) % shape.Sides;
                uint flank = ColorToUInt(Shade(stone, .93f + .12f * TreeRandom(seed, 50u + (uint)i)));
                uint top = ColorToUInt(Mix(stone, RockMoss, moss * (.55f + .45f * TreeRandom(seed, 60u + (uint)i))));
                AppendDecorFace(output, foot[i], foot[k], shoulder[k], flank);
                AppendDecorFace(output, foot[i], shoulder[k], shoulder[i], flank);
                AppendDecorFace(output, shoulder[i], shoulder[k], cap[k], flank);
                AppendDecorFace(output, shoulder[i], cap[k], cap[i], flank);
                AppendDecorFace(output, cap[i], cap[k], crown, top);
            }
        }
    }
}
