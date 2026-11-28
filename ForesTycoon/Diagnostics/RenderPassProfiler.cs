using System;
using System.Collections.Generic;
using System.Diagnostics;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon
{
    // GPU timestamps require completed work. CPU-only probes retain the normal submission/swap order.
    internal sealed class RenderPassProfiler : IDisposable
    {
        private readonly RenderEnvironment owner = RenderDevice.Environment;
        private bool disposed;
        private readonly bool gpuTimestamps;
        internal readonly record struct Timing(string Name, double CpuMs, double? GpuMs, int Draws, int Vertices, long AllocatedBytes);
        private sealed class Pass
        {
            internal string Name;
            internal int StartQuery, EndQuery;
            internal long Started, AllocatedBytes;
            internal double CpuMs;
            internal int Draws, Vertices;
        }
        private readonly Dictionary<string, Pass> passes = new();
        private readonly List<Pass> frame = new();
        private readonly Action<string, bool> previous = RenderPipeline.PassProbe;
        internal RenderPassProfiler(bool gpuTimestamps = true)
        {
            owner.VerifyAccess();
            this.gpuTimestamps = gpuTimestamps;
            RenderPipeline.PassProbe = Probe;
        }
        internal void BeginFrame() { VerifyAccess(); frame.Clear(); }
        internal void Mark(string name, bool begin) => Probe(name, begin);
        internal int[] CaptureQueries() {
            if (!gpuTimestamps) return Array.Empty<int>();
            var result = new int[passes.Count * 2]; int i = 0;
            foreach (var pass in passes.Values) { result[i++] = pass.StartQuery; result[i++] = pass.EndQuery; }
            return result;
        }
        private void VerifyAccess() { ObjectDisposedException.ThrowIf(disposed, this); owner.VerifyAccess(); }
        private void Probe(string name, bool begin)
        {
            VerifyAccess();
            previous?.Invoke(name, begin);
            if (!passes.TryGetValue(name, out var pass))
            {
                pass = new Pass { Name = name };
                if (gpuTimestamps) { pass.StartQuery = GL.GenQuery(); pass.EndQuery = GL.GenQuery(); }
                passes.Add(name, pass);
            }
            if (begin)
            {
                frame.Add(pass);
                pass.Draws = RenderMetrics.DrawCalls; pass.Vertices = RenderMetrics.SubmittedVertices;
                pass.AllocatedBytes = GC.GetAllocatedBytesForCurrentThread();
                pass.Started = Stopwatch.GetTimestamp();
                if (gpuTimestamps) GL.QueryCounter(pass.StartQuery, QueryCounterTarget.Timestamp);
            }
            else
            {
                if (gpuTimestamps) GL.QueryCounter(pass.EndQuery, QueryCounterTarget.Timestamp);
                pass.Draws = RenderMetrics.DrawCalls - pass.Draws;
                pass.Vertices = RenderMetrics.SubmittedVertices - pass.Vertices;
                pass.AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - pass.AllocatedBytes;
                pass.CpuMs = Stopwatch.GetElapsedTime(pass.Started).TotalMilliseconds;
            }
        }
        internal Timing[] ReadCompletedFrame()
        {
            VerifyAccess();
            var result = new Timing[frame.Count];
            for (int i = 0; i < frame.Count; i++)
            {
                var pass = frame[i];
                long start = 0, end = 0;
                if (gpuTimestamps) {
                    GL.GetQueryObject(pass.StartQuery, GetQueryObjectParam.QueryResult, out start);
                    GL.GetQueryObject(pass.EndQuery, GetQueryObjectParam.QueryResult, out end);
                }
                result[i] = new(pass.Name, pass.CpuMs, end > start ? (end - start) / 1_000_000.0 : null, pass.Draws, pass.Vertices, pass.AllocatedBytes);
            }
            return result;
        }
        public void Dispose()
        {
            if (disposed) return; VerifyAccess();
            if (RenderPipeline.PassProbe != Probe) throw new InvalidOperationException("Render pass profilers must close in reverse order.");
            RenderPipeline.PassProbe = previous;
            foreach (var pass in passes.Values)
            {
                if (gpuTimestamps) { GL.DeleteQuery(pass.StartQuery); GL.DeleteQuery(pass.EndQuery); }
            }
            passes.Clear(); frame.Clear(); disposed = true;
        }
    }
}
