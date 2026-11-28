using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ForesTycoon;

/// <summary>Runs initial world construction in owner-thread slices. The caller takes ownership on success.</summary>
internal sealed class StartupWorldLoad : IDisposable
{
    private readonly WorkResult<GameWorld> result = new();
    private IEnumerator<int> creation;
    private IEnumerator<float> geometry;
    internal string Stage { get; private set; } = "A táj létrehozása…";
    internal float GeometryProgress { get; private set; }

    internal StartupWorldLoad(string project, string save, SaveRuntimePolicy policy, bool rendering)
    {
        void Report(string value) { if (!string.IsNullOrEmpty(value)) Stage = value; }
        creation = (save == null
            ? WorldLoader.CreateStartWork(result, project, rendering, Report)
            : WorldLoader.CreateSavedWork(result, save, policy, rendering, Report)).GetEnumerator();
    }

    internal bool TryTake(out GameWorld world)
    {
        world = null;
        if (creation == null) throw new InvalidOperationException("World creation already finished.");
        long start = Stopwatch.GetTimestamp();
        for (int slice = 0; slice < 4096 && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 4; slice++) {
            if (creation.MoveNext()) continue;
            creation.Dispose();
            creation = null;
            world = result.Value;
            result.Value = null;
            return true;
        }
        return false;
    }

    internal bool PrepareView(GameWorld world, Func<RenderContext> view)
    {
        if (world.ForegroundPending) {
            long start = Stopwatch.GetTimestamp();
            do { world.ContinueCommands(); }
            while (world.ForegroundPending && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 4);
            if (world.ForegroundPending) return false;
        }
        geometry ??= world.PrepareMapGeometry(view()).GetEnumerator();
        long started = Stopwatch.GetTimestamp();
        do {
            if (!geometry.MoveNext()) {
                geometry.Dispose(); geometry = null;
                GeometryProgress = 1;
                return true;
            }
            GeometryProgress = geometry.Current;
        } while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 4);
        return false;
    }

    public void Dispose()
    {
        creation?.Dispose(); creation = null;
        geometry?.Dispose(); geometry = null;
    }
}
