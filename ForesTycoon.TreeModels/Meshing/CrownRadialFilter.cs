using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon.TreeModels;

/// <summary>Low-pass filter on the sampling sphere. Changes the shell radius, keeping each ray,
/// the centre of its lobe and the existing triangulation. A constant radius is an exact fixed point.</summary>
internal sealed class CrownRadialFilter
{
    private static readonly Dictionary<(int Samples, int Anchors), CrownRadialFilter> Cache = new();
    private readonly record struct Tap(int Index, float Weight);
    private readonly int[] offsets;
    private readonly Tap[] taps;

    internal static CrownRadialFilter For(int samples, int anchors)
    {
        lock (Cache)
        {
            var key = (samples, anchors);
            if (!Cache.TryGetValue(key, out var filter))
                Cache[key] = filter = new(LobeCrownMesh.Sphere(samples, anchors).Directions, anchors == 0 ? samples : anchors);
            return filter;
        }
    }

    private CrownRadialFilter(Vector3[] directions, int guides)
    {
        // Coarse rays come first in a nested lattice. Using those same guides on both meshes
        // gives a shared ray exactly the same filtered position at medium and near LOD.
        // Scale the squared chord support with the area per guide. Cap it on sparse shells
        // so that a far crown does not mix the opposite sides of a branch mass.
        float widthSquared = Math.Min(1.5f, 3.6f * 4 * MathF.PI / guides);
        const float neighbourBlend = .58f;
        offsets = new int[directions.Length + 1];
        var weights = new List<Tap>();
        for (int i = 0; i < directions.Length; i++)
        {
            offsets[i] = weights.Count;
            float sum = 0;
            for (int j = 0; j < guides; j++)
            {
                float w = 1 - (directions[i] - directions[j]).LengthSquared / widthSquared;
                if (w <= 0) continue;
                w *= w;
                weights.Add(new(j, w));
                sum += w;
            }
            for (int k = offsets[i]; k < weights.Count; k++)
                weights[k] = new(weights[k].Index, neighbourBlend * weights[k].Weight / sum);
        }
        offsets[^1] = weights.Count;
        taps = weights.ToArray();
    }

    internal float Radius(int index, ReadOnlySpan<float> raw)
    {
        float centre = raw[index], delta = 0;
        for (int i = offsets[index]; i < offsets[index + 1]; i++)
            delta += taps[i].Weight * (raw[taps[i].Index] - centre);
        return centre + delta;
    }
}
