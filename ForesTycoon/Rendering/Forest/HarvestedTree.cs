using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>One selected tree, detached from its forest batch. Only active heads keep CPU geometry.</summary>
internal sealed class HarvestedTree(TreeShapeSpec spec, ForestLod lod)
{
    private readonly DendroTreeGenerator.Mesh Mesh = DendroTreeGenerator.GenerateSeasonal(spec, lod, processing: true);
    internal ForestLod Detail => lod;
    internal float Travel { get; private set; }
    /// <summary>The part of a hand felled stem, from its butt, that has no limbs left.</summary>
    internal float Cleared { get; private set; }
    internal float SawStroke { get; private set; }
    internal float Radius { get; private set; }
    internal Vector2 Centre { get; private set; }
    private Vector4 growth;
    internal void Standing(ForestTree tree, Vector3 root, double year)
    {
        var scale = ForestTreeRenderState.Create(tree, spec.Size, year).Scale;
        if (growth != scale) {
            growth = scale;
            var section = Section(ProcessorStem.GripHeight / scale.Z);
            Radius = section.Radius * scale.X;
            Centre = section.Centre * scale.X;
        }
        var place = Matrix4.CreateTranslation(root);
        var wood = Matrix4.CreateScale(scale.X, scale.X, scale.Z) * place;
        var crown = Matrix4.CreateScale(scale.Y, scale.Y, scale.Z) * place;
        Emit(Mesh.Trunk, wood, float.NegativeInfinity, false);
        Emit(Mesh.Branches, crown, float.NegativeInfinity, false);
        if (TreePhenology.At(tree.Species, tree.Seed, year) != LeafState.Bare)
            Emit(Mesh.Crown, crown, float.NegativeInfinity, false);
    }
    internal const float PieceLength = CutLog.Metres;
    internal const float GripOffset = ProcessorStem.GripHeight - WorldScale.SawHeight;

    // Slice the actual bole, including lean and flare, at the feed rollers.
    private (Vector2 Centre, float Radius) Section(float z)
    {
        var low = new Vector2(float.PositiveInfinity);
        var high = new Vector2(float.NegativeInfinity);
        for (int i = 0; i < Mesh.Trunk.Length; i += 3) {
            Vector3 a = Mesh.Trunk[i + 2].Position;
            for (int j = 0; j < 3; j++) {
                var b = Mesh.Trunk[i + j].Position;
                if ((a.Z < z) != (b.Z < z)) {
                    var p = Intersect(a, b, z).Xy;
                    low = Vector2.ComponentMin(low, p);
                    high = Vector2.ComponentMax(high, p);
                }
                a = b;
            }
        }
        float nominal = spec.Size.Diameter * WorldScale.MetresToWorld * .5f;
        if (!float.IsFinite(low.X) || (high - low).Length > nominal * 6) return (default, nominal);
        return ((low + high) * .5f, (high.X - low.X + high.Y - low.Y) * .25f);
    }

    private static Vector3 Intersect(Vector3 a, Vector3 b, float z) => Vector3.Lerp(a, b, (z - a.Z) / (b.Z - a.Z));

    // Retain the lower half of the same triangles that Draw cuts off the moving bole.
    internal Vertex[] Stump(ForestTree tree, double year)
    {
        var growth = ForestTreeRenderState.Create(tree, spec.Size, year).Scale;
        return SliceStump(Mesh.Trunk, new(growth.X, growth.X, growth.Z), tree.At(year).Height);
    }

    internal static Vertex[] SliceStump(ReadOnlySpan<Vertex> trunk, Vector3 scale, float metres)
    {
        float height = Math.Min(WorldScale.SawHeight, metres * WorldScale.MetresToWorld * .45f);
        float z = height / scale.Z;
        var result = new List<Vertex>();
        Span<Vertex> polygon = stackalloc Vertex[4];
        Span<Vector3> rim = stackalloc Vector3[2];
        const uint wood = ((uint)Terrain.CutWoodCode << 24) | 0x80b8de;
        var centre = new Vertex(new(0, 0, height), Vector3.UnitZ, wood);
        for (int i = 0; i < trunk.Length; i += 3) {
            var a = trunk[i + 2];
            int count = 0, edges = 0;
            for (int j = 0; j < 3; j++) {
                var b = trunk[i + j];
                if ((a.Position.Z < z) != (b.Position.Z < z)) {
                    var p = Intersect(a.Position, b.Position, z) * scale;
                    p.Z = height;
                    float t = (z - a.Position.Z) / (b.Position.Z - a.Position.Z);
                    polygon[count++] = new(p, Vector3.Lerp(a.Normal, b.Normal, t).Normalized(), a.Color);
                    rim[edges++] = p;
                }
                if (b.Position.Z < z) polygon[count++] = new(b.Position * scale, b.Normal, b.Color);
                a = b;
            }
            for (int j = 2; j < count; j++) Add(polygon[0], polygon[j - 1], polygon[j]);
            if (edges != 2) continue;
            var first = new Vertex(rim[0], Vector3.UnitZ, wood);
            var second = new Vertex(rim[1], Vector3.UnitZ, wood);
            if (Vector3.Cross(rim[0], rim[1]).Z < 0) (first, second) = (second, first);
            Add(centre, first, second);
        }
        return result.ToArray();

        void Add(Vertex a, Vertex b, Vertex c) {
            if (Vector3.Cross(b.Position - a.Position, c.Position - a.Position).LengthSquared < 1e-20f) return;
            result.Add(a); result.Add(b); result.Add(c);
        }
    }

