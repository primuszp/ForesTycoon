using System;
using System.Buffers;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using ForesTycoon.Rendering.OpenGl;

namespace ForesTycoon.OpenGl
{
    /// <summary>A mesh whose vertices also carry their tree's growth, so the shader ages, tints and sways it.</summary>
    internal sealed class OpenGlForestMesh : OpenGlVertexBuffer, IForestMeshBackend
    {
        private int growthVbo;
        public float ElapsedYears { get; set; }
        public float CurrentYear { get; set; }
        public IForestStateBuffer State { get; set; }
        private int StateTexture => State is OpenGlForestStateBuffer state ? state.Texture : State == null ? 0 : throw new InvalidOperationException("Forest state belongs to another backend.");
        public long? PackedBytes => packedVertices == 0 ? null :
            (long)packedVertices * (Vertex.Stride + ForestVertexGrowth.Stride) + (long)vertexCount * sizeof(uint);
        private readonly record struct ForestVertex(OpenTK.Mathematics.Vector3 Position, OpenTK.Mathematics.Vector3 Normal,
            uint Color, ForestVertexGrowth Growth);

        internal OpenGlForestMesh() : base(PrimitiveTopology.Triangles) { }

        public void SetGrowth(ForestVertexGrowth[] data)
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
        public IEnumerable<bool> UploadPages(MeshPages<Vertex> data, ForestGrowthRuns growth)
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
            packedVertices = 0;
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
            packedVertices = unique;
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

        private static unsafe void WriteNewRange<T>(BufferTarget target, int first, ReadOnlySpan<T> page) where T : unmanaged
        {
            fixed (T* source = page)
                GL.BufferSubData(target, (IntPtr)checked((long)first * sizeof(T)), checked(page.Length * sizeof(T)), (IntPtr)source);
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

        private protected override void UseDrawProgram(bool selectProgram)
        {
            if (selectProgram) OpenGlForestPlainProgram.UseScene();
            GL.GetInteger(GetPName.CurrentProgram, out int program);
            OpenGlForestUniforms.Apply(program, growthVbo != 0 ? ElapsedYears : 0, CurrentYear, StateTexture);
        }

        public override void Dispose()
        {
            base.Dispose();
            if (growthVbo != 0) { GL.DeleteBuffer(growthVbo); growthVbo = 0; }
        }
    }
}
