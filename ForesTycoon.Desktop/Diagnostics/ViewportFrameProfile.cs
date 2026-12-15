using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenTK.Graphics.OpenGL;

namespace ForesTycoon;

sealed partial class Viewport
{
    private readonly string frameProfilePath;
    private ViewportFrameProfile frameProfile;
    private readonly bool profileHaulPan, profilePan, profileFrameOnly, profilePipelined, profileCpuPasses, profileNetwork;
    private readonly int? profileSpeed;
    private double profileOrigin, haulOriginY;
}

/// <summary>Opt-in completed-frame measurements from the real game window.</summary>
internal sealed class ViewportFrameProfile(string path, int width, int height, string scene, bool frameOnly = false, bool pipelined = false, bool cpuPasses = false) : IDisposable
{
    private readonly RenderPassProfiler passes = cpuPasses ? new(gpuTimestamps: false) : frameOnly ? null : new();
    private readonly string renderer = RenderDevice.Backend.RendererName;
    internal static double PanOffset(ulong index) => (1 - Math.Cos(index * Math.Tau / 90)) * 9;

    private readonly int drawableSamples = GL.GetInteger(GetPName.Samples);
    private readonly string driver = GL.GetString(StringName.Version);
    private readonly List<Frame> frames = new();
    private long started, allocated, lastPresent, callbackStart, projectPollStart;
    private double? projectPollMs, beforeCallbackMs;
    private double? presentIntervalMs, beforeFrameMs;
    private TimeSpan gc;
    private double swapMs, submitMs;
    private double? completeMs;

    private sealed record Frame(ulong Number, double? CompletedMs, double SwapMs, double TotalMs, int SimulationTicks,
        double SubmitMs, double? GpuDrainMs, double CameraX, double CameraY, float Tilt, float Yaw, float Zoom, double AudioMs, int Draws, int Vertices, int VisibleChunks, int ForestLods, long ForestGpuBytes,
        string ForestMode, string ForestTarget, long ForestNearBudgetBytes, ForestGpuSample? ForestFeedback, int Near, int Medium, int Far,
        double SimulationSpeed, int MachineVoices, double? PresentIntervalMs, double? BeforeFrameMs, long ForestCpuBytes,
        double GcPauseMs, long ThreadAllocation, RenderPassProfiler.Timing[] Passes, double? BeforeCallbackMs, double? ProjectPollMs, HaulSample Haul);

    private sealed record HaulSample(ulong Tick, double TruckDistance, float TruckLoad, double MillReceived,
        double MachineFuel, float MachineCargo, bool Network, bool ReducedEffects)
    {
        internal static HaulSample Read(GameWorld world)
        {
            double distance = 0, received = 0, fuel = 0;
            float truckLoad = 0, machineCargo = 0;
            var logistics = world.Logistics;
            foreach (var truck in logistics.Trucks)
                if (truck.Vehicle is { } vehicle) { distance += vehicle.Distance; truckLoad += vehicle.CargoAmount; }
            foreach (var machine in logistics.Machines) { fuel += machine.FuelUsed; machineCargo += machine.Cargo; }
            foreach (var mill in logistics.Inventory.Mills.Values) received += mill.Received;
            return new(world.SimulationTick, distance, truckLoad, received, fuel, machineCargo,
                logistics.Traffic.Visible && logistics.Traffic.Network, world.Graphics.ReducedEffects);
        }
    }

    internal void EnterCallback()
    {
        callbackStart = Stopwatch.GetTimestamp();
        beforeCallbackMs = lastPresent == 0 ? null : Stopwatch.GetElapsedTime(lastPresent, callbackStart).TotalMilliseconds;
    }
    internal void BeginProjectPoll() => projectPollStart = Stopwatch.GetTimestamp();
    internal void EndProjectPoll() => projectPollMs = Stopwatch.GetElapsedTime(projectPollStart).TotalMilliseconds;

