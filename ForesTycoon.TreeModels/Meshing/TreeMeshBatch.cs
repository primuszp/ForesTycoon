using System;
using System.Collections.Generic;
using System.Threading;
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
        using var cancellation = new CancellationTokenSource();
        var worker = StartWorker(requests, meshes, cancellation.Token);
        try {
            while (SimulationWork.TaskPending(worker)) yield return false;
            worker.GetAwaiter().GetResult();
        }
        finally {
            if (!worker.IsCompletedSuccessfully) {
                cancellation.Cancel();
                _ = worker.ContinueWith(static completed => { _ = completed.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }

    internal static Task StartWorker<T>(IReadOnlyList<T> requests, DendroTreeGenerator.Mesh[] meshes, CancellationToken cancellation)
        where T : struct, ITreeMeshRequest
    {
        object species = ForestSpeciesBook.CaptureContext();
        var options = new ParallelOptions {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 2, 1, 4)
        };
        return Task.Run(() => Parallel.For(0, requests.Count, options, (i, loop) => {
            // Disposing an obsolete batch is a normal stop between trees.
            if (cancellation.IsCancellationRequested) {
                loop.Stop();
                return;
            }
            using var context = ForestSpeciesBook.EnterContext(species);
            meshes[i] = Build(requests[i]);
        }));
    }

    private static DendroTreeGenerator.Mesh Build<T>(T input) where T : struct, ITreeMeshRequest => input.Spec.Dead
        ? DendroTreeGenerator.Generate(input.Spec, input.Lod)
        : DendroTreeGenerator.GenerateSeasonal(input.Spec, input.Lod);
}
