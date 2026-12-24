using System;
using System.Collections.Generic;

namespace ForesTycoon.Rendering;

/// <summary>Reusable CPU mesh storage. Growing a stream never copies previously assembled geometry.</summary>
public sealed class MeshPages<T> where T : unmanaged
{
    // A page is also a GPU transfer unit. Keep the long-lived vertex streams
    // above the small-object heap threshold so collections do not move them.
    public const int PageSize = 8192;
    private readonly List<T[]> pages = new();
    public int Count { get; private set; }
    public int Capacity => pages.Count * PageSize;

    public ReadOnlySpan<T> PageAt(int first)
    {
        if (first < 0 || first >= Count) throw new ArgumentOutOfRangeException(nameof(first));
        int slot = first % PageSize;
        return pages[first / PageSize].AsSpan(slot, Math.Min(PageSize - slot, Count - first));
    }

    // The caller fills exactly the returned slice, then requests the next one if necessary.
    public Span<T> Append(int requested)
    {
        if (requested <= 0) throw new ArgumentOutOfRangeException(nameof(requested));
        int page = Count / PageSize, offset = Count % PageSize;
        if (page == pages.Count) pages.Add(GC.AllocateUninitializedArray<T>(PageSize));
        int length = Math.Min(requested, PageSize - offset);
        Count = checked(Count + length);
        return pages[page].AsSpan(offset, length);
    }

    public void AddRange(ReadOnlySpan<T> source)
    {
        while (!source.IsEmpty) {
            var target = Append(source.Length);
            source[..target.Length].CopyTo(target);
            source = source[target.Length..];
        }
    }

    public void Clear() => Count = 0;
    public void Release() { pages.Clear(); Count = 0; }
}
