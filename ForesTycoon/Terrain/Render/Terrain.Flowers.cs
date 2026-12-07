using System;
using System.Collections.Generic;
using System.Drawing;
using OpenTK.Mathematics;
using ForesTycoon.Rules;

namespace ForesTycoon
{
    partial class Terrain
    {
        // Petal width is a fraction of the angular space between two petals. Cup and tilt are in head radii.
        private readonly record struct FlowerForm(float Width, float Shoulder,
            float Cup, float Disc, float Tilt, Color Petal, Color Centre);
        private static readonly FlowerForm[] MeadowFlowers = {
            new(.70f, .82f, .12f, .30f, .22f, Color.FromArgb(251, 247, 232), Color.FromArgb(227, 163, 43)), // Daisy
            new(.83f, .72f, .34f, .26f, .34f, Color.FromArgb(249, 205, 65), Color.FromArgb(191, 127, 35)),  // Buttercup
            new(.88f, .81f, .15f, .19f, .92f, Color.FromArgb(151, 122, 210), Color.FromArgb(238, 207, 142)), // Sweet violet
            new(.88f, .71f, .42f, .28f, .45f, Color.FromArgb(226, 83, 65), Color.FromArgb(75, 56, 65)),    // Poppy
            new(.80f, .74f, .52f, .27f, 1.3f, Color.FromArgb(250, 218, 97), Color.FromArgb(219, 132, 39)), // Cowslip
            new(.64f, .73f, 1.2f, .13f, .18f, Color.FromArgb(224, 165, 211), Color.FromArgb(247, 179, 58)), // Autumn crocus
            new(.52f, .83f, .14f, .33f, .27f, Color.FromArgb(173, 148, 225), Color.FromArgb(219, 161, 47)) // Aster
        };
        private static readonly Color FlowerStem = Color.FromArgb(79, 119, 57), FlowerLeaf = Color.FromArgb(112, 151, 70);

        private GameplayProgram herbRules;
        private int herbMonth;
        private float herbDensity;
        private readonly MeadowHerbs.Appearance[] herbs = new MeadowHerbs.Appearance[Enum.GetValues<MeadowFlower>().Length];
        private readonly MeadowPlantMesh meadowModels = new();
        private MeadowHerbs.Understory understory;
        private long herbRevision;

        internal void SetHerbSeason(GameplayProgram rules, int month)
        {
            if (herbRules == rules && herbMonth == month) return;
            herbRules = rules;
            herbMonth = month;
            float density = (float)rules.Evaluate(MeadowHerbs.PatchDensity, month);
            var nextUnderstory = MeadowHerbs.SampleUnderstory(rules, month);
            bool changed = density != herbDensity || understory != nextUnderstory;
            understory = nextUnderstory;
            herbDensity = density;
            for (int i = 0; i < herbs.Length; i++)
            {
                var next = MeadowHerbs.Sample(rules, (MeadowFlower)i, month);
                changed |= next != herbs[i];
                herbs[i] = next;
            }
            if (changed) herbRevision++;
        }

