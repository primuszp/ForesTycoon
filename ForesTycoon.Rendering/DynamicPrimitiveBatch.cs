using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering
{
    public static class DynamicPrimitiveBatch
    {
        private sealed class BatchState
        {
            public readonly List<ColoredVertex> Source = new(4096), Expanded = new(6144);
            public uint Color = 0xffffffff;
            public bool Drawing;
        }
        // The batch being emitted: finding the environment's state again for every vertex cost more than the vertex.
        [ThreadStatic] private static BatchState active;
        private static BatchState State => active ?? RenderDevice.GetState(static () => new BatchState());
        private static List<ColoredVertex> source => State.Source;
        private static List<ColoredVertex> expanded => State.Expanded;
        private static uint currentColor { get => State.Color; set => State.Color = value; }

        // Capture the existing procedural emitters without a GL context or a draw call.
        public static Vertex[] BuildGeometry(PrimitiveTopology primitiveType, Action draw)
        {
            var owner = RenderDevice.Environment;
            BatchState state = RenderDevice.GetState(static () => new BatchState()), outer = active;
            if (draw == null) throw new ArgumentNullException(nameof(draw));
            if (state.Drawing) throw new InvalidOperationException("Primitive batches cannot be nested.");
            state.Drawing = true;
            active = state;
            source.Clear();
            expanded.Clear();
            currentColor = 0xffffffff;
            try
            {
                draw();
                if (!ReferenceEquals(RenderDevice.Environment, owner)) throw new InvalidOperationException("A primitive emitter cannot change render environments.");
                Expand(primitiveType);
                var result = new Vertex[expanded.Count];
                for (int i = 0; i < result.Length; i++)
                    result[i] = new Vertex(expanded[i].Position, Vector3.UnitZ, expanded[i].Color);
                return result;
            }
            finally
            {
                state.Drawing = false;
                active = outer;   // another environment may draw inside an emitter
            }
        }

        public static void Draw(PrimitiveTopology primitiveType, Action draw, (float WidthPixels, float DepthBias)? stroke = null)
        {
            var owner = RenderDevice.Environment;
            BatchState state = RenderDevice.GetState(static () => new BatchState()), outer = active;
            if (draw == null) throw new ArgumentNullException(nameof(draw));
            if (state.Drawing) throw new InvalidOperationException("DynamicPrimitiveBatch.Draw cannot be nested.");

            state.Drawing = true;
            active = state;
            source.Clear();
            expanded.Clear();
            currentColor = 0xffffffff;
            try
            {
                draw();
                owner.VerifyAccess();
                Expand(primitiveType);
                if (expanded.Count == 0) return;

                var topology = primitiveType == PrimitiveTopology.Lines || primitiveType == PrimitiveTopology.LineLoop
                    ? PrimitiveTopology.Lines : PrimitiveTopology.Triangles;
                RenderDevice.Backend.DrawPrimitives(topology, CollectionsMarshal.AsSpan(expanded), stroke);
            }
            finally
            {
                state.Drawing = false;
                active = outer;   // another environment may draw inside an emitter
            }
        }

        public static void Color3(Color color) => currentColor = Pack(Color.FromArgb(255, color.R, color.G, color.B));
        public static void Color4(Color color) => currentColor = Pack(color);
        public static void ColorPacked(uint color) => currentColor = color;
        public static void Vertex3(float x, float y, float z) => Vertex3(new Vector3(x, y, z));
        public static void Vertex3(Vector3 position)
        {
            if (active is not { } batch) throw new InvalidOperationException("Vertices can only be submitted inside Draw.");
            batch.Source.Add(new ColoredVertex(position, batch.Color));
        }

        /// <summary>Emits quads through a deformation of space, cut into pieces no longer than <paramref name="step"/>.</summary>
        public static void Warped(Action emit, Func<Vector3, Vector3> warp, float step)
        {
            var target = source;
            int first = target.Count;
            emit();
            var quads = target.GetRange(first, target.Count - first);
            if (quads.Count % 4 != 0) throw new InvalidOperationException("Only quads can be warped.");
            target.RemoveRange(first, quads.Count);
            for (int q = 0; q < quads.Count; q += 4)
            {
                ColoredVertex a = quads[q], b = quads[q + 1], c = quads[q + 2], d = quads[q + 3];
                int along = Pieces(a, b, d, c), across = Pieces(b, c, a, d);
                for (int i = 0; i < along; i++)
                    for (int j = 0; j < across; j++)
                    {
                        Add(i, j); Add(i + 1, j); Add(i + 1, j + 1); Add(i, j + 1);
                    }
                void Add(int i, int j)
                {
                    float u = (float)i / along, v = (float)j / across;
                    var position = Vector3.Lerp(Vector3.Lerp(a.Position, b.Position, u), Vector3.Lerp(d.Position, c.Position, u), v);
                    uint colour = a.Color == b.Color && a.Color == c.Color && a.Color == d.Color ? a.Color
                        : Blend(Blend(a.Color, b.Color, u), Blend(d.Color, c.Color, u), v);
                    target.Add(new ColoredVertex(warp(position), colour));
                }
            }
            int Pieces(ColoredVertex p, ColoredVertex q, ColoredVertex r, ColoredVertex s) => Math.Max(1, (int)MathF.Ceiling(
                MathF.Max((q.Position - p.Position).Length, (s.Position - r.Position).Length) / step - .001f));
            static uint Blend(uint x, uint y, float t)
            {
                uint result = 0;
                for (int shift = 0; shift < 32; shift += 8)
                {
                    float from = x >> shift & 255, to = y >> shift & 255;
                    result |= (uint)MathF.Round(from + (to - from) * t) << shift;
                }
                return result;
            }
        }

        private static void Expand(PrimitiveTopology primitiveType)
        {
            if (primitiveType == PrimitiveTopology.Quads)
            {
                if (source.Count % 4 != 0) throw new InvalidOperationException("Quad batches require four vertices per quad.");
                for (int i = 0; i < source.Count; i += 4)
                {
                    expanded.Add(source[i]); expanded.Add(source[i + 1]); expanded.Add(source[i + 2]);
                    // A triangle comes as a quad with its last corner repeated.
                    if (source[i + 2].Position == source[i + 3].Position) continue;
                    expanded.Add(source[i]); expanded.Add(source[i + 2]); expanded.Add(source[i + 3]);
                }
                return;
            }

            if (primitiveType == PrimitiveTopology.LineLoop)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    expanded.Add(source[i]);
                    expanded.Add(source[(i + 1) % source.Count]);
                }
                return;
            }

            if (primitiveType != PrimitiveTopology.Triangles && primitiveType != PrimitiveTopology.Lines)
                throw new NotSupportedException($"Primitive type {primitiveType} is not supported by the core batcher.");
            expanded.AddRange(source);
        }

        private static uint Pack(Color color) =>
            ((uint)color.A << 24) | ((uint)color.B << 16) | ((uint)color.G << 8) | color.R;
    }
}
