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
        internal float Error { get; private set; }
        internal bool Available => Array.TrueForAll(joints, i => i >= 0);
        internal ForwarderCraneRig(AnimatedGlbModel model)
        {
            this.model=model;
            string[] names={"knee_1","knee_2","knee_3","knee_4","knee_5","calw.L","claw,R"};
            for(int i=0;i<names.Length;i++) joints[i]=Array.FindIndex(model.Nodes,n=>n.Name==names[i]);
            var p=model.CreatePose();p.Evaluate(null,0);rest=(Matrix4[])p.World.Clone();
        }
        private Vector3 Apply(AnimatedGlbModel.Pose p, Vector3 angles, float jaw, float telescope = 1)
        {
            foreach(int i in model.Order) {
                var n=model.Nodes[i];Matrix4 local=n.Matrix??Matrix4.CreateScale(n.Scale)*Matrix4.CreateFromQuaternion(n.Rotation)*Matrix4.CreateTranslation(n.Translation);
                if(i==joints[0])local=Matrix4.CreateRotationY(angles.X)*local;
                if(i==joints[1])local=Matrix4.CreateRotationZ(angles.Y)*local;
                // Blender bones run along their own Y: stretching it slides the outer boom out like a telescope.
                if(i==joints[2])local=Matrix4.CreateScale(1,telescope,1)*Matrix4.CreateRotationZ(angles.Z)*local;
                if(i==joints[5])local=Matrix4.CreateRotationX(jaw)*local;
                if(i==joints[6])local=Matrix4.CreateRotationX(-jaw)*local;
                Matrix4 world=n.Parent<0?local:local*p.World[n.Parent];
                if(i==joints[3]||i==joints[4]) {
                    var at=world.Row3;
                    world=rest[i];world.Row3=new Vector4(0,0,0,1);
                    if(i==joints[3])world*=Matrix4.CreateRotationY(angles.X);
                    world.Row3=at;
                }
                p.World[i]=world;
            }
            return p.World[joints[4]].Row3.Xyz;
        }
        internal void Hide(AnimatedGlbModel.Pose pose)
        {
            foreach (int i in joints) pose.World[i] = Matrix4.CreateScale(0);
        }

        // Solve in the vertical plane of the boom. The upper intersection keeps the elbow
        // above the load even after reaching past the limit or resuming from a save.
        /// <summary>How far the outer boom may slide out past its drawn length to reach a log.</summary>
        private const float Telescope = 1.6f;

        private Vector3 ElbowUp(Vector3 target, out float telescope)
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
            telescope = Math.Clamp((d / .98f - a) / b, 1, Telescope); b *= telescope;
            float shoulder = Bearing(reach) - Acos((a * a + d * d - b * b) / (2 * a * d));
            float elbow = Acos((d * d - a * a - b * b) / (2 * a * b));
            return new(yaw, shoulder - Bearing(upper), elbow - (Bearing(lower) - Bearing(upper)));
        }

        internal Vector3 Solve(AnimatedGlbModel.Pose pose, Vector3 logCenter, float jaw, float twist=0, Vector3 lean=default)
        {
            if(!Available){pose.Evaluate(null,0);Error=float.PositiveInfinity;return logCenter;}
            Vector3 target=logCenter+new Vector3(0,.6f,0);
            Vector3 pivot = Apply(pose, ElbowUp(target, out float telescope), jaw, telescope);
            if (twist != 0) {
                var rotate = Matrix4.CreateTranslation(-pivot) * Matrix4.CreateRotationY(twist) * Matrix4.CreateTranslation(pivot);
                for (int i = 4; i <= 6; i++) pose.World[joints[i]] *= rotate;
            }
            // The grapple leans with the hanging log; the arm above it does not.
            if (lean.LengthSquared > 1e-10f) {
                var turn = Matrix4.CreateTranslation(-pivot) * Matrix4.CreateFromAxisAngle(lean.Normalized(), lean.Length) * Matrix4.CreateTranslation(pivot);
                for (int i = 4; i <= 6; i++) pose.World[joints[i]] *= turn;
            }
            Vector3 result = pivot - new Vector3(0,.6f,0);
            Error = (result - logCenter).Length;
            return result;
        }
    }
}
