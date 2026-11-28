using System.Threading.Tasks;

namespace ForesTycoon;

/// <summary>Per-request outcome survives later retries and world changes.</summary>
internal sealed class WorldReplacement
{
    private readonly TaskCompletionSource<TerrainMap> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task<TerrainMap> Completion => completion.Task;
    internal string Error { get; private set; }
    internal bool AppliedTo(SimulationWorld world) =>
        Completion.IsCompletedSuccessfully && ReferenceEquals(Completion.Result, world.Map);

    internal void Complete(TerrainMap published, string error = null)
    {
        Error = error;
        completion.SetResult(published);
    }
}