    internal void BeginFrame()
    {
        gc = GC.GetTotalPauseDuration();
        allocated = GC.GetAllocatedBytesForCurrentThread();
        started = Stopwatch.GetTimestamp();
        beforeFrameMs = lastPresent == 0 ? null : Stopwatch.GetElapsedTime(lastPresent, started).TotalMilliseconds;
        passes?.BeginFrame();
    }
    internal void Mark(string name, bool begin) => passes?.Mark(name, begin);
    internal void BeforePresent()
    {
        submitMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (pipelined) return;
        GL.Finish();
        completeMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }
    internal void EndPresent(long start)
    {
        long now = Stopwatch.GetTimestamp();
        swapMs = Stopwatch.GetElapsedTime(start, now).TotalMilliseconds;
        if (lastPresent != 0) presentIntervalMs = Stopwatch.GetElapsedTime(lastPresent, now).TotalMilliseconds;
        lastPresent = now;
    }

    internal void Record(ulong number, GameWorld world, int simulationTicks, double cameraX, double cameraY, float tilt, float yaw, float zoom, double audioMs, double speed, int voices, bool recordHaul = false)
    {
        double total = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        frames.Add(new(number, completeMs, swapMs, total, simulationTicks, submitMs, completeMs - submitMs, cameraX, cameraY, tilt, yaw, zoom, audioMs, RenderMetrics.DrawCalls, RenderMetrics.SubmittedVertices,
            world.VisibleChunkCount, world.ForestResidentLods, world.ForestGpuPayloadBytes,
            world.Graphics.ForestQuality.Mode.ToString(), world.CurrentForestLod.ToString(), world.Graphics.ForestQuality.NearBudgetBytes,
            world.Graphics.ForestQuality.LastSample,
            world.ReadyVisibleForestChunks(ForestLod.Near), world.ReadyVisibleForestChunks(ForestLod.Medium),
            world.ReadyVisibleForestChunks(ForestLod.Far), speed, voices, presentIntervalMs, beforeFrameMs,
            world.ForestCpuPayloadBytes, (GC.GetTotalPauseDuration() - gc).TotalMilliseconds,
            GC.GetAllocatedBytesForCurrentThread() - allocated, passes?.ReadCompletedFrame() ?? Array.Empty<RenderPassProfiler.Timing>(), beforeCallbackMs, projectPollMs, recordHaul ? HaulSample.Read(world) : null));
    }

    public void Dispose()
    {
        passes?.Dispose();
        if (frames.Count == 0) return;
        var steady = frames.Skip(Math.Min(30, frames.Count / 2)).ToArray();
        static double Percentile(IEnumerable<double> values, double fraction) {
            var ordered = values.Order().ToArray();
            return ordered[(int)Math.Ceiling(ordered.Length * fraction) - 1];
        }
        var report = new {
            renderer, driver, width, height, scene, drawableSamples, waitsForGpuBeforeSwap = !pipelined, passInstrumentation = passes != null, gpuPassTimestamps = passes != null && !cpuPasses,
            steadyMedianMs = Percentile(steady.Select(f => f.TotalMs), .5),
            steadyP99Ms = Percentile(steady.Select(f => f.TotalMs), .99),
            steadyP95Ms = Percentile(steady.Select(f => f.TotalMs), .95),
            slowestFrame = steady.MaxBy(f => f.TotalMs),
            framesOver60HzBudget = steady.Count(f => f.TotalMs > 1000d / 60),
            longestPresentIntervalMs = steady.Max(f => f.PresentIntervalMs),
            presentP95Ms = steady.Any(f => f.PresentIntervalMs.HasValue)
                ? (double?)Percentile(steady.Where(f => f.PresentIntervalMs.HasValue).Select(f => f.PresentIntervalMs.Value), .95) : null,
            passMedian = steady.SelectMany(f => f.Passes).GroupBy(p => p.Name).Select(p => new {
                name = p.Key, cpuMs = Percentile(p.Select(x => x.CpuMs), .5), gpuMs = p.Any(x => x.GpuMs.HasValue) ? (double?)Percentile(p.Where(x => x.GpuMs.HasValue).Select(x => x.GpuMs.Value), .5) : null
            }).OrderByDescending(p => p.gpuMs), frames
        };
        string destination = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"{renderer}: median {report.steadyMedianMs:F2} ms, p95 {report.steadyP95Ms:F2} ms, max {report.slowestFrame.TotalMs:F2} ms. {destination}");
    }
}
