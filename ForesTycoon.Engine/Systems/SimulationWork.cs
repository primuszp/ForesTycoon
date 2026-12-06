using System;
using System.Collections.Generic;

namespace ForesTycoon.Engine;

/// <summary>Deterministic suspension points. A yield completes one bounded unit of simulation work.</summary>
internal static class SimulationWork
{
    [ThreadStatic] private static int sliceDepth, maximumUnits;
    [ThreadStatic] private static bool waited;

    /// <summary>
    /// One unit spent polling a background job. The host still gets a unit so slicing stays fair, but how many polls a
    /// wait takes depends on machine speed: a deterministic budget skips units for which <see cref="TakeWait"/> is true.
    /// </summary>
    internal static int Wait() { waited = true; return 1; }
    /// <summary>True when the work just resumed ended on a wait. Clears the mark.</summary>
    internal static bool TakeWait() { bool result = waited; waited = false; return result; }
    internal static int MaximumUnits => Math.Max(1, maximumUnits);

    /// <summary>Poll without a tight managed spin, including when a headless host drains work synchronously.</summary>
    internal static bool TaskPending(System.Threading.Tasks.Task task)
    {
        if (task.IsCompleted) return false;
        // A completed iterator unit is not a GC safe point. On macOS a lost runtime activation
        // can otherwise leave GC waiting forever while this reader spins and its worker is suspended.
        // Sleep(0) hands off the thread without imposing a timed delay on the interactive host.
        System.Threading.Thread.Sleep(0);
        return !task.IsCompleted;
    }

    /// <summary>Guards nested work against accidentally draining a synchronous adapter.</summary>
    internal static bool MoveNext(IEnumerator<int> work, int budget = 1)
    {
        if (sliceDepth != 0) return work.MoveNext();
        sliceDepth = 1; maximumUnits = Math.Max(1, budget);
        try { return work.MoveNext(); }
        finally { sliceDepth = 0; maximumUnits = 0; }
    }

    /// <summary>
    /// Advances nested work with a fixed batch size, whatever slice the host granted. Work that budgets itself in
    /// units (the forest day stream) then counts the same units on every machine.
    /// </summary>
    internal static bool MoveNextFixed(IEnumerator<int> work, int units)
    {
        int saved = maximumUnits; maximumUnits = units;
        try { return work.MoveNext(); }
        finally { maximumUnits = saved; }
    }

    internal static void RequireSynchronousContext()
    {
        if (sliceDepth != 0)
            throw new InvalidOperationException("Synchronous completion inside sliced work is forbidden. Consume the nested work with yield instead.");
    }

    // Explicit synchronous adapter for headless tools and tests. Interactive hosts consume a bounded slice instead.
    internal static void Complete(IEnumerable<int> work)
    {
        RequireSynchronousContext();
        foreach (int _ in work) { }
    }
}

/// <summary>A result slot passed through nested, resumable computations.</summary>
internal sealed class WorkResult<T>
{
    internal T Value;
}
