using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering
{
    public enum PrimitiveTopology { Triangles, Quads, Lines, LineLoop }
    public enum GeometryBufferUsage { Static, Dynamic, Stream }
    internal enum RenderCapability { DepthTest, Blend, CullFace, PolygonOffsetFill }
    internal enum RenderCullFace { Front, Back }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct ColoredVertex
    {
        internal const int Stride = 4 * sizeof(float);
        internal readonly Vector3 Position;
        internal readonly uint Color;
        internal ColoredVertex(Vector3 position, uint color) { Position = position; Color = color; }
    }

    internal interface IForestStateBuffer : IDisposable
    {
        void SetData(Vector4[] data, int count);
    }

    internal interface IGeometryBufferBackend : IDisposable
    {
        ReadOnlySpan<Vertex> CpuVertices { get; }
        float ForestElapsedYears { get; set; }
        float ForestCurrentYear { get; set; }
        IForestStateBuffer ForestState { get; set; }
        void SetData(Vertex[] data, bool retainCpuCopy);
        void SetElements(uint[] data);
        long? ForestUploadBytes => null;
        void SetForestGrowth(ForestVertexGrowth[] data);
        IEnumerable<bool> UploadForestPages(MeshPages<Vertex> data, ForestGrowthRuns growth);
        void DrawArray(bool useGeometryShader);
        void DrawRange(int first, int count, bool useGeometryShader);
        void DrawRanges(int[] starts, int[] lengths, int ranges, bool useGeometryShader) {
            for (int i = 0; i < ranges; i++) DrawRange(starts[i], lengths[i], useGeometryShader);
        }
        void DrawElements();
        void ReadVertices(Vertex[] destination);
    }

    /// <summary>Core GPU operations grouped by resource and pass ownership, never individual native calls.</summary>
    internal interface IGraphicsBackend : IDisposable
    {
        string RendererName => null;
        void Initialize();
        void UseGeometryShader();
        void UseScreenLineShader(float widthPixels, Vector4 colorOverride = default);
        /// <summary>As above, lifting the stroke toward the camera by <paramref name="depthBias"/> (NDC) so it stays on the
        /// surface it was traced on (the terrain grid over a deep orthographic depth range).</summary>
        void UseScreenLineShader(float widthPixels, Vector4 colorOverride, float depthBias) => UseScreenLineShader(widthPixels, colorOverride);
        IGeometryBufferBackend CreateGeometryBuffer(PrimitiveTopology topology, GeometryBufferUsage usage);
        IForestStateBuffer CreateForestStateBuffer();
        RenderStateScope CreateStateScope();
        IPostProcessBackend CreatePostProcess();
        // Borrowed vertices must be consumed or copied before this call returns.
        void DrawPrimitives(PrimitiveTopology topology, ReadOnlySpan<ColoredVertex> vertices,
            (float WidthPixels, float DepthBias)? stroke = null);
        void InitializeFrameState();
        void SubmitPendingDraws() { }
        void SetViewport(int width, int height);
        void Clear(Vector4 color);
        // Packed RGBA8, rows starting at the framebuffer's bottom left. Backends adapt native conventions.
        void ReadPixels(int x, int y, int width, int height, byte[] rgba);
        void CheckErrors(string operation);
    }

    // A borrowed backend resource, valid only inside the colour pass that resolved it.
    internal interface ISceneDepthTexture { }
    internal interface ISceneDepthSource
    {
        ISceneDepthTexture Resolve(int x, int y, int width, int height);
        void Invalidate();
    }

    internal interface IPostProcessBackend : IDisposable
    {
        bool Active { get; }
        ISceneDepthSource DepthSource { get; }
        bool Begin(IPostProcessSettings settings, int width, int height, bool multisampleScene);
        void DrawBackdrop(IPostProcessSettings settings, Vector3 clearColor);
        void End(IPostProcessSettings settings, float pixelsPerWorldUnit, float dpiScale, float time);
        void Abort();
    }
}
