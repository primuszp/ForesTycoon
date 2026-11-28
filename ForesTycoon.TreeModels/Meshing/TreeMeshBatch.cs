using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ForesTycoon.TreeModels;

internal interface ITreeMeshRequest
{
    TreeShapeSpec Spec { get; }
    ForestLod Lod { get; }
}

/// <summary>Generates CPU geometry in input order. Cancelling the iterator releases the worker without waiting on the graphics thread.</summary>
internal static class TreeMeshBatch
{
    internal static IEnumerable<bool> Generate<T>(IReadOnlyList<T> requests, DendroTreeGenerator.Mesh[] meshes, bool synchronous)
        where T : struct, ITreeMeshRequest
    {
        if (requests.Count != meshes.Length) throw new ArgumentException("A mesh slot is required for each tree.", nameof(meshes));
        if (requests.Count == 0) yield break;
        if (synchronous) {
            for (int i = 0; i < requests.Count; i++) meshes[i] = Build(requests[i]);
            yield break;
        }
        object species = ForestSpeciesBook.CaptureContext();
        var cancellation = new System.Threading.CancellationTokenSource();
        var options = new ParallelOptions {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 2, 1, 4),
            CancellationToken = cancellation.Token
        };
        var worker = Task.Run(() => Parallel.For(0, requests.Count, options, i =>
            meshes[i] = ForestSpeciesBook.WithContext(species, () => Build(requests[i]))), cancellation.Token);
        try {
            while (SimulationWork.TaskPending(worker)) yield return false;
            worker.GetAwaiter().GetResult();
        }
        finally {
            if (worker.IsCompleted) cancellation.Dispose();
            else {
                cancellation.Cancel();
                _ = worker.ContinueWith(completed => {
                    _ = completed.Exception;
                    cancellation.Dispose();
                }, System.Threading.CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        static DendroTreeGenerator.Mesh Build(T input) => input.Spec.Dead
            ? DendroTreeGenerator.Generate(input.Spec, input.Lod)
            : DendroTreeGenerator.GenerateSeasonal(input.Spec, input.Lod);
    }
}
