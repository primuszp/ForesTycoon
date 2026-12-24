using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ForesTycoon;

partial class SimulationWorld
{
    // After the worker transfers ownership, graphics preparation and retirement belong to the host thread.
    private SimulationWorld loadCandidate;

    internal Task<TerrainMap> RequestLoad(string path) =>
        BeginLoad(path).Completion;

    internal WorldReplacement BeginLoad(string path)
    {
        EnsureAvailable(allowFaulted: true);
        return RequestReplacement(LoadFileWork(Path.GetFullPath(path)));
    }

    private IEnumerable<int> LoadFileWork(string path)
    {
        GenerationStage = "Mentés olvasása és a szimuláció visszaállítása";
        var cancellation = new CancellationTokenSource();
        var restoring = Task.Run(() => {
            using var context = ForestSpeciesBook.EnterContext(null);
            cancellation.Token.ThrowIfCancellationRequested();
            WorldSaveData save;
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                save = WorldSaveSerializer.Read(input);
            return RestoreCandidate(save, cancellation.Token);
        });
        try {
            while (SimulationWork.TaskPending(restoring)) yield return SimulationWork.Wait();
            loadCandidate = restoring.GetAwaiter().GetResult();
        } finally {
            if (loadCandidate == null) {
                cancellation.Cancel();
                // Cancellation can race a completed replay. The unclaimed world has CPU resources only.
                _ = restoring.ContinueWith(done => {
                    if (done.IsCompletedSuccessfully) done.Result.Dispose();
                    else _ = done.Exception;
                    cancellation.Dispose();
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            } else cancellation.Dispose();
        }

        var candidate = loadCandidate;
        ForestSpeciesBook.RestoreContext(candidate.worldSpecies);
        GenerationStage = "A mentett birtok megjelenítésének előkészítése";
        if (HasPresentation)
            foreach (int unit in candidate.SceneResources.PrepareWork()) yield return unit;
        // Reuse the command and publication boundary of a generated map.
        foreach (var command in generationInputs) candidate.Enqueue(command);
        generationInputs.Clear();
        AdoptRestored(candidate, preserveBoundaryActions: true);
        generationCommitted = true;
        GenerationStage = "Az előző birtok felszabadítása";
        foreach (int unit in candidate.DisposeWork()) yield return unit;
    }

    private void DisposeGenerationWork()
    {
        generationWork?.Dispose();
        generationWork = null;
        loadCandidate?.Dispose();
        loadCandidate = null;
    }
}
