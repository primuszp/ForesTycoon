using System;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.Editor;

/// <summary>Draws a motion trial with the game's scene renderer into a texture, seen from an orbiting camera.</summary>
internal sealed class MotionTrialRenderer : IDisposable
{
    private int framebuffer, colour, depth, width, height;
    private Terrain terrain;
    private TerrainRenderer scene;
    private SimulationWorld shown;
    private ulong frames;
    internal int Texture => colour;
    internal bool CraneOutOfReach => scene?.CraneOutOfReach == true;

    internal void Render(MotionTrial trial, Vector2i pixels, Vector3 focus, float yaw, float tilt, float halfHeight)
    {
        if (shown != trial.World) Show(trial.World, grid: true);
        Render(trial.World, trial.Time, pixels, focus, yaw, tilt, halfHeight);
    }

    internal void Render(SimulationWorld world, double time, Vector2i pixels, Vector3 focus, float yaw, float tilt, float halfHeight, float alpha = 1)
    {
        if (pixels.X < 4 || pixels.Y < 4) return;
        if (shown != world) Show(world);
        GL.GetInteger(GetPName.DrawFramebufferBinding, out int draw); GL.GetInteger(GetPName.ReadFramebufferBinding, out int read);
        var viewport = new int[4]; GL.GetInteger(GetPName.Viewport, viewport);
        bool scissor = GL.IsEnabled(EnableCap.ScissorTest);
        try {
            Resize(pixels);
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            GL.Disable(EnableCap.ScissorTest);
            RenderDevice.InitializeFrameState();
            RenderDevice.SetViewport(width, height);
            float aspect = width / (float)height;
            RenderDevice.SetCamera(Matrix4.CreateTranslation(-focus) * Matrix4.CreateRotationZ(yaw) * Matrix4.CreateRotationX(-tilt)
                * Matrix4.CreateOrthographic(halfHeight * 2 * aspect, halfHeight * 2, -400, 400));
            GL.ClearColor(.16f, .2f, .26f, 1); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            float degrees = 180 / MathF.PI;
            scene.Draw(new RenderContext(time, (float)MotionTrial.Step, ++frames, time, (ulong)Math.Round(time / MotionTrial.Step), 1,
                false, false, 1, -tilt * degrees, yaw * degrees, -1000, -1000, 1000, 1000, height / (halfHeight * 2), alpha) { AnimationSeconds = time });
        } finally {
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw); GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
            RenderDevice.InitializeFrameState();
            RenderDevice.SetViewport(viewport[2], viewport[3]); GL.Viewport(viewport[0], viewport[1], viewport[2], viewport[3]);
            if (scissor) GL.Enable(EnableCap.ScissorTest);
        }
    }

    private void Show(SimulationWorld world, bool grid = false)
    {
        scene?.Dispose(); terrain?.Dispose(); scene = null;
        shown = world; terrain = new Terrain(world.Map) { SynchronousForestBuilds = true };
        scene = new TerrainRenderer(terrain, world.VehicleState, world.EffectState, world.Forest,
            new GraphicsSettings { ShowGrid = grid, Fog = false, Weather = false, Wildlife = false, GroundDecor = false }, logistics: world.Logistics) { Presentation = () => world.Presentation, Disasters = world.Disasters };
    }

    private void Resize(Vector2i pixels)
    {
        if (framebuffer != 0 && pixels.X == width && pixels.Y == height) return;
        width = pixels.X; height = pixels.Y;
        if (framebuffer == 0) { framebuffer = GL.GenFramebuffer(); colour = GL.GenTexture(); depth = GL.GenRenderbuffer(); }
        GL.GetInteger(GetPName.TextureBinding2D, out int texture); GL.GetInteger(GetPName.RenderbufferBinding, out int renderbuffer);
        GL.BindTexture(TextureTarget.Texture2D, colour);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Depth24Stencil8, width, height);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, colour, 0);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, RenderbufferTarget.Renderbuffer, depth);
        var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        GL.BindTexture(TextureTarget.Texture2D, texture); GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
        if (status != FramebufferErrorCode.FramebufferComplete) throw new InvalidOperationException("Mozgáspróba: " + status);
    }

    public void Dispose()
    {
        scene?.Dispose(); terrain?.Dispose(); scene = null; terrain = null; shown = null;
        if (framebuffer == 0) return;
        GL.DeleteFramebuffer(framebuffer); GL.DeleteTexture(colour); GL.DeleteRenderbuffer(depth); framebuffer = colour = depth = 0;
    }
}
