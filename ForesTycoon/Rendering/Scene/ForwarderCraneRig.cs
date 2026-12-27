using System;
using OpenTK.Mathematics;
namespace ForesTycoon
{
    // CPU rig shared by live rendering and the GLB animation exporter. Coordinates are glTF (+Y up).
    internal sealed class ForwarderCraneRig
    {
        private readonly AnimatedGlbModel model;
        private readonly Matrix4[] rest;
        private readonly int[] joints = new int[7];
        internal Vector3 Base => rest[joints[0]].Row3.Xyz;
        internal Vector3 SleeveStart { get; private set; }
        internal Vector3 SleeveEnd { get; private set; }
        internal float Error { get; private set; }
        internal bool Available => Array.TrueForAll(joints, i => i >= 0);
        internal ForwarderCraneRig(AnimatedGlbModel model)
        {
            this.model=model;
            string[] names={"knee_1","knee_2","knee_3","knee_4","knee_5","calw.L","claw,R"};
            for(int i=0;i<names.Length;i++) joints[i]=Array.FindIndex(model.Nodes,n=>n.Name==names[i]);
            var p=model.CreatePose();p.Evaluate(null,0);rest=(Matrix4[])p.World.Clone();
        }
        // The rotator hangs from the last pin. Align its longitudinal axis with the actual
        // timber (including a dragged stem's pitch), independently of the carrier's slope.
        internal Vector3 Grip(AnimatedGlbModel.Pose pose, Matrix4 front, TimberHandlingPose grip, Vector2 lean)
        {
            const float MetreScale = TimberHandlingPose.Scale;
            var toModel = front.Inverted() * Matrix4.CreateRotationX(-MathF.PI / 2);
            var target = Vector3.TransformPosition(grip.Grasp, toModel) / MetreScale;
            var along = Vector3.TransformVector(grip.Axis, toModel).Normalized();
            var vertical = Vector3.TransformVector(TimberSway.Turn(lean).Row2.Xyz, toModel);
            var side = Vector3.Cross(along, vertical).Normalized();
            var orientation = new Matrix4(new Vector4(along, 0), new Vector4(Vector3.Cross(side, along), 0),
                new Vector4(side, 0), Vector4.UnitW);
            var actual = Solve(pose, target, grip.Jaw, orientation);
            return Vector3.TransformVector((actual - target) * MetreScale, Matrix4.CreateRotationX(MathF.PI / 2) * front);
        }

        private Vector3 Apply(AnimatedGlbModel.Pose p, Vector3 angles, float jaw, Matrix4 orientation, float extension)
        {
            foreach(int i in model.Order) {
                var n=model.Nodes[i];Matrix4 local=n.Matrix??Matrix4.CreateScale(n.Scale)*Matrix4.CreateFromQuaternion(n.Rotation)*Matrix4.CreateTranslation(n.Translation);
                if(i==joints[0])local=Matrix4.CreateRotationY(angles.X)*local;
                if(i==joints[1])local=Matrix4.CreateRotationZ(angles.Y)*local;
                if(i==joints[2])local=Matrix4.CreateRotationZ(angles.Z)*local;
                if(i==joints[5])local=Matrix4.CreateRotationX(jaw)*local;
                if(i==joints[6])local=Matrix4.CreateRotationX(-jaw)*local;
                Matrix4 world=n.Parent<0?local:local*p.World[n.Parent];
                if(i==joints[3]||i==joints[4]) {
                    var at=world.Row3;
                    if (i == joints[3] && extension > 0) {
                        SleeveStart = at.Xyz;
                        var direction = (SleeveStart - p.World[joints[2]].Row3.Xyz).Normalized();
                        SleeveEnd = SleeveStart + direction * extension;
                        at = new(SleeveEnd, 1);
                    }
                    world=rest[i];world.Row3=new Vector4(0,0,0,1);
                    world *= i == joints[3] ? Matrix4.CreateRotationY(angles.X) : orientation;
                    world.Row3=at;
                }
                p.World[i]=world;
            }
            return p.World[joints[4]].Row3.Xyz;
        }
        // Both models have two rigid links. At the reach limit keep the two pins connected.
        private Vector3 ElbowUp(Vector3 target, bool telescopic, out float extension)
        {
            Vector3 Joint(int i) => rest[joints[i]].Row3.Xyz;
            static float Bearing(Vector2 v) => MathF.Atan2(v.Y, v.X);
            static float Acos(float cosine) => MathF.Acos(Math.Clamp(cosine, -1, 1));

            var delta = target - Joint(0);
            float yaw = MathF.Atan2(delta.Z, -delta.X);
            var local = Vector3.TransformVector(delta, Matrix4.CreateRotationY(-yaw));
            var reach = (local - (Joint(1) - Joint(0)) - (Joint(4) - Joint(3))).Xy;
            var upper = (Joint(2) - Joint(1)).Xy;
            var lower = (Joint(3) - Joint(2)).Xy;
            float a = upper.Length, b = lower.Length, d = Math.Max(.0001f, reach.Length);
            // The truck's outer boom telescopes along its own axis. Leave some elbow
            // bend at full outreach so the grapple can still lift vertically.
            extension = telescopic ? Math.Max(0, d - (a + b) * .83f) : 0;
            b += extension;
            float shoulder = Bearing(reach) - Acos((a * a + d * d - b * b) / (2 * a * d));
            float elbow = Acos((d * d - a * a - b * b) / (2 * a * b));
            return new(yaw, shoulder - Bearing(upper), elbow - (Bearing(lower) - Bearing(upper)));
        }

        internal Vector3 Solve(AnimatedGlbModel.Pose pose, Vector3 logCenter, float jaw, float twist = 0) =>
            Solve(pose, logCenter, jaw, Matrix4.CreateRotationY(twist));

        internal Vector3 Solve(AnimatedGlbModel.Pose pose, Vector3 logCenter, float jaw, Matrix4 orientation, bool telescopic = false)
        {
            if (!Available) { Error = float.PositiveInfinity; return logCenter; }
            var hanger = orientation.Row1.Xyz * TimberSway.Hanger;
            SleeveStart = SleeveEnd = default;
            var angles = ElbowUp(logCenter + hanger, telescopic, out float extension);
            var pivot = Apply(pose, angles, jaw, orientation, extension);
            var result = pivot - hanger;
            Error = (result - logCenter).Length;
            return result;
        }
    }
}
