using System;
using System.Collections.Generic;
using System.IO;
using OpenTK.Mathematics;
namespace ForesTycoon
{
    // Ambient wildlife: deterministic from habitat/seed and simulation time, no frame-time AI.
    internal sealed class WildlifeRenderer : IDisposable
    {
        private AnimatedGlbModel model;
        private AnimatedModelRenderer renderer;
        private WildlifeAnimationPlayer animation;
        private string attemptedRevision;
        internal Func<ForesTycoon.Rules.PresentationProfile> Bindings { get; set; }
        internal string BindingError { get; private set; }
        private readonly Dictionary<int,AnimatedGlbModel.Pose> poses=new();
        private readonly WildlifeSystem simulation;
        internal WildlifeRenderer(WildlifeSystem simulation) { this.simulation = simulation; }
        internal int Count => simulation.Animals.Count;
        internal bool TryGetPosition(out Vector3 position) {
            position = Count > 0 ? simulation.Animals[0].Position : Vector3.Zero; return Count > 0;
        }
        internal static readonly Matrix4 Axis=Matrix4.CreateRotationX(MathF.PI/2)*Matrix4.CreateRotationZ(MathF.PI/2);
        internal void Draw(Terrain terrain,ForestSystem forest,GraphicsSettings settings,RenderContext context)
        {
            if(!settings.Wildlife)return;
            if(Count==0)return;
            var profile = Bindings?.Invoke() ?? ForesTycoon.Rules.PresentationProfile.Default;
            if (attemptedRevision != profile.AnimationRevision) {
                attemptedRevision = profile.AnimationRevision;
                try {
                    var next = new WildlifeAnimationPlayer(profile);
                    renderer?.Dispose(); renderer = null; poses.Clear();
                    animation = next; model = next.Model; BindingError = null;
                } catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or ArgumentException) {
                    BindingError = error.Message;
                    Console.Error.WriteLine("Wildlife animation binding rejected: " + error.Message);
                }
            }
            if (model == null) return;
            renderer??=new AnimatedModelRenderer(model);
            int outlineBudget=settings.Enhanced&&settings.WildlifeOutlines&&context.PixelsPerWorldUnit>=7&&RenderDevice.Visuals?.ShadowPass!=true
                ? settings.Quality==GraphicsQuality.High?8:settings.Quality==GraphicsQuality.Medium?4:0 :0;
            using var state=renderer.BeginBatch();
            float alpha=(float)Math.Clamp(context.InterpolationAlpha,0,1);
            foreach(var animal in simulation.Animals)
            {
                float turn=MathF.Atan2(MathF.Sin(animal.Yaw-animal.PreviousYaw),MathF.Cos(animal.Yaw-animal.PreviousYaw));
                float yaw=animal.PreviousYaw+turn*alpha;
                Vector3 position=Vector3.Lerp(animal.PreviousPosition,animal.Position,alpha);
                if(!terrain.TryGetVisualGround(position.X,position.Y,out float z))continue;position.Z=z+0.02f;
                if(RenderDevice.Visuals?.ShadowPass!=true&&!RenderDevice.Visibility.SphereVisible(position+new Vector3(0,0,1.5f),3.5f))continue;
                if(!poses.TryGetValue(animal.Id,out var pose))poses.Add(animal.Id,pose=model.CreatePose());
                // Cross-fade per-node TRS; rigid antlers follow their animated parent too.
                // Idle follows the real animation clock: late ticks under fast-forward must not freeze the herd.
                double age = AnimationClock.Seconds(context);
                double walkTime = animal.PreviousWalkTime + (animal.WalkTime - animal.PreviousWalkTime) * alpha;
                animation.Sample(pose, age + animal.Seed % 100, walkTime, animal.Blend);
                Vector3 forward=new(MathF.Cos(yaw),MathF.Sin(yaw),0),left=new(-MathF.Sin(yaw),MathF.Cos(yaw),0);
                if(terrain.TryGetVisualGround(position.X+forward.X*0.8f,position.Y+forward.Y*0.8f,out float front)&&
                    terrain.TryGetVisualGround(position.X-forward.X*0.8f,position.Y-forward.Y*0.8f,out float back))forward.Z=(front-back)/1.6f;
                if(terrain.TryGetVisualGround(position.X+left.X*0.45f,position.Y+left.Y*0.45f,out float side)&&
                    terrain.TryGetVisualGround(position.X-left.X*0.45f,position.Y-left.Y*0.45f,out float other))left.Z=(side-other)/0.9f;
                forward.Normalize();Vector3 up=Vector3.Cross(forward,left).Normalized();left=Vector3.Cross(up,forward).Normalized();
                Matrix4 placement=new(new Vector4(forward,0),new Vector4(left,0),new Vector4(up,0),new Vector4(position,1));
                Matrix4 transform=Axis*Matrix4.CreateScale(DioramaScale.Elk)*placement;
                renderer.Draw(pose,transform,settings,outlineBudget>0?0.7f/context.PixelsPerWorldUnit:0,sharedState:state);
                if(outlineBudget>0)outlineBudget--;
            }
        }
        public void Dispose(){renderer?.Dispose();renderer=null;model=null;animation=null;attemptedRevision=null;poses.Clear();}
    }
}
