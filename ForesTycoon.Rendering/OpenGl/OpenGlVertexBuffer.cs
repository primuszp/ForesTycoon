using System;
using System.Buffers;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon.Rendering.OpenGl
{
    internal sealed class OpenGlVertexBuffer : IGeometryBufferBackend
    {
        private readonly RenderResourceOwner owner = new();
        private int vboId;
        private int eboId;
        private int vaoId;
        private int growthVbo;
        public float ForestElapsedYears { get; set; }
        public float ForestCurrentYear { get; set; }
        public IForestStateBuffer ForestState { get; set; }
        private int ForestStateTexture => ForestState is OpenGlForestStateBuffer state ? state.Texture : ForestState == null ? 0 : throw new InvalidOperationException("Forest state belongs to another backend.");
        private bool disposed;
        private int indexCount;
        private Vertex[] vertices;
        private int vertexCount;
        private int uniqueForestVertices;
        public long? ForestUploadBytes => uniqueForestVertices == 0 ? null :
            (long)uniqueForestVertices * (Vertex.Stride + ForestVertexGrowth.Stride) + (long)vertexCount * sizeof(uint);
        private readonly record struct ForestVertex(OpenTK.Mathematics.Vector3 Position, OpenTK.Mathematics.Vector3 Normal,
            uint Color, ForestVertexGrowth Growth);

        private PrimitiveType mode = PrimitiveType.Triangles;
        public ReadOnlySpan<Vertex> CpuVertices => vertices;

        private int VboId { get { ThrowIfDisposed(); return vboId != 0 ? vboId : vboId = GL.GenBuffer(); } }
        private int EboId { get { ThrowIfDisposed(); return eboId != 0 ? eboId : eboId = GL.GenBuffer(); } }

        private int VaoId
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
            uniqueForestVertices = 0;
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

        public void SetForestGrowth(ForestVertexGrowth[] data)
        {
            ThrowIfDisposed();
            if (data.Length != vertexCount) throw new ArgumentException("Growth metadata must match the vertex count.", nameof(data));
            if (growthVbo == 0) growthVbo = GL.GenBuffer();
            GL.BindVertexArray(VaoId);
            GL.BindBuffer(BufferTarget.ArrayBuffer, growthVbo);
            GL.BufferData(BufferTarget.ArrayBuffer, new IntPtr(data.Length * ForestVertexGrowth.Stride), data, BufferUsageHint.StaticDraw);
            ConfigureGrowthAttributes();
            GL.BindVertexArray(0);
        }

        // A replacement forest mesh is not drawn until its owner publishes it. Stream
        // bounded pages directly from the build streams, avoiding whole-mesh array copies.
        public IEnumerable<bool> UploadForestPages(MeshPages<Vertex> data, ForestGrowthRuns growth)
        {
            ThrowIfDisposed();
            if (data.Count != growth.Count) throw new ArgumentException("Growth metadata must match vertices.");
            var page = data.Count == 0 ? Array.Empty<ForestVertexGrowth>()
                : ArrayPool<ForestVertexGrowth>.Shared.Rent(Math.Min(data.Count, MeshPages<Vertex>.PageSize));
            try {
                foreach (bool step in UploadForest(data, growth, page)) yield return step;
            }
            finally { if (page.Length > 0) ArrayPool<ForestVertexGrowth>.Shared.Return(page); }
        }

        private IEnumerable<bool> UploadForest(MeshPages<Vertex> data, ForestGrowthRuns growth, ForestVertexGrowth[] page)
        {
            int count = data.Count;
            uint[] indices = null;
            uint unique = 0;
            vertexCount = indexCount = 0; vertices = null;
            uniqueForestVertices = 0;
            // Match every shader input, including the owning tree and growth slot. The index
            // stream keeps the original triangle and tile ranges, including after harvesting.
            if (count >= 1024) {
                const int group = 2048;
                indices = new uint[count];
                var local = new Dictionary<ForestVertex, uint>(Math.Min(group, count));
                for (int first = 0; first < count; first += group) {
                    local.Clear();
                    int length = Math.Min(group, count - first);
                    growth.CopyTo(first, page.AsSpan(0, length));
                    IndexPage(data.PageAt(first)[..length], page.AsSpan(0, length), indices.AsSpan(first, length), local, ref unique);
                    yield return true;
                }
                if (unique * (long)(Vertex.Stride + ForestVertexGrowth.Stride) + count * (long)sizeof(uint)
                    >= count * (long)(Vertex.Stride + ForestVertexGrowth.Stride)) indices = null;
            }

            // The mesh becomes drawable only after its last page.
            var transfer = indices == null ? UploadDirectForest(data, growth, page) : UploadIndexedForest(data, growth, page, indices, (int)unique);
            foreach (bool step in transfer) yield return step;
        }

        private static void IndexPage(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<ForestVertexGrowth> metadata,
            Span<uint> indices, Dictionary<ForestVertex, uint> local, ref uint unique)
        {
            for (int i = 0; i < vertices.Length; i++) {
                ref readonly var v = ref vertices[i];
                var key = new ForestVertex(v.Position, v.Normal, v.Color, metadata[i]);
                if (!local.TryGetValue(key, out uint index)) local.Add(key, index = unique++);
                indices[i] = index;
            }
        }

        private static unsafe void WriteNewRange<T>(BufferTarget target, int first, ReadOnlySpan<T> page) where T : unmanaged
        {
            fixed (T* source = page)
                GL.BufferSubData(target, (IntPtr)checked((long)first * sizeof(T)), checked(page.Length * sizeof(T)), (IntPtr)source);
        }

        private IEnumerable<bool> UploadDirectForest(MeshPages<Vertex> data, ForestGrowthRuns growth, ForestVertexGrowth[] page)
        {
            const int pageVertices = MeshPages<Vertex>.PageSize;
            int count = data.Count;
            GL.BindVertexArray(VaoId);
            GL.BindBuffer(BufferTarget.ArrayBuffer, VboId);
            GL.BufferData(BufferTarget.ArrayBuffer, count * Vertex.Stride, IntPtr.Zero, BufferUsageHint.StaticDraw);
            ConfigureVertexAttributes();
            GL.BindVertexArray(0);
            yield return true;

            for (int offset = 0; offset < count; offset += pageVertices)
            {
                ThrowIfDisposed();
                GL.BindBuffer(BufferTarget.ArrayBuffer, VboId);
                WriteNewRange<Vertex>(BufferTarget.ArrayBuffer, offset, data.PageAt(offset));
                yield return true;
            }
            ThrowIfDisposed();
            if (growthVbo == 0) growthVbo = GL.GenBuffer();
            GL.BindVertexArray(VaoId);
            GL.BindBuffer(BufferTarget.ArrayBuffer, growthVbo);
            GL.BufferData(BufferTarget.ArrayBuffer, count * ForestVertexGrowth.Stride, IntPtr.Zero, BufferUsageHint.StaticDraw);
            ConfigureGrowthAttributes();
            GL.BindVertexArray(0);
            yield return true;

            for (int offset = 0; offset < count; offset += pageVertices)
            {
                ThrowIfDisposed();
                GL.BindBuffer(BufferTarget.ArrayBuffer, growthVbo);
                int length = Math.Min(pageVertices, count - offset);
                growth.CopyTo(offset, page.AsSpan(0, length));
                WriteNewRange<ForestVertexGrowth>(BufferTarget.ArrayBuffer, offset, page.AsSpan(0, length));
                yield return true;
            }
            ThrowIfDisposed(); vertexCount = count;
        }

        private IEnumerable<bool> UploadIndexedForest(MeshPages<Vertex> data, ForestGrowthRuns growth, ForestVertexGrowth[] page, uint[] indices, int unique)
        {
            const int pageSize = MeshPages<Vertex>.PageSize;
            ThrowIfDisposed();
            if (growthVbo == 0) growthVbo = GL.GenBuffer();
            GL.BindVertexArray(VaoId);
            GL.BindBuffer(BufferTarget.ArrayBuffer, VboId);
            GL.BufferData(BufferTarget.ArrayBuffer, unique * Vertex.Stride, IntPtr.Zero, BufferUsageHint.StaticDraw);
            ConfigureVertexAttributes();
            GL.BindBuffer(BufferTarget.ArrayBuffer, growthVbo);
            GL.BufferData(BufferTarget.ArrayBuffer, unique * ForestVertexGrowth.Stride, IntPtr.Zero, BufferUsageHint.StaticDraw);
            ConfigureGrowthAttributes();
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, EboId);
            GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(uint), IntPtr.Zero, BufferUsageHint.StaticDraw);
            GL.BindVertexArray(0);
            yield return true;
            var positions = new Vertex[pageSize];
            // Compaction writes towards the front, so the unpacked growth page can be reused in place.
            int written = 0;
            for (int first = 0; first < indices.Length; first += pageSize) {
                ThrowIfDisposed();
                int length = Math.Min(pageSize, indices.Length - first);
                growth.CopyTo(first, page.AsSpan(0, length));
                int added = Compact(data.PageAt(first), page.AsSpan(0, length), indices.AsSpan(first, length), written, positions);
                GL.BindVertexArray(VaoId);
                WriteNewRange<uint>(BufferTarget.ElementArrayBuffer, first, indices.AsSpan(first, length));
                if (added > 0) {
                    GL.BindBuffer(BufferTarget.ArrayBuffer, VboId);
                    WriteNewRange<Vertex>(BufferTarget.ArrayBuffer, written, positions.AsSpan(0, added));
                    GL.BindBuffer(BufferTarget.ArrayBuffer, growthVbo);
                    WriteNewRange<ForestVertexGrowth>(BufferTarget.ArrayBuffer, written, page.AsSpan(0, added));
                    written += added;
                }
                GL.BindVertexArray(0);
                yield return true;
            }
            uniqueForestVertices = unique;
            vertexCount = indexCount = indices.Length;
            vertices = null;
        }

        private static int Compact(ReadOnlySpan<Vertex> data, Span<ForestVertexGrowth> growth,
            ReadOnlySpan<uint> indices, int written, Span<Vertex> positions)
        {
            int added = 0;
            for (int i = 0; i < indices.Length; i++) {
                if (indices[i] != written + added) continue;
                positions[added] = data[i];
                growth[added] = growth[i];
                added++;
            }
            return added;
        }

        // Both direct uploads and page uploads must use the same shader layout.
        private static void ConfigureVertexAttributes()
        {
            GL.EnableVertexAttribArray(0);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, Vertex.Stride, 0);
            GL.EnableVertexAttribArray(1);
            GL.VertexAttribPointer(1, 4, VertexAttribPointerType.UnsignedByte, true, Vertex.Stride, 6 * sizeof(float));
            GL.EnableVertexAttribArray(2);
            GL.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, Vertex.Stride, 3 * sizeof(float));
        }

        private static void ConfigureGrowthAttributes()
        {
            GL.EnableVertexAttribArray(3);
            GL.VertexAttribPointer(3, 3, VertexAttribPointerType.Float, false, ForestVertexGrowth.Stride, 0);
            GL.EnableVertexAttribArray(4);
            GL.VertexAttribPointer(4, 3, VertexAttribPointerType.Float, false, ForestVertexGrowth.Stride, 3 * sizeof(float));
            GL.EnableVertexAttribArray(5);
            GL.VertexAttribPointer(5, 1, VertexAttribPointerType.Float, false, ForestVertexGrowth.Stride, 6 * sizeof(float));
        }

        public void DrawArray(bool useGeometryShader) => DrawRange(0, vertexCount, useGeometryShader);

        public void DrawRange(int first, int count, bool useGeometryShader)
        {
            ThrowIfDisposed();
            if (first < 0 || count < 0 || first > vertexCount - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (count == 0) return;

            UseDrawProgram(useGeometryShader);
            GL.BindVertexArray(VaoId);
            if (uniqueForestVertices != 0) GL.DrawElements(mode, count, DrawElementsType.UnsignedInt, (IntPtr)(first * sizeof(uint)));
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
            if (uniqueForestVertices != 0) {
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

        public void Dispose()
        {
            if (disposed) return;
            owner.CheckIfBound();
            disposed = true;
            if (vboId != 0) { GL.DeleteBuffers(1, ref vboId); vboId = 0; }
            if (eboId != 0) { GL.DeleteBuffers(1, ref eboId); eboId = 0; }
            if (vaoId != 0) { GL.DeleteVertexArray(vaoId); vaoId = 0; }
            if (growthVbo != 0) { GL.DeleteBuffers(1, ref growthVbo); growthVbo = 0; }
            vertices = null;
            vertexCount = indexCount = 0;
        }

        private void UseDrawProgram(bool selectProgram)
        {
            if (mode == PrimitiveType.Lines) {
                if (selectProgram) RenderDevice.UseScreenLineShader(RenderDevice.Environment.StrokeWidthPixels);
                return;
            }
            if (selectProgram) RenderDevice.UseGeometryShader();
            ApplyForestState();
        }

        private void ApplyForestState()
        {
            GlProgram.ApplyForestState(growthVbo != 0 ? ForestElapsedYears : 0,
                ForestCurrentYear, ForestStateTexture);
        }

        public void ReadVertices(Vertex[] destination)
        {
            ThrowIfDisposed();
            if (destination.Length != vertexCount) throw new ArgumentException("Readback must match the vertex count.", nameof(destination));
            if (vertexCount == 0) return;
            GL.BindBuffer(BufferTarget.ArrayBuffer, VboId);
            if (uniqueForestVertices == 0) {
                GL.GetBufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, vertexCount * Vertex.Stride, destination);
                return;
            }
            var packed = new Vertex[uniqueForestVertices];
            var indices = new uint[vertexCount];
            GL.GetBufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, packed.Length * Vertex.Stride, packed);
            GL.BindVertexArray(VaoId);
            GL.GetBufferSubData(BufferTarget.ElementArrayBuffer, IntPtr.Zero, indices.Length * sizeof(uint), indices);
            GL.BindVertexArray(0);
            for (int i = 0; i < indices.Length; i++) destination[i] = packed[indices[i]];
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(VertexBuffer));
            owner.Check();
        }
    }
}
