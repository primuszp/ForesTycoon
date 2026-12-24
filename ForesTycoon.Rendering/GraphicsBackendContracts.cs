using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering
{
    public enum PrimitiveTopology { Triangles, Quads, Lines, LineLoop }
    public enum RenderCapability { DepthTest, Blend, CullFace, PolygonOffsetFill }
    public enum RenderCullFace { Front, Back }

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct ColoredVertex
    {
        public const int Stride = 4 * sizeof(float);
        public readonly Vector3 Position;
        public readonly uint Color;
        public ColoredVertex(Vector3 position, uint color) { Position = position; Color = color; }
    }

    public interface IGeometryBufferBackend : IDisposable
    {
        ReadOnlySpan<Vertex> CpuVertices { get; }
        void SetData(Vertex[] data, bool retainCpuCopy);
        void SetElements(uint[] data);
        /// <summary>Real size on the GPU when equal vertices are stored once; null when every vertex is stored.</summary>
        long? PackedBytes => null;
        void DrawArray(bool useGeometryShader);
        void DrawRange(int first, int count, bool useGeometryShader);
        void DrawRanges(int[] starts, int[] lengths, int ranges, bool useGeometryShader) {
            for (int i = 0; i < ranges; i++) DrawRange(starts[i], lengths[i], useGeometryShader);
        }
        void DrawElements();
        void ReadVertices(Vertex[] destination);
    }

    /// <summary>Core GPU operations grouped by resource and pass ownership, never individual native calls.</summary>
    public interface IGraphicsBackend : IDisposable
    {
        string RendererName => null;
        void Initialize();
        void UseGeometryShader();
        /// <summary><paramref name="depthBias"/> lifts the stroke toward the camera (NDC) so it stays on the surface it was
        /// traced on (the terrain grid over a deep orthographic depth range).</summary>
        void UseScreenLineShader(float widthPixels, Vector4 colorOverride = default, float depthBias = OpenGl.OpenGlScreenLineProgram.DefaultDepthBias);
        IGeometryBufferBackend CreateGeometryBuffer(PrimitiveTopology topology);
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
    public interface ISceneDepthTexture { }
    public interface ISceneDepthSource
    {
        ISceneDepthTexture Resolve(int x, int y, int width, int height);
        void Invalidate();
    }

    public interface IPostProcessBackend : IDisposable
    {
        bool Active { get; }
        ISceneDepthSource DepthSource { get; }
        bool Begin(IPostProcessSettings settings, int width, int height, bool multisampleScene);
        void DrawBackdrop(IPostProcessSettings settings, Vector3 clearColor);
        void End(IPostProcessSettings settings, float pixelsPerWorldUnit, float dpiScale, float time);
        void Abort();
    }
}
