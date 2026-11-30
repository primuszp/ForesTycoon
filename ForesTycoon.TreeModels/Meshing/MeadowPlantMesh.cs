using System;
using System.Collections.Generic;
using System.IO;
using OpenTK.Mathematics;

namespace ForesTycoon.TreeModels;

internal enum MeadowPlant { Timothy, Yarrow, Hawthorn }

/// <summary>Small diorama plants built on the same Arbaro shoot skeletons as the forest.
/// A terrain owns at most one current seasonal mesh per form and seed variant.</summary>
internal sealed class MeadowPlantMesh
{
    internal const int Variants = 8;
    internal readonly record struct Stage(float Foliage, float Bloom, float Fruit = 0, int Rays = 5);
    private sealed class Template(TreeSkeleton skeleton)
    {
        internal readonly TreeSkeleton Skeleton = skeleton;
        internal Stage Stage;
        internal Vertex[] Vertices;
    }
    private readonly Template[,] templates = new Template[3, Variants];

    internal Vertex[] Get(MeadowPlant plant, int seed, Stage stage)
    {
        int variant = seed & (Variants - 1);
        var template = templates[(int)plant, variant] ??= new Template(Load(plant, variant));
        if (template.Vertices != null && template.Stage == stage) return template.Vertices;
        var mesh = new Builder(template.Skeleton, variant);
        switch (plant)
        {
            case MeadowPlant.Timothy: mesh.Grass(stage.Bloom); break;
            case MeadowPlant.Yarrow: mesh.Yarrow(stage); break;
            case MeadowPlant.Hawthorn: mesh.Hawthorn(stage); break;
        }
        template.Vertices = mesh.Vertices.ToArray();
        template.Stage = stage;
        return template.Vertices;
    }

    private static TreeSkeleton Load(MeadowPlant plant, int variant)
    {
        string preset = plant switch {
            MeadowPlant.Timothy => "phleum_pratense",
            MeadowPlant.Yarrow => "achillea_millefolium",
            MeadowPlant.Hawthorn => TreeArchitecture.PresetName(ForestSpecies.Hawthorn),
            _ => throw new ArgumentOutOfRangeException(nameof(plant))
        };
        using var stream = typeof(TreeArchitecture).Assembly.GetManifestResourceStream("Trees." + preset + ".xml")
            ?? throw new InvalidDataException("Hiányzó növényforma: " + preset);
        using var reader = new StreamReader(stream);
        return TreeArchitecture.SkeletonFromXml(reader.ReadToEnd(), variant, maxLimbs: 9, maxTwigs: 15);
    }

    private sealed class Builder(TreeSkeleton skeleton, int variant)
    {
        internal readonly List<Vertex> Vertices = new();
        private const uint Stem = 0xff478655, Leaf = 0xff55934e, LeafShade = 0xff427340, Bark = 0xff425166;
        private readonly float scale = 1 / Math.Max(.001f, skeleton.Height);
        private float horizontalScale = 1 / Math.Max(.001f, skeleton.Height);
        private Vector3 Position(Vector3 point) => new(point.X * horizontalScale, point.Y * horizontalScale, point.Z * scale);
        private float Sample(int i) => ForestTreeVariation.Unit(variant, i);
        private static Vector3 Heading(float angle) => new(MathF.Cos(angle), MathF.Sin(angle), 0);
        private static Vector3 Transverse(Vector3 v) => v.Xy.LengthSquared > 1e-9f
            ? Vector3.Normalize(new Vector3(-v.Y, v.X, 0)) : Vector3.UnitX;

