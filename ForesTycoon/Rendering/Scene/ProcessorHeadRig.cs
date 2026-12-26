using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

// Animate the original harvester bones. All transforms are rigid, in the model's Y-up frame.
internal sealed class ProcessorHeadRig
{
    private readonly Matrix4[] rest;
    private readonly int shoulder, elbow, wrist, head, right, left, rightFeed, leftFeed;
    internal bool Available { get; }

    internal ProcessorHeadRig(AnimatedGlbModel model)
    {
        int Node(string name) => Array.FindIndex(model.Nodes, n => n.Name == name);
        shoulder = Node("knee_1"); elbow = Node("knee_2"); wrist = Node("knee_3"); head = Node("knee_4");
        right = Node("claw.R"); left = Node("claw.L"); rightFeed = Node("disk.R"); leftFeed = Node("disk.L");
        Available = shoulder >= 0 && elbow >= 0 && wrist >= 0 && head >= 0 &&
            left >= 0 && right >= 0 && leftFeed >= 0 && rightFeed >= 0;
        if (!Available) return;
        var bind = model.CreatePose();
        bind.Evaluate(null, 0);
        rest = bind.World;
    }

    private Vector3 Point(int i) => rest[i].Row3.Xyz;
    internal Vector3 Centre(AnimatedGlbModel.Pose pose) => (pose.World[rightFeed].Row3.Xyz + pose.World[leftFeed].Row3.Xyz) * .5f;

    internal void Grip(AnimatedGlbModel.Pose pose, Matrix4 front, TimberHandlingPose grip, float radius, float feed)
    {
        const float k = TimberHandlingPose.Scale;
        var toModel = front.Inverted() * Matrix4.CreateRotationX(-MathF.PI / 2);
        var target = Vector3.TransformPosition(grip.Contact, toModel) / k;
        var axis = Vector3.TransformVector(grip.Axis, toModel).Normalized();
        var pivot = Point(shoulder);
        var direction = target - pivot;
        // A rotator below the last boom pin lets the head follow a sideways fall.
        // Rotate the approach vector with the stem, keeping the jaws normal to it.
        var radial = new Vector3(direction.X, 0, direction.Z);
        if (radial.LengthSquared < .00001f) radial = Vector3.UnitX;
        var forward = radial.Normalized();
        if (Math.Abs(axis.Y) < .001f && Vector3.Dot(axis, forward) < 0) axis = -axis;
        var outward = direction - axis * Vector3.Dot(direction, axis);
        if (outward.LengthSquared < .00001f) outward = Vector3.Cross(axis, Vector3.UnitZ);
        if (outward.LengthSquared < .00001f) outward = Vector3.UnitX;
        outward.Normalize();
        var across = Vector3.Cross(outward, axis).Normalized();
        var hubCentre = (Point(leftFeed) + Point(rightFeed)) * .5f;
        var centre = hubCentre - Vector3.UnitX * .14f;
        var orient = new Matrix4(new Vector4(outward, 0), new Vector4(axis, 0), new Vector4(across, 0), Vector4.UnitW);
        var place = Matrix4.CreateTranslation(-centre) * orient * Matrix4.CreateTranslation(target);
        pose.World[head] = rest[head] * place;
        float opening = Math.Clamp(grip.Jaw, 0, .7f);
        void Jaw(int node, int roller, float sign)
        {
            var hinge = Point(node);
            float angle = -sign * (.23f + 1.4f * (radius - .2f) + opening);
            pose.World[node] = rest[node] * Matrix4.CreateTranslation(-hinge) *
                Matrix4.CreateRotationY(angle) * Matrix4.CreateTranslation(hinge) * place;
            var hub = Point(roller);
            float spacing = sign * (radius - .25f + opening * .26f);
            pose.World[roller] = rest[roller] * Matrix4.CreateTranslation(-hub) * Matrix4.CreateRotationX(sign * feed) *
                Matrix4.CreateTranslation(hub + centre - hubCentre + Vector3.UnitZ * spacing) * place;
        }
        Jaw(right, rightFeed, 1);
        Jaw(left, leftFeed, -1);

        // Orient the existing linkage to the head socket. Neither the body nor any mesh is rescaled.
        var socket = pose.World[head].Row3.Xyz;
        radial = new(socket.X - pivot.X, 0, socket.Z - pivot.Z);
        if (radial.LengthSquared > .00001f) forward = radial.Normalized();
        var side = Vector3.Cross(forward, Vector3.UnitY);
        float upper = (Point(elbow) - pivot).Length;
        float lower = (Point(wrist) - Point(elbow)).Length;
        float link = (Point(head) - Point(wrist)).Length;
        var boomYaw = MathF.Atan2(-forward.Z, forward.X);
        var carrier = Matrix4.CreateRotationY(boomYaw);
        var tip = socket - Vector3.TransformVector(Point(head) - Point(wrist), carrier);
        if ((tip - pivot).Length > upper + lower) {
            // The socket may lean in its own plane, but never twist the saw sideways.
            var toward = pivot - socket;
            toward -= side * Vector3.Dot(toward, side);
            if (toward.LengthSquared > .00001f) {
                var ideal = Bend(pivot, socket, upper + lower, link) - socket;
                float tilt = MathF.Atan2(-Vector3.Dot(ideal, forward), ideal.Y);
                carrier = Matrix4.CreateRotationZ(tilt) * carrier;
                tip = socket - Vector3.TransformVector(Point(head) - Point(wrist), carrier);
            }
        }
        var bend = Bend(pivot, tip, upper, lower);
        Link(shoulder, elbow, pivot, bend);
        Link(elbow, wrist, bend, tip);
        pose.World[wrist] = rest[wrist] * Matrix4.CreateTranslation(-Point(wrist)) * carrier * Matrix4.CreateTranslation(tip);

        void Link(int node, int next, Vector3 start, Vector3 end)
        {
            var old = Point(next) - Point(node);
            var delta = end - start;
            float tilt = MathF.Atan2(delta.Y, Vector3.Dot(delta, forward)) - MathF.Atan2(old.Y, old.X);
            pose.World[node] = rest[node] * Matrix4.CreateTranslation(-Point(node)) *
                Matrix4.CreateRotationZ(tilt) * Matrix4.CreateRotationY(boomYaw) * Matrix4.CreateTranslation(start);
        }
    }

    private static Vector3 Bend(Vector3 start, Vector3 end, float a, float b)
    {
        var offset = end - start;
        float d = Math.Max(offset.Length, .0001f);
        var along = offset / d;
        var normal = Vector3.UnitY - along * along.Y;
        if (normal.LengthSquared < .00001f) normal = Vector3.UnitX;
        float x = Math.Clamp((a * a + d * d - b * b) / (2 * d), -a, a);
        return start + along * x + normal.Normalized() * MathF.Sqrt(Math.Max(0, a * a - x * x));
    }
}
