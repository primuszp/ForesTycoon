using System;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering.OpenGl
{
    internal sealed class OpenGlForestStateBuffer : IForestStateBuffer
    {
        private readonly RenderResourceOwner owner = new();
        private int buffer;
        private int texture;
        internal int Texture { get { owner.CheckIfBound(); return texture; } private set => texture = value; }
        private bool disposed;
        public void SetData(Vector4[] data, int count)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            owner.Check();
            if (count < 0 || count > data.Length) throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) { ReleaseStorage(); return; }
            if (buffer == 0) buffer = GL.GenBuffer();
            if (Texture == 0) Texture = GL.GenTexture();
            GL.BindBuffer(BufferTarget.TextureBuffer, buffer);
            GL.BufferData(BufferTarget.TextureBuffer, count * 4 * sizeof(float), data, BufferUsageHint.DynamicDraw);
            OpenGlForestStateBinding.Current.Attach(Texture, buffer);
        }
        public void Dispose()
        {
            if (disposed) return;
            owner.CheckIfBound();
            disposed = true;
            ReleaseStorage();
        }

        private void ReleaseStorage()
        {
            if (Texture != 0) {
                OpenGlForestStateBinding.Current.Deleted(Texture);
                GL.DeleteTexture(Texture);
            }
            if (buffer != 0) GL.DeleteBuffer(buffer);
            Texture = buffer = 0;
        }
    }
}