        internal void Grass(float spike)
        {
            for (int i = 0; i < skeleton.StemCount; i++)
            {
                var axis = skeleton.PointsOf(i);
                Vector3 root = axis[0] * scale, bend = axis[axis.Length / 2] * scale, tip = axis[^1] * scale;
                var direction = Heading(i * 2.4f + Sample(i) * .5f);
                if (i % 3 != 0)
                {
                    Blade(root, bend, tip, Transverse(tip - root), .048f, Leaf, LeafShade);
                    continue;
                }
                // Flowering culms stand higher than the arching vegetative blades.
                horizontalScale = scale * .58f;
                tip = Shoot(axis, .020f, Stem);
                bend = Position(axis[axis.Length / 2]);
                horizontalScale = scale;
                Blade(bend, bend + direction * .17f + Vector3.UnitZ * .17f,
                    bend + direction * .50f + Vector3.UnitZ * .20f, Transverse(direction), .041f, Leaf, LeafShade);
                if (spike > 0)
                {
                    Vector3 along = Vector3.Normalize(tip - bend);
                    // Timothy carries a dense cylindrical panicle with short tapered ends.
                    var colour = spike >= .85f ? 0xff70acc8u : 0xff6cba99u;
                    Vector3 end = tip + along * (.36f * spike);
                    Segment(tip, end, .058f * spike, .048f * spike, colour, 5);
                    Segment(end, end + along * (.04f * spike), .048f * spike, .005f * spike, colour, 5);
                }
            }
        }

        internal void Yarrow(Stage stage)
        {
            for (int i = 0; i < skeleton.StemCount; i++)
            {
                var axis = skeleton.PointsOf(i);
                bool main = skeleton.Stems[i].Level == 0;
                Vector3 tip = Shoot(axis, main ? .021f : .011f, Stem);
                if (main)
                {
                    for (int j = 1; j <= 3; j++)
                    {
                        Vector3 start = axis[(axis.Length - 1) * j / 5] * scale;
                        var ray = Heading(j * 2.4f + Sample(i));
                        var side = Transverse(ray);
                        for (int k = 0; k < 4; k++)
                        {
                            Vector3 basePoint = start + (ray + Vector3.UnitZ * .42f) * (k * .057f);
                            float reach = .11f - k * .018f;
                            Face(basePoint, basePoint + ray * .095f + side * reach, basePoint + ray * .08f + Vector3.UnitZ * .04f, Leaf);
                            Face(basePoint, basePoint + ray * .08f + Vector3.UnitZ * .04f, basePoint + ray * .095f - side * reach, LeafShade);
                        }
                    }
                }
                if (stage.Bloom <= 0) continue;
                // Flatten the top of the corymb while keeping each little head attached to its stalk.
                Vector3 cap = new(tip.X, tip.Y, MathF.Max(tip.Z, .94f + .03f * Sample(i + 23)));
                if (cap.Z > tip.Z) Segment(tip, cap, .010f, .006f, Stem);
                float yaw = Sample(i + 31) * MathF.Tau;
                for (int k = 0; k < 3; k++)
                {
                    var offset = Heading(yaw + k * MathF.Tau / 3) * .068f;
                    var head = cap + offset + Vector3.UnitZ * .045f;
                    Segment(cap, head, .008f, .004f, Stem);
                    Floret(head, .075f * stage.Bloom, stage.Rays, yaw + k, 0xffddf4f8, 0xff77c0d7);
                }
            }
        }

        internal void Hawthorn(Stage stage)
        {
            // Resolve crown width independently from height, as TreeForm does for a full-sized tree.
            horizontalScale = .74f / MathF.Max(.001f, skeleton.LeafRadius);
            for (int i = 0; i < skeleton.StemCount; i++)
            {
                var axis = skeleton.PointsOf(i);
                int level = skeleton.Stems[i].Level;
                Shoot(axis, level == 0 ? .020f : level == 1 ? .012f : .006f, Bark);
                if (level == 0) continue;
                for (int j = 0; j < 4; j++)
                {
                    Vector3 joint = Position(axis[(axis.Length - 1) * (j + 2) / 5]);
                    float yaw = i * 2.4f + j * 2.1f;
                    var ray = Heading(yaw);
                    if (stage.Foliage > 0)
                    {
                        float size = (.12f + .08f * Sample(i + j)) * stage.Foliage;
                        var side = Transverse(ray);
                        HawthornLeaf(joint, ray * size, side * size, size);
                    }
                    if (j == 3 && stage.Bloom > 0)
                    {
                        Floret(joint, .067f * stage.Bloom, 5, yaw, 0xffe8f3f5, 0xff72adc5);
                        Floret(joint + ray * .055f, .050f * stage.Bloom, 5, yaw + 1, 0xffe8f3f5, 0xff72adc5);
                    }
                    if (j >= 2 && Sample(80 + i * 4 + j) < stage.Fruit)
                    {
                        var middle = joint - Vector3.UnitZ * .030f;
                        Segment(joint, middle, .004f, .031f, 0xff3449a9, 4);
                        Segment(middle, middle - Vector3.UnitZ * .032f, .031f, .004f, 0xff293c8d, 4);
                    }
                }
            }
        }

