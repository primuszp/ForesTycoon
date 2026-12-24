using System;
namespace ForesTycoon.Rendering
{
    public class VertexBuffer : IDisposable
    {
        private readonly IGeometryBufferBackend backend;
        private readonly RenderEnvironment owner;
        protected long vertexBytes, elementBytes, extraBytes; // extra: streams a derived mesh adds
        public int VertexCount => (int)(vertexBytes / Vertex.Stride);
        public long GpuPayloadBytes => backend.PackedBytes ?? (vertexBytes + elementBytes + extraBytes);
        public long CpuPayloadBytes => (long)backend.CpuVertices.Length * Vertex.Stride;
        public VertexBuffer(PrimitiveTopology topology)
            : this(RenderDevice.Backend.CreateGeometryBuffer(topology)) { owner = RenderDevice.Environment; }
        public VertexBuffer(IGeometryBufferBackend backend, RenderEnvironment owner = null)
        { this.backend = backend ?? throw new ArgumentNullException(nameof(backend)); this.owner = owner; }
        public ReadOnlySpan<Vertex> CpuVertices => backend.CpuVertices;
        public void SetData(Vertex[] data, bool retainCpuCopy = true)
        { CheckOwner(); backend.SetData(data, retainCpuCopy); vertexBytes = (long)data.Length * Vertex.Stride; }
        public void SetElements(uint[] data)
        { CheckOwner(); backend.SetElements(data); elementBytes = (long)data.Length * sizeof(uint); }
        public void DrawArray() { CheckOwner(); backend.DrawArray(true); }
        public void DrawArray(bool useGeometryShader) { CheckOwner(); backend.DrawArray(useGeometryShader); }
        public void DrawRange(int first, int count, bool useGeometryShader = true) { CheckOwner(); backend.DrawRange(first, count, useGeometryShader); }
        public void DrawRanges(int[] starts, int[] lengths, int ranges, bool useGeometryShader)
        { CheckOwner(); backend.DrawRanges(starts, lengths, ranges, useGeometryShader); }
        public void DrawElements() { CheckOwner(); backend.DrawElements(); }
        public void ReadVertices(Vertex[] destination) { CheckOwner(); backend.ReadVertices(destination); }
        private bool disposed;
        public void Dispose() { if (disposed) return; CheckOwner(); backend.Dispose(); vertexBytes = elementBytes = extraBytes = 0; disposed = true; }
        protected void CheckOwner() { ObjectDisposedException.ThrowIf(disposed, this); owner?.VerifyAccess(); }
    }
}
