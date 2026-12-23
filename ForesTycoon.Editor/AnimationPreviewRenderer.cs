using System;
using ForesTycoon.Models;
using OpenTK.Mathematics;

namespace ForesTycoon.Editor;

/// <summary>Editor-only offscreen adapter using the game's model renderer and animation sampler.</summary>
internal sealed class AnimationPreviewRenderer : IDisposable
{
    private readonly WildlifeAnimationPlayer player;
    private readonly AnimatedGlbModel.Pose pose;
    private readonly AnimatedModelRenderer renderer;
    private readonly PreviewTarget target = new();
    internal int Texture => target.Texture;
    internal AnimationPreviewRenderer(WildlifeAnimationPlayer player)
    {
        this.player = player; pose = player.Model.CreatePose(); renderer = new(player.Model);
    }
    internal void Render(double time, float blend)
    {
        player.Sample(pose, time, time, blend);
        target.Render(() => {
            Matrix4 camera = Matrix4.CreateTranslation(0, 0, -1.5f) * Matrix4.CreateRotationZ(-.6f)
                * Matrix4.CreateRotationX(-MathF.PI / 3) * Matrix4.CreateOrthographic(8, 5, -100, 100);
            var frame = new ModelRenderFrame(new(camera, Matrix4.Identity, Vector4.Zero, 45, 55, true, false, false, true), true, 0);
            renderer.Draw(pose, WildlifeRenderer.Axis, frame);
        });
    }
    public void Dispose() { renderer.Dispose(); target.Dispose(); }
}
