using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>The destination and composition of one world frame. A default value uses the caller's target.</summary>
internal readonly record struct SceneFrameOutput(
    DioramaPostProcess Diorama, int Width, int Height, float DpiScale, Vector4 ClearColor,
    Action UpdateFocus = null)
{
    internal ISceneDepthSource Begin(GraphicsSettings graphics)
    {
        RenderDevice.Environment.PixelScale = DpiScale > 0 && float.IsFinite(DpiScale) ? DpiScale : 1;
        if (Diorama == null) return null;
        bool active = Diorama.Begin(graphics, Width, Height);
        RenderDevice.Clear(ClearColor);
        if (active) Diorama.DrawBackdrop(graphics, ClearColor.Xyz);
        return Diorama.DepthSource;
    }

    internal void Compose(GraphicsSettings graphics, RenderContext context)
    {
        RenderPipeline.PassProbe?.Invoke("viewport.diorama", true);
        try
        {
            if (Diorama?.Active == true)
            {
                if (graphics.Enhanced && graphics.Diorama) UpdateFocus?.Invoke();
                Diorama.End(graphics, context.PixelsPerWorldUnit, DpiScale, (float)context.TotalTimeSeconds);
            }
        }
        finally { RenderPipeline.PassProbe?.Invoke("viewport.diorama", false); }
    }

    internal void Abort() => Diorama?.Abort();
}