        /// <summary>Appends tiles from <paramref name="from"/> until the deadline; returns the next tile index.</summary>
        private int AppendChunkFlowers(TerrainChunk chunk, List<Vertex> output, int from = 0, long deadline = long.MaxValue)
        {
            if (!groundDecor) return chunk.TileIds.Length;
            for (int index = from; index < chunk.TileIds.Length; index++)
            {
                if (index > from && System.Diagnostics.Stopwatch.GetTimestamp() > deadline) return index;
                int id = chunk.TileIds[index];
                uint seed = TreeHash(id, (uint)settings.Seed);
                bool flowers = TreeRandom(seed, 9601) < herbDensity;
                bool grass = understory.GrassGrowth > 0 && TreeRandom(seed, 9701) < understory.GrassDensity;
                bool shrub = TreeRandom(seed, 9801) < understory.ShrubDensity;
                if ((!flowers && !grass && !shrub) || !AllowsGroundDecor(id, out _)) continue;
                var ground = GroundOf?.Invoke(id) ?? default;
                Tile tile = tiles[id];
                if (ground.Pattern is not (GrassPattern or MossPattern) || tile.Shape.Slope == TerrainSlope.Steep) continue;

                if (grass) AppendGrassPatch(tile, seed, output);
                if (shrub)
                {
                    var uv = new Vector2(.28f + .44f * TreeRandom(seed, 9802), .28f + .44f * TreeRandom(seed, 9803));
                    ContactPoint(tile, uv.X, uv.Y, out float x, out float y, out float z);
                    float height = Math.Min(tileSizeH, tileSizeV) * (.19f + .09f * TreeRandom(seed, 9804));
                    AppendMeadowModel(output, MeadowPlant.Hawthorn, new(x, y, z), height, seed,
                        new(understory.Foliage, understory.Blossom, understory.Fruit));
                }
                if (!flowers) continue;
                var species = (MeadowFlower)(int)(TreeRandom(seed, 9602) * MeadowFlowers.Length);
                if (species is MeadowFlower.Aster or MeadowFlower.AutumnCrocus)
                    species = ground.Pattern == MossPattern || tileMoisture[id] >= .5f ? MeadowFlower.AutumnCrocus : MeadowFlower.Aster;
                if (TreeRandom(seed, 9610) < .125f) species = MeadowFlower.Yarrow;
                var appearance = herbs[(int)species];
                if (appearance.Growth > 0) AppendFlowerPatch(tile, species, appearance, output);
            }
            return chunk.TileIds.Length;
        }

        private void AppendGrassPatch(Tile tile, uint seed, List<Vertex> output)
        {
            Vector2 centre = new(.25f + .50f * TreeRandom(seed, 9702), .25f + .50f * TreeRandom(seed, 9703));
            int count = 3 + (int)(3 * TreeRandom(seed, 9704));
            for (int i = 0; i < count; i++)
            {
                uint plant = TreeHash(i, seed ^ 9705u);
                float angle = TreeRandom(plant, 1) * MathF.Tau;
                var uv = centre + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (.21f * MathF.Sqrt(TreeRandom(plant, 2)));
                ContactPoint(tile, uv.X, uv.Y, out float x, out float y, out float z);
                float height = Math.Min(tileSizeH, tileSizeV) * (.055f + .042f * TreeRandom(plant, 3)) * understory.GrassGrowth;
                AppendMeadowModel(output, MeadowPlant.Timothy, new(x, y, z), height, plant, new(1, understory.Spike));
            }
        }

        private void AppendMeadowModel(List<Vertex> output, MeadowPlant plant, Vector3 root, float size,
            uint seed, MeadowPlantMesh.Stage stage)
        {
            var mesh = meadowModels.Get(plant, unchecked((int)seed), stage);
            float yaw = TreeRandom(seed, 9706) * MathF.Tau;
            float sin = MathF.Sin(yaw), cos = MathF.Cos(yaw);
            Vector3 Rotate(Vector3 p) => new(cos * p.X - sin * p.Y, sin * p.X + cos * p.Y, p.Z);
            foreach (var v in mesh)
                output.Add(new(root + Rotate(v.Position) * size, Rotate(v.Normal), v.Color));
        }

        private void AppendFlowerPatch(Tile tile, MeadowFlower species, MeadowHerbs.Appearance appearance, List<Vertex> output)
        {
            uint seed = TreeHash(tile.Id, (uint)settings.Seed);
            float tileSpan = Math.Min(tileSizeH, tileSizeV);
            Vector2 centre = new(.28f + .44f * TreeRandom(seed, 9603), .28f + .44f * TreeRandom(seed, 9604));
            int blooms = 5 + (int)(TreeRandom(seed, 9605) * 5);
            float yaw = TreeRandom(seed, 9606) * MathF.Tau;
            Vector2 axis = new(MathF.Cos(yaw), MathF.Sin(yaw)), side = new(-axis.Y, axis.X);
            for (int i = 0; i < blooms; i++)
            {
                uint plant = TreeHash(i, seed);
                // An irregular oval drift, with enough space between neighbours for the flower heads to read.
                float angle = i * 2.39996f + (TreeRandom(plant, 1) - .5f) * .85f;
                float distance = MathF.Sqrt((i + TreeRandom(plant, 2)) / blooms);
                Vector2 uv = centre + distance * (axis * (.24f * MathF.Cos(angle)) + side * (.14f * MathF.Sin(angle)));
                ContactPoint(tile, uv.X, uv.Y, out float x, out float y, out float z);
                float radius = tileSpan * (.023f + .013f * TreeRandom(plant, 3));
                AppendFlower(output, new(x, y, z), radius * appearance.Growth, plant, species, appearance);
            }
        }

