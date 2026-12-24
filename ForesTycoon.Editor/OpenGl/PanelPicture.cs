using OpenTK.Graphics.OpenGL;

namespace ForesTycoon.Editor;

/// <summary>A picture shown in a panel, as a texture; the editor's own texture binding is left as it was.</summary>
internal static class PanelPicture
{
    internal static int Upload(int width, int height, byte[] rgba)
    {
        GL.GetInteger(GetPName.TextureBinding2D, out int bound);
        int texture = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, texture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, rgba);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.BindTexture(TextureTarget.Texture2D, bound);
        return texture;
    }

    internal static void Delete(int texture) => GL.DeleteTexture(texture);
}
