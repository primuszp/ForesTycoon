using System.Diagnostics;
using System.IO;

namespace ForesTycoon;

/// <summary>Tracks the saved-estate request from submission through publication on its owner world.</summary>
internal sealed class WorldLoadSession
{
    private SimulationWorld owner;
    private WorldReplacement request;
    private string path;
    private TerrainMap observedMap;

    internal bool MapChanged(SimulationWorld world)
    {
        bool changed = observedMap != null && !ReferenceEquals(world.Map, observedMap);
        observedMap = world.Map;
        return changed;
    }

    internal bool Pending => request != null;

    internal bool Start(SimulationWorld world, string file, SaveRuntimePolicy policy)
    {
        if (Pending || world.GenerationPending) return false;
        string fullPath = Path.GetFullPath(file);
        request = world.BeginLoad(fullPath, policy);
        owner = world;
        path = fullPath;
        return true;
    }

    internal bool AdvancePreparation()
    {
        if (!Pending || !owner.IsPreparing(request)) return false;
        long start = Stopwatch.GetTimestamp();
        do { owner.ContinueGeneration(); }
        while (owner.IsPreparing(request) && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 4);
        return true;
    }

    internal void Cancel()
    {
        if (Pending) owner.CancelReplacement(request);
    }

    internal bool TryFinish(SimulationWorld current, out (bool Applied, string Path, string Error) result)
    {
        result = default;
        if (request?.Completion.IsCompleted != true) return false;
        result = (ReferenceEquals(current, owner) && request.AppliedTo(current), path, request.Error);
        request = null;
        owner = null;
        path = null;
        return true;
    }
}