        private void AppendFlower(List<Vertex> output, Vector3 root, float radius, uint seed, MeadowFlower species, MeadowHerbs.Appearance appearance)
        {
            if (species == MeadowFlower.Yarrow)
            {
                AppendMeadowModel(output, MeadowPlant.Yarrow, root, radius * 3.4f, seed, new(1, appearance.Bloom, Rays: appearance.Petals));
                return;
            }
            var form = MeadowFlowers[(int)species];
            float yaw = MathF.Tau * TreeRandom(seed, 4);
            Vector3 axis = new(MathF.Cos(yaw), MathF.Sin(yaw), 0), side = new(-axis.Y, axis.X, 0);
            bool violet = species == MeadowFlower.SweetViolet;
            bool crocus = species == MeadowFlower.AutumnCrocus;
            if (crocus && appearance.Bloom == 0)
            {
                AppendCrocusLeaves(output, root, radius, yaw);
                return;
            }
            float stature = TreeRandom(seed, 5);
            float height = radius * (crocus ? .70f + .45f * stature : (1.8f + 1.2f * stature) * (violet ? .65f : 1));
            Vector3 head = root + Vector3.UnitZ * height + axis * (.44f * radius);
            uint stem = ColorToUInt(crocus ? Color.FromArgb(206, 184, 179) : FlowerStem), leaf = ColorToUInt(FlowerLeaf);

            Vector3 foot = root - Vector3.UnitZ * (.12f * radius);
            float stemBase = crocus ? .10f : .08f, stemTip = crocus ? .14f : .055f;
            for (int i = 0; i < 3; i++)
            {
                float a = i * MathF.Tau / 3, b = (i + 1) * MathF.Tau / 3;
                Vector3 p = (axis * MathF.Cos(a) + side * MathF.Sin(a)) * radius;
                Vector3 q = (axis * MathF.Cos(b) + side * MathF.Sin(b)) * radius;
                AppendDecorFace(output, foot + p * stemBase, foot + q * stemBase, head + q * stemTip, stem);
                AppendDecorFace(output, foot + p * stemBase, head + q * stemTip, head + p * stemTip, stem);
            }
            // Colchicum sends up its pale floral tube in autumn. Its green leaves belong to spring.
            for (int i = 0; !crocus && i < 2; i++)
            {
                Vector3 start = Vector3.Lerp(root, head, violet || species == MeadowFlower.Cowslip ? .10f : i == 0 ? .20f : .48f);
                Vector3 reach = (i == 0 ? side : -side + axis * .45f) * radius;
                Vector3 mid = start + reach * .45f + Vector3.UnitZ * (.29f * radius);
                Vector3 tip = start + reach + Vector3.UnitZ * (.58f * radius);
                Vector3 leafWidth = axis * ((violet ? .39f : .19f) * radius);
                AppendDecorFace(output, start, mid - leafWidth, tip, stem);
                AppendDecorFace(output, start, tip, mid + leafWidth, leaf);
            }

            if (appearance.Bloom <= 0) return;
            float flowerRadius = radius * appearance.Bloom;
            if (species == MeadowFlower.Cowslip)
            {
                // Small, nodding yellow bells on a common stalk.
                for (int i = 0; i < 3; i++)
                {
                    float angle = yaw + i * MathF.Tau / 3;
                    Vector3 direction = new(MathF.Cos(angle), MathF.Sin(angle), 0);
                    Vector3 bell = head + (direction * .70f - Vector3.UnitZ * .20f) * radius;
                    AppendDecorFace(output, head - side * (.07f * radius), head + side * (.07f * radius), bell, stem);
                    AppendCorolla(output, bell, flowerRadius * .54f, TreeHash(i, seed), direction, form, appearance.Petals, false);
                }
            }
            else AppendCorolla(output, head, flowerRadius, seed, axis, form, appearance.Petals, violet);
        }

