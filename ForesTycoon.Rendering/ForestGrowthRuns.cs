using System;
using System.Collections.Generic;

namespace ForesTycoon.Rendering;

/// <summary>Growth shader inputs are constant over the wood, crown or floor vertices of each tree.</summary>
internal sealed class ForestGrowthRuns
{
    private readonly record struct Run(int End, ForestVertexGrowth Value);
    private readonly List<Run> runs = new();
    internal int Count { get; private set; }
    internal long CapacityBytes => (long)runs.Capacity * (sizeof(int) + ForestVertexGrowth.Stride);

    internal void Repeat(ForestVertexGrowth value, int length)
    {
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
        if (length == 0) return;
        int end = checked(Count + length);
        runs.Add(new(end, value));
        Count = end;
    }

    internal void CopyTo(int first, Span<ForestVertexGrowth> destination)
    {
        if (first < 0 || first > Count - destination.Length) throw new ArgumentOutOfRangeException(nameof(first));
        int low = 0, high = runs.Count;
        while (low < high) {
            int middle = low + (high - low) / 2;
            if (runs[middle].End <= first) low = middle + 1;
            else high = middle;
        }
        for (int i = low; !destination.IsEmpty; i++) {
            var run = runs[i];
            int length = Math.Min(run.End - first, destination.Length);
            destination[..length].Fill(run.Value);
            destination = destination[length..];
            first += length;
        }
    }

    internal void Clear() { runs.Clear(); Count = 0; }
    internal void Release() { Clear(); runs.TrimExcess(); }
}