    // The saw stays at the butt station. Feed moves vertices through it, never rescales the crown.
    /// <param name="limbed">Metres from the butt cleared of limbs by hand; the stem itself lies still.</param>
    /// <param name="lies">How far the tree has come to lie along its own stem, 0 to 1: a leaning or bent bole would else rest beside the log it becomes.</param>
    internal TimberHandlingPose Draw(GroundTimber log, Vector3 butt, Vector3 axis, double year, Slash slash, float limbed = 0, float lies = 0)
    {
        float length = log.LengthMetres * WorldScale.MetresToWorld;
        float fed = Math.Max(0, log.LengthMetres - log.RemainingMetres);
        Travel = fed * WorldScale.MetresToWorld;
        // The original bole continues behind the rollers until the next crosscut.
        float piece = fed % PieceLength;
        float toSaw = Math.Min(PieceLength - piece, log.RemainingMetres);
        SawStroke = Math.Clamp(1 - toSaw / .8f, 0, 1);
        float cut = WorldScale.SawHeight + Travel;
        float grip = Math.Min(cut + GripOffset, cut + (length - Travel) * .5f);
        var scale = ForestTreeRenderState.Create(log.Tree, spec.Size, log.Tree.AnchorYear).Scale;
        var bole = Vector3.UnitZ;
        if (lies > 0) {
            // The bole of a broadleaf ends where it forks.
            float top = 0;
            foreach (var vertex in Mesh.Trunk) top = Math.Max(top, vertex.Position.Z);
            float far = Math.Max(cut + length * .1f, Math.Min(cut + length * .75f, top * scale.Z * .9f));
            var run = (Section(far / scale.Z).Centre - Section(cut / scale.Z).Centre) * scale.X;
            bole = new Vector3(run.X * lies, run.Y * lies, far - cut).Normalized();
        }
        var hinge = Vector3.Cross(bole, axis);
        var turn = hinge.LengthSquared < 1e-10f ? Matrix4.Identity :
            Matrix4.CreateFromAxisAngle(hinge.Normalized(), MathF.Atan2(hinge.Length, Vector3.Dot(bole, axis)));
        var section = Section(grip / scale.Z);
        // Keep the cross-section centred as the rollers pull a curved stem through the head.
        Radius = section.Radius * scale.X;
        var offset = section.Centre * scale.X;
        var centre = offset * Math.Clamp(Travel / GripOffset, 0, 1);
        var place = Matrix4.CreateTranslation(new Vector3(-centre.X, -centre.Y, -cut)) * turn * Matrix4.CreateTranslation(butt);
        var wood = Matrix4.CreateScale(scale.X, scale.X, scale.Z) * place;
        var crown = Matrix4.CreateScale(scale.Y, scale.Y, scale.Z) * place;
        bool working = Travel > 0 || limbed > 0;
        float knives = (limbed > 0 ? WorldScale.SawHeight + limbed * WorldScale.MetresToWorld : Travel > 0 ? grip : cut) / scale.Z;
        if (limbed > 0) knives = Math.Max(knives, lastKnife);   // he may step back; what is cut stays cut
        Cleared = limbed > 0 ? (knives * scale.Z - WorldScale.SawHeight) / length : 0;
        // What he has cleared is a log already.
        Emit(Mesh.Trunk, wood, limbed > 0 ? knives : (cut - piece * WorldScale.MetresToWorld) / scale.Z, true);
        if (Mesh.Limbs is not { Length: > 0 } limbs) Emit(Mesh.Branches, crown, knives, false);
        else {
            foreach (var limb in limbs) {
                var vertices = Mesh.Branches.AsSpan(limb.First, limb.Count);
                if (!working || limb.Collar.Z >= knives) Emit(vertices, crown, knives, false);
                else if (limb.Collar.Z >= lastKnife && lastKnife >= 0)
                    slash.Drop(vertices, limb, crown);
            }
            lastKnife = working ? knives : 0;
        }
        if (TreePhenology.At(log.Tree.Species, log.Tree.Seed, year) != LeafState.Bare)
            Emit(Mesh.Crown, crown, knives, false);
        return new(Vector3.TransformPosition(new Vector3(offset.X, offset.Y, grip), place), axis, 0);
    }