        private void AppendCrocusLeaves(List<Vertex> output, Vector3 root, float radius, float yaw)
        {
            // The spring rosette has broad, upright blades with a folded midrib.
            uint dark = ColorToUInt(FlowerStem), light = ColorToUInt(FlowerLeaf);
            for (int i = 0; i < 4; i++)
            {
                float angle = yaw + i * 2.4f;
                Vector3 ray = new(MathF.Cos(angle), MathF.Sin(angle), 0);
                Vector3 width = new Vector3(-ray.Y, ray.X, 0) * (.40f * radius);
                float length = radius * (1.3f + i * .17f);
                Vector3 middle = root + (ray * .48f + Vector3.UnitZ * .90f) * length;
                Vector3 ridge = middle + Vector3.UnitZ * (.20f * radius);
                Vector3 tip = root + (ray * 1.05f + Vector3.UnitZ * 1.40f) * length;
                AppendDecorFace(output, root, middle - width, ridge, dark);
                AppendDecorFace(output, root, ridge, middle + width, light);
                AppendDecorFace(output, middle - width, tip, ridge, dark);
                AppendDecorFace(output, ridge, tip, middle + width, light);
            }
        }

        private static void AppendDecorFace(List<Vertex> output, Vector3 a, Vector3 b, Vector3 c, uint tint)
        {
            Vector3 face = Vector3.Cross(b - a, c - a);
            if (face.LengthSquared == 0) return;
            Vector3 normal = Vector3.Normalize(face);
            output.Add(new(a, normal, tint));
            output.Add(new(b, normal, tint));
            output.Add(new(c, normal, tint));
        }

        private void AppendCorolla(List<Vertex> output, Vector3 head, float radius, uint seed, Vector3 axis, FlowerForm form, int petals, bool violet)
        {
            Vector3 side = new(-axis.Y, axis.X, 0);
            float tilt = form.Tilt * (.7f + .5f * TreeRandom(seed, 6));
            Vector3 across = axis * MathF.Cos(tilt) - Vector3.UnitZ * MathF.Sin(tilt);
            Vector3 up = Vector3.Cross(across, side);
            float step = MathF.Tau / petals;
            Color petal = Mix(form.Petal, Color.White, .10f * TreeRandom(seed, 7));
            uint inner = ColorToUInt(Shade(petal, .94f)), pollen = ColorToUInt(form.Centre);
            Vector3 discTop = head + up * (radius * .10f);
            float halfSin = MathF.Sin(step * .5f), halfCos = MathF.Cos(step * .5f);
            for (int i = 0; i < petals; i++)
            {
                float angle = i * step;
                Vector3 ray = across * MathF.Cos(angle) + side * MathF.Sin(angle);
                Vector3 tangent = -across * MathF.Sin(angle) + side * MathF.Cos(angle);
                Vector3 baseCentre = head + ray * (radius * form.Disc * halfCos);
                Vector3 baseHalf = tangent * (radius * form.Disc * halfSin);
                Vector3 left = baseCentre - baseHalf, right = baseCentre + baseHalf;
                Vector3 rim = head + ray * (radius * form.Disc);
                float length = radius * (.93f + .13f * TreeRandom(seed, 20u + (uint)i));
                if (violet && i == 0) length *= 1.32f; // The single lower lip of the forward-facing corolla.
                Vector3 shoulder = head + (ray * form.Shoulder + up * form.Cup) * length;
                Vector3 halfWidth = tangent * (length * halfSin * form.Width);
                Vector3 tip = head + (ray + up * (form.Cup * 1.08f)) * length;
                Vector3 tipHalf = halfWidth * .45f;
                uint outer = ColorToUInt(Shade(petal, .97f + .06f * TreeRandom(seed, 40u + (uint)i)));
                AppendDecorFace(output, discTop, left, rim, pollen);
                AppendDecorFace(output, discTop, rim, right, pollen);
                AppendDecorFace(output, rim, left, shoulder - halfWidth, inner);
                AppendDecorFace(output, rim, shoulder - halfWidth, shoulder + halfWidth, inner);
                AppendDecorFace(output, rim, shoulder + halfWidth, right, inner);
                AppendDecorFace(output, shoulder - halfWidth, tip - tipHalf, tip + tipHalf, outer);
                AppendDecorFace(output, shoulder - halfWidth, tip + tipHalf, shoulder + halfWidth, outer);
            }
        }
    }
}
