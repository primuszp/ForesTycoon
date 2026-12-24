using System;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon.Editor;

/// <summary>An offscreen picture for a panel; drawing it leaves the editor's own GL state as it was.</summary>
internal sealed class PreviewTarget : IDisposable
{
    private int framebuffer, colour, depth;
    private readonly int[] viewport = new int[4];
    private readonly float[] clear = new float[4];
    internal int Texture => colour;
    internal const int Width = 640, Height = 400;

    internal void Render(Action drawScene)
    {
        if (!RenderDevice.Ready) return;
        GL.GetInteger(GetPName.DrawFramebufferBinding, out int draw);
        GL.GetInteger(GetPName.ReadFramebufferBinding, out int read);
        GL.GetInteger(GetPName.Viewport, viewport);
        GL.GetInteger(GetPName.TextureBinding2D, out int texture);
        GL.GetInteger(GetPName.RenderbufferBinding, out int renderbuffer);
        bool scissor = GL.IsEnabled(EnableCap.ScissorTest);
        bool depthTest = GL.IsEnabled(EnableCap.DepthTest);
        GL.GetBoolean(GetPName.DepthWritemask, out bool depthMask);
        GL.GetFloat(GetPName.ColorClearValue, clear);
        try {
            if (framebuffer == 0) {
                framebuffer = GL.GenFramebuffer(); colour = GL.GenTexture(); depth = GL.GenRenderbuffer();
                GL.BindTexture(TextureTarget.Texture2D, colour);
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, Width, Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
                GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, Width, Height);
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
                GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, colour, 0);
                GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depth);
                if (GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != FramebufferErrorCode.FramebufferComplete)
                    throw new InvalidOperationException("Nem hozható létre az előnézet.");
            }
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer); GL.Viewport(0, 0, Width, Height);
            GL.Disable(EnableCap.ScissorTest); GL.Enable(EnableCap.DepthTest); GL.DepthMask(true);
            GL.ClearColor(.07f, .09f, .075f, 1); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            drawScene();
        } finally {
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw); GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
            GL.Viewport(viewport[0], viewport[1], viewport[2], viewport[3]);
            GL.BindTexture(TextureTarget.Texture2D, texture); GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
            if (scissor) GL.Enable(EnableCap.ScissorTest); else GL.Disable(EnableCap.ScissorTest);
            if (depthTest) GL.Enable(EnableCap.DepthTest); else GL.Disable(EnableCap.DepthTest);
            GL.DepthMask(depthMask); GL.ClearColor(clear[0], clear[1], clear[2], clear[3]);
        }
    }
    public void Dispose()
    {
        if (framebuffer != 0) { GL.DeleteFramebuffer(framebuffer); GL.DeleteTexture(colour); GL.DeleteRenderbuffer(depth); framebuffer = colour = depth = 0; }
    }
}
