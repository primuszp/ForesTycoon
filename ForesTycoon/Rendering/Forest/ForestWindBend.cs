using System;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>
    /// Downwind lean of the canopy per metre of height. Drag grows with the square of the wind speed, so a breeze
    /// barely stirs the crowns and a storm bends them hard (the stem-bending model of GPU Gems 3, ch. 16).
    /// </summary>
    internal static class ForestWindBend
    {
        // StormSpeed is in the visual wind scale (WeatherVisualState.Wind), where a storm reaches about 6-7.
        internal const float MaxLean = .35f, StormSpeed = 6;

        internal static Vector2 Lean(Vector2 wind)
        {
            float speed = wind.Length;
            if (speed < 1e-4f) return Vector2.Zero;
            float strength = MathF.Min(1, speed / StormSpeed);
            return wind / speed * (MaxLean * strength * strength);
        }
    }
}