        private Vector3 Shoot(ReadOnlySpan<Vector3> axis, float width, uint colour)
        {
            Vector3 point = Position(axis[0]);
            for (int i = 1; i < axis.Length; i++)
            {
                Vector3 next = Position(axis[i]);
                float taper = .65f / (axis.Length - 1);
                Segment(point, next, width * (1 - (i - 1) * taper), width * (1 - i * taper), colour);
                point = next;
            }
            return point;
        }

        // The six leaf triangles follow a single lobed margin, with a broad shoulder and a short tip.
        private void HawthornLeaf(Vector3 root, Vector3 axis, Vector3 side, float size)
        {
            Vector3 along = axis + Vector3.UnitZ * (.32f * size);
            Vector3 lower = root + along * .35f, waist = root + along * .54f + Vector3.UnitZ * (.06f * size);
            Vector3 upper = root + along * .76f, tip = root + along;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                uint colour = sign < 0 ? LeafShade : Leaf;
                Vector3 lobe = lower + side * (.37f * sign);
                Vector3 notch = waist + side * (.25f * sign);
                Vector3 shoulder = upper + side * (.29f * sign);
                if (sign > 0)
                {
                    Face(root, notch, lobe, colour); Face(root, tip, notch, colour); Face(notch, tip, shoulder, colour);
                }
                else
                {
                    Face(root, lobe, notch, colour); Face(root, notch, tip, colour); Face(notch, shoulder, tip, colour);
                }
            }
        }

        private void Blade(Vector3 root, Vector3 mid, Vector3 tip, Vector3 side, float width, uint light, uint dark)
        {
            Vector3 fold = mid + Vector3.UnitZ * (width * .55f), left = mid + side * width, right = mid - side * width;
            Face(root, right, fold, dark); Face(root, fold, left, light);
            Face(right, tip, fold, dark); Face(fold, tip, left, light);
        }

        private void Floret(Vector3 centre, float radius, int rays, float yaw, uint petals, uint pollen)
        {
            for (int i = 0; i < rays; i++)
            {
                float angle = yaw + i * MathF.Tau / rays;
                Vector3 ray = Heading(angle), side = Transverse(ray);
                var basePoint = centre + ray * (radius * .25f);
                var tip = centre + (ray + Vector3.UnitZ * .14f) * radius;
                var shoulder = centre + (ray * .73f + Vector3.UnitZ * .12f) * radius;
                var half = side * (MathF.Sin(MathF.PI / rays) * radius * .77f);
                Face(basePoint, shoulder - half, shoulder + half, petals);
                Face(shoulder - half, tip, shoulder + half, petals);
                Face(centre + Vector3.UnitZ * (radius * .12f), basePoint, centre + Heading(angle + MathF.Tau / rays) * (radius * .25f), pollen);
            }
        }

        private void Segment(Vector3 a, Vector3 b, float bottom, float top, uint colour, int sides = 3)
        {
            var delta = b - a;
            if (delta.LengthSquared < 1e-12f) return;
            var side = Transverse(delta);
            var up = Vector3.Normalize(Vector3.Cross(delta, side));
            Vector3 p = side;
            for (int i = 1; i <= sides; i++)
            {
                float angle = i * MathF.Tau / sides;
                Vector3 q = side * MathF.Cos(angle) + up * MathF.Sin(angle);
                Face(a + p * bottom, a + q * bottom, b + q * top, colour);
                Face(a + p * bottom, b + q * top, b + p * top, colour);
                p = q;
            }
        }

        private void Face(Vector3 a, Vector3 b, Vector3 c, uint colour)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared < 1e-16f) return;
            n.Normalize();
            Vertices.Add(new(a, n, colour)); Vertices.Add(new(b, n, colour)); Vertices.Add(new(c, n, colour));
        }
    }
}
