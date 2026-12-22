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

    /// <summary>A trunk of a load between stakes: rows from the deck up, each lying in the hollows of the one below.</summary>
    /// <returns>Sideways place from the middle, and height of the centre above the deck.</returns>
    internal static Vector2 Packed(float width, float radius, int index)
    {
        int full = Math.Max(1, (int)(width / (2 * radius) + .001f));
        // A row that has a trunk's half to spare holds as many as the one below it, shifted.
        int second = width >= (2 * full + 1) * radius ? full : Math.Max(1, full - 1);
        int pair = index / (full + second), place = index % (full + second), row = pair * 2 + (place >= full ? 1 : 0);
        if (place >= full) place -= full;
        float shift = second == full && full > 1 ? row % 2 == 0 ? -.5f : .5f : 0;
        float middle = ((row % 2 == 0 ? full : second) - 1) * .5f;
        return new((place - middle + shift) * 2 * radius, radius + row * radius * (full > 1 ? MathF.Sqrt(3) : 2));
    }

    /// <summary>Trunk radius to draw and how many trunks make up the wood of <paramref name="places"/> nominal logs.</summary>
    internal static int Trunks(int places, float ratio, out float size)
    {
        size = Math.Clamp(ratio, .3f, 1.2f);
        return Math.Max(1, (int)MathF.Round(places / (size * size)));
    }

    /// <summary>Size of a log that pops into its place: it grows fast, overshoots a little and settles.</summary>
    internal static float Pop(float progress)
    {
        float t = Math.Clamp(progress / .7f, 0, 1) - 1;
        return 1 + 2.7f * t * t * t + 1.7f * t * t;
    }
}
