using System;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering.OpenGl
{
    internal sealed class OpenGlGraphicsBackend : IGraphicsBackend
    {
        private readonly RenderResourceOwner owner = new();
        private readonly OpenGlGeometryProgram geometry = new();
        private readonly OpenGlScreenLineProgram screenLines = new();
        private int vao, buffer;

        public string RendererName { get { owner.Check(); return GL.GetString(StringName.Renderer); } }
        public void Initialize() { owner.Check(); geometry.Initialize(); }
        public void UseGeometryShader() { owner.Check(); geometry.Use(); }
        public void UseScreenLineShader(float widthPixels, Vector4 colorOverride = default) { owner.Check(); screenLines.Use(widthPixels, colorOverride); }
        public void UseScreenLineShader(float widthPixels, Vector4 colorOverride, float depthBias) { owner.Check(); screenLines.Use(widthPixels, colorOverride, depthBias); }
        public IGeometryBufferBackend CreateGeometryBuffer(PrimitiveTopology topology, GeometryBufferUsage usage)
            { owner.Check(); return new OpenGlVertexBuffer(topology, usage); }
        public IForestStateBuffer CreateForestStateBuffer() { owner.Check(); return new OpenGlForestStateBuffer(); }
        public RenderStateScope CreateStateScope() { owner.Check(); return new OpenGlRenderStateScope(); }
        public IPostProcessBackend CreatePostProcess() { owner.Check(); return new OpenGlPostProcess(); }
        public void SubmitPendingDraws() { owner.Check(); GL.Flush(); }
        public void InitializeFrameState()
        {
            owner.Check();
            GL.Enable(EnableCap.DepthTest); GL.Disable(EnableCap.CullFace);
        }
        public void SetViewport(int width, int height) { owner.Check(); GL.Viewport(0, 0, width, height); }
        public void Clear(Vector4 color)
        {
            owner.Check();
            GL.ClearColor(color.X, color.Y, color.Z, color.W);
            GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        }
        public void ReadPixels(int x, int y, int width, int height, byte[] rgba)
            { owner.Check(); GL.ReadPixels(x, y, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, rgba); }
        public void CheckErrors(string operation)
        {
            owner.Check();
            ErrorCode error = GL.GetError();
            if (error != ErrorCode.NoError) throw new InvalidOperationException($"{operation}: {error}");
        }
        public unsafe void DrawPrimitives(PrimitiveTopology topology, ReadOnlySpan<ColoredVertex> vertices,
            (float WidthPixels, float DepthBias)? stroke = null)
        {
            owner.Check();
            if (vertices.IsEmpty) return;
            if (vao == 0)
            {
                vao = GL.GenVertexArray(); buffer = GL.GenBuffer();
                GL.BindVertexArray(vao); GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
                GL.EnableVertexAttribArray(0);
                GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, ColoredVertex.Stride, 0);
                GL.EnableVertexAttribArray(1);
                GL.VertexAttribPointer(1, 4, VertexAttribPointerType.UnsignedByte, true, ColoredVertex.Stride, 3 * sizeof(float));
            }
            if (topology is PrimitiveTopology.Lines or PrimitiveTopology.LineLoop)
                screenLines.Use(stroke?.WidthPixels ?? RenderDevice.Environment.StrokeWidthPixels, default,
                    stroke?.DepthBias ?? OpenGlScreenLineProgram.DefaultDepthBias);
            else {
                geometry.Use();
                GlProgram.ApplyForestState();
                // Array draws leave the current values of enabled attributes unspecified.
                // The stream supplies only position and colour, even after a skinned or forest draw.
                GL.VertexAttrib3(2, 0f, 0f, 0f);
                GL.VertexAttrib3(3, 0f, 0f, 0f);
                GL.VertexAttrib3(4, 0f, 0f, 0f);
                GL.VertexAttrib1(5, -1f);
            }
            GL.BindVertexArray(vao); GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
            // Water triangles, grid segments and walls can all be in flight at once.
            // Give each draw a complete store, as for streamed ImGui draw lists.
            int bytes = checked(vertices.Length * ColoredVertex.Stride);
            fixed (ColoredVertex* source = vertices)
                GL.BufferData(BufferTarget.ArrayBuffer, bytes, (IntPtr)source, BufferUsageHint.StreamDraw);
            GL.DrawArrays(OpenGlConversions.Topology(topology), 0, vertices.Length);
            RenderMetrics.RecordDraw(vertices.Length);
            GL.BindVertexArray(0);
        }
        public void Dispose()
        {
            owner.CheckIfBound();
            if (buffer != 0) GL.DeleteBuffer(buffer);
            if (vao != 0) GL.DeleteVertexArray(vao);
            vao = buffer = 0;
            screenLines.Dispose();
            geometry.Dispose();
        }
    }
}
