using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering.OpenGl;

/// <summary>Owns the forest texture unit and its complete fallback in one native context.</summary>
internal sealed class OpenGlForestStateBinding
{
    internal const int Unit = 7;
    internal static OpenGlForestStateBinding Current => RenderDevice.GetState(typeof(OpenGlForestStateBinding), static () => new OpenGlForestStateBinding());
    private int bound, fallback;

    internal void Use(int texture)
    {
        if (texture == 0)
        {
            if (fallback == 0)
            {
                int buffer = GL.GenBuffer();
                fallback = GL.GenTexture();
                GL.BindBuffer(BufferTarget.TextureBuffer, buffer);
                var texels = new Vector4[4];
                GL.BufferData(BufferTarget.TextureBuffer, texels.Length * Vector4.SizeInBytes, texels, BufferUsageHint.StaticDraw);
                Attach(fallback, buffer);
                RenderDevice.Disposing += () => { GL.DeleteTexture(fallback); GL.DeleteBuffer(buffer); };
            }
            texture = fallback;
        }
        if (texture == bound) return;
        GL.ActiveTexture(TextureUnit.Texture0 + Unit);
        GL.BindTexture(TextureTarget.TextureBuffer, texture);
        GL.ActiveTexture(TextureUnit.Texture0);
        bound = texture;
    }

    internal void Attach(int texture, int buffer)
    {
        GL.ActiveTexture(TextureUnit.Texture0 + Unit);
        GL.BindTexture(TextureTarget.TextureBuffer, texture);
        GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.Rgba32f, buffer);
        GL.ActiveTexture(TextureUnit.Texture0);
        bound = texture;
    }

    internal void Deleted(int texture)
    {
        if (bound == texture) bound = 0;
    }
}
