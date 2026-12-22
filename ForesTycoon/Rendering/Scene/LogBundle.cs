using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>Draws the wood of one log place with trunks as thick as the felled trees: one log, or a bundle of thinner ones.</summary>
internal static class LogBundle
{
    /// <summary>Radius of each trunk relative to the place's nominal radius.</summary>
    /// <param name="ratio">Real trunk radius over the nominal radius; 0 when the trees are unknown.</param>
    internal static float Size(float ratio, out int count)
    {
        count = ratio <= 0 || ratio >= .5f ? 1 : ratio >= .35f ? 3 : 7;
        return ratio <= 0 ? 1 : count switch { 1 => Math.Min(ratio, 1.2f), 3 => Math.Min(ratio, .464f), _ => Math.Clamp(ratio, .15f, .333f) };
    }

    /// <summary>Centre of a trunk across the bundle, in nominal radii.</summary>
    internal static Vector3 Offset(int count, int index)
    {
        if (count == 1 || count == 7 && index == 6) return default;
        float angle = index * MathF.Tau / Math.Min(count, 6) + (count == 3 ? -MathF.PI / 6 : 0), distance = count == 3 ? .536f : .667f;
        return new(0, MathF.Cos(angle) * distance, MathF.Sin(angle) * distance);
    }

    /// <summary>Size of a log that pops into its place: it grows fast, overshoots a little and settles.</summary>
    internal static float Pop(float progress)
    {
        float t = Math.Clamp(progress / .7f, 0, 1) - 1;
        return 1 + 2.7f * t * t * t + 1.7f * t * t;
    }
}
