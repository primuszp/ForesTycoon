using System;
using System.Collections.Generic;

namespace ForesTycoon.Rendering;

/// <summary>Reusable CPU mesh storage. Growing a stream never copies previously assembled geometry.</summary>
internal sealed class MeshPages<T> where T : unmanaged
{
    // A page is also a GPU transfer unit. Keep the long-lived vertex streams
    // above the small-object heap threshold so collections do not move them.
    internal const int PageSize = 8192;
    private readonly List<T[]> pages = new();
    internal int Count { get; private set; }
    internal int Capacity => pages.Count * PageSize;

    internal ReadOnlySpan<T> PageAt(int first)
    {
        if (first < 0 || first >= Count) throw new ArgumentOutOfRangeException(nameof(first));
        int slot = first % PageSize;
        return pages[first / PageSize].AsSpan(slot, Math.Min(PageSize - slot, Count - first));
    }

    // The caller fills exactly the returned slice, then requests the next one if necessary.
    internal Span<T> Append(int requested)
    {
        if (requested <= 0) throw new ArgumentOutOfRangeException(nameof(requested));
        int page = Count / PageSize, offset = Count % PageSize;
        if (page == pages.Count) pages.Add(GC.AllocateUninitializedArray<T>(PageSize));
        int length = Math.Min(requested, PageSize - offset);
        Count = checked(Count + length);
        return pages[page].AsSpan(offset, length);
    }

    internal void AddRange(ReadOnlySpan<T> source)
    {
        while (!source.IsEmpty) {
            var target = Append(source.Length);
            source[..target.Length].CopyTo(target);
            source = source[target.Length..];
        }
    }

    internal void Clear() => Count = 0;
    internal void Release() { pages.Clear(); Count = 0; }
}