    private float lastKnife = -1;

    // Keep the original triangles of recently severed limbs, including their twigs.
    // Time comes from the game clock so a pause or a shadow pass cannot advance them.
    internal sealed class Slash
    {
        private readonly Queue<Branch> branches = new();
        internal int Count => branches.Count;
        private double time;
        private sealed record Branch(Vertex[] Vertices, Matrix4 Start, Vector3 Root, Vector3 Axis, float Angle, double Cut)
        {
            internal Matrix4? Rest;
        }

        internal void Begin(double seconds)
        {
            if (seconds < time) branches.Clear();
            time = seconds;
            while (branches.Count > 0 && seconds - branches.Peek().Cut > 90) branches.Dequeue();
        }

        internal void Drop(ReadOnlySpan<Vertex> vertices, DendroTreeGenerator.Limb limb, Matrix4 frame)
        {
            var root = Vector3.TransformPosition(limb.Collar, frame);
            var toward = Vector3.TransformVector(limb.Tip - limb.Collar, frame);
            var axis = Vector3.Cross(toward, Vector3.UnitZ);
            if (axis.LengthSquared < 1e-8f) axis = Vector3.UnitX;
            if (branches.Count == 160) branches.Dequeue();
            branches.Enqueue(new(vertices.ToArray(), frame * Matrix4.CreateTranslation(-root), root,
                axis.Normalized(), -MathF.Atan2(toward.Z, toward.Xy.Length), time));
        }

        internal void Draw(Terrain terrain)
        {
            if (branches.Count == 0) return;
            DynamicPrimitiveBatch.Draw(PrimitiveTopology.Quads, () => {
                foreach (var branch in branches) {
                    if (branch.Rest is { } rest) {
                        Emit(branch.Vertices, rest, float.NegativeInfinity, false);
                        continue;
                    }
                    float t = (float)(time - branch.Cut);
                    float roll = TimberHandlingPose.Ease(t / .49f);
                    Vector3 origin = branch.Root + WorldScale.MetresToWorld *
                        (Vector3.Cross(Vector3.UnitZ, branch.Axis) * (.44f * roll) - Vector3.UnitZ * (4.905f * t * t));
                    var frame = branch.Start * Matrix4.CreateFromAxisAngle(branch.Axis, branch.Angle * roll)
                        * Matrix4.CreateTranslation(origin);
                    float lift = float.NegativeInfinity;
                    foreach (var vertex in branch.Vertices) {
                        var point = Vector3.TransformPosition(vertex.Position, frame);
                        if (terrain.TryGetVisualGround(point.X, point.Y, out var z)) lift = Math.Max(lift, z - point.Z);
                    }
                    if (lift >= 0) {
                        frame *= Matrix4.CreateTranslation(0, 0, lift + .002f);
                        if (roll >= 1) branch.Rest = frame;
                    }
                    Emit(branch.Vertices, frame, float.NegativeInfinity, false);
                }
            });
        }
    }

    // Clip triangles in tree space, keeping the exterior above the cut and closing the butt.
    private static void Emit(ReadOnlySpan<Vertex> source, Matrix4 frame, float z, bool cap)
    {
        Span<Vector3> poly = stackalloc Vector3[4];
        Span<Vector3> rim = stackalloc Vector3[2];
        var centre = cap ? Vector3.TransformPosition(new Vector3(0, 0, z), frame) : default;
        for (int i = 0; i < source.Length; i += 3) {
            int n = 0, edges = 0;
            var a = source[i + 2].Position;
            for (int j = 0; j < 3; j++) {
                var b = source[i + j].Position;
                if ((a.Z < z) != (b.Z < z)) {
                    var point = Vector3.TransformPosition(Intersect(a, b, z), frame);
                    rim[edges++] = poly[n++] = point;
                }
                if (b.Z >= z) poly[n++] = Vector3.TransformPosition(b, frame);
                a = b;
            }
            if (n < 3) continue;
            DynamicPrimitiveBatch.ColorPacked(source[i].Color | 0xff000000u);
            for (int j = 0; j < 4; j++) DynamicPrimitiveBatch.Vertex3(poly[Math.Min(j, n - 1)]);
            if (cap && edges == 2) {
                DynamicPrimitiveBatch.ColorPacked(0xff80b8de);
                DynamicPrimitiveBatch.Vertex3(centre);
                DynamicPrimitiveBatch.Vertex3(rim[0]);
                DynamicPrimitiveBatch.Vertex3(rim[1]);
                DynamicPrimitiveBatch.Vertex3(rim[1]);
            }
        }
    }
}
