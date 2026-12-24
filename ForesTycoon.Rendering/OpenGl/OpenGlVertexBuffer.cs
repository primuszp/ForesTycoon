using System;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon.Rendering.OpenGl
{
    internal class OpenGlVertexBuffer : IGeometryBufferBackend
    {
        private readonly RenderResourceOwner owner = new();
        private int vboId;
        private int eboId;
        private int vaoId;
        private bool disposed;
        private protected int indexCount;
        private protected Vertex[] vertices;
        private protected int vertexCount;
        /// <summary>Stored vertices when equal ones are shared through the index buffer; ranges then count indices.</summary>
        private protected int packedVertices;
        private PrimitiveType mode = PrimitiveType.Triangles;
        public ReadOnlySpan<Vertex> CpuVertices => vertices;

        private protected int VboId { get { ThrowIfDisposed(); return vboId != 0 ? vboId : vboId = GL.GenBuffer(); } }
        private protected int EboId { get { ThrowIfDisposed(); return eboId != 0 ? eboId : eboId = GL.GenBuffer(); } }

        private protected int VaoId
        {
            get
            {
                ThrowIfDisposed();
                if (vaoId == 0) vaoId = GL.GenVertexArray();
                return vaoId;
            }
        }

        internal OpenGlVertexBuffer(PrimitiveTopology topology)
        {
            this.mode = OpenGlConversions.Topology(topology);
        }

        public void SetData(Vertex[] data, bool retainCpuCopy = true)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(data);
            packedVertices = 0;
            vertices = retainCpuCopy ? data : null;
            vertexCount = data.Length;
            GL.BindVertexArray(VaoId);
            GL.BindBuffer(BufferTarget.ArrayBuffer, VboId);
            GL.BufferData(BufferTarget.ArrayBuffer, new IntPtr(data.Length * Vertex.Stride), data, BufferUsageHint.StaticDraw);
            ConfigureVertexAttributes();
            GL.BindVertexArray(0);
        }

        public void SetElements(uint[] data)
        {
            ThrowIfDisposed();
            ArgumentNullException.ThrowIfNull(data);
            indexCount = data.Length;
            GL.BindVertexArray(VaoId);
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, EboId);
            GL.BufferData(BufferTarget.ElementArrayBuffer, new IntPtr(data.Length * sizeof(uint)), data, BufferUsageHint.StaticDraw);
            GL.BindVertexArray(0);
        }

        // A derived mesh uploading in pages must use the same shader layout.
        private protected static void ConfigureVertexAttributes()
        {
            GL.EnableVertexAttribArray(0);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, Vertex.Stride, 0);
            GL.EnableVertexAttribArray(1);
            GL.VertexAttribPointer(1, 4, VertexAttribPointerType.UnsignedByte, true, Vertex.Stride, 6 * sizeof(float));
            GL.EnableVertexAttribArray(2);
            GL.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, Vertex.Stride, 3 * sizeof(float));
        }

        public void DrawArray(bool useGeometryShader) => DrawRange(0, vertexCount, useGeometryShader);

        public void DrawRange(int first, int count, bool useGeometryShader)
        {
            ThrowIfDisposed();
            if (first < 0 || count < 0 || first > vertexCount - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) return;

            UseDrawProgram(useGeometryShader);
            GL.BindVertexArray(VaoId);
            if (packedVertices != 0) GL.DrawElements(mode, count, DrawElementsType.UnsignedInt, (IntPtr)(first * sizeof(uint)));
            else GL.DrawArrays(mode, first, count);
            RenderMetrics.RecordDraw(count);
            GL.BindVertexArray(0);
        }

        private IntPtr[] elementOffsets = Array.Empty<IntPtr>();
        public void DrawRanges(int[] starts, int[] lengths, int ranges, bool useGeometryShader)
        {
            ThrowIfDisposed();
            if (ranges == 0) return;
            if (ranges == 1) { DrawRange(starts[0], lengths[0], useGeometryShader); return; }
            int submitted = 0;
            for (int i = 0; i < ranges; i++) {
                if (starts[i] < 0 || lengths[i] < 0 || starts[i] > vertexCount - lengths[i]) throw new ArgumentOutOfRangeException(nameof(lengths));
                submitted += lengths[i];
            }
            UseDrawProgram(useGeometryShader);
            GL.BindVertexArray(VaoId);
            if (packedVertices != 0) {
                if (elementOffsets.Length < ranges) Array.Resize(ref elementOffsets, ranges);
                for (int i = 0; i < ranges; i++) elementOffsets[i] = (IntPtr)(starts[i] * sizeof(uint));
                GL.MultiDrawElements(mode, lengths, DrawElementsType.UnsignedInt, elementOffsets, ranges);
            } else GL.MultiDrawArrays(mode, starts, lengths, ranges);
            GL.BindVertexArray(0);
            RenderMetrics.RecordDraw(submitted);
        }

        public void DrawElements()
        {
            ThrowIfDisposed();
            if (vertexCount == 0 || indexCount == 0) return;

            UseDrawProgram(true);
            GL.BindVertexArray(VaoId);
            GL.DrawElements(mode, indexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);
            RenderMetrics.RecordDraw(indexCount);
            GL.BindVertexArray(0);
        }

        public virtual void Dispose()
        {
            if (disposed) return;
            owner.CheckIfBound();
            disposed = true;
            if (vboId != 0) { GL.DeleteBuffers(1, ref vboId); vboId = 0; }
            if (eboId != 0) { GL.DeleteBuffers(1, ref eboId); eboId = 0; }
            if (vaoId != 0) { GL.DeleteVertexArray(vaoId); vaoId = 0; }
            vertices = null;
            vertexCount = indexCount = packedVertices = 0;
        }

        private protected virtual void UseDrawProgram(bool selectProgram)
        {
            if (mode == PrimitiveType.Lines) {
                if (selectProgram) RenderDevice.UseScreenLineShader(RenderDevice.Environment.StrokeWidthPixels);
                return;
            }
            if (selectProgram) RenderDevice.UseGeometryShader();
        }

        public void ReadVertices(Vertex[] destination)
        {
            ThrowIfDisposed();
            if (destination.Length != vertexCount) throw new ArgumentException("Readback must match the vertex count.", nameof(destination));
            if (vertexCount == 0) return;
            GL.BindBuffer(BufferTarget.ArrayBuffer, VboId);
            if (packedVertices == 0) {
                GL.GetBufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, vertexCount * Vertex.Stride, destination);
                return;
            }
            var packed = new Vertex[packedVertices];
            var indices = new uint[vertexCount];
            GL.GetBufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, packed.Length * Vertex.Stride, packed);
            GL.BindVertexArray(VaoId);
            GL.GetBufferSubData(BufferTarget.ElementArrayBuffer, IntPtr.Zero, indices.Length * sizeof(uint), indices);
            GL.BindVertexArray(0);
            for (int i = 0; i < indices.Length; i++) destination[i] = packed[indices[i]];
        }

        private protected void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(VertexBuffer));
            owner.Check();
        }
    }
}
