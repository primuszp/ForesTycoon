using System;

namespace ForesTycoon
{
    /// <summary>
    /// Presentation ice on standing water, 0..1. Frost thickens it in proportion to the degrees below zero and a thaw
    /// melts it twice as fast, so ice lags the weather like real ice does. Shallow puddles freeze first, ponds later.
    /// </summary>
    internal static class WaterIce
    {
        internal const float ShallowThreshold = .25f, DeepThreshold = .75f;

        internal static float Step(float ice, double celsius, double seconds)
        {
            double rate = celsius < 0 ? -celsius * .004 : -celsius * .008;
            return (float)Math.Clamp(ice + rate * seconds, 0, 1);
        }

        internal static bool Frozen(float ice, bool deep) => ice >= (deep ? DeepThreshold : ShallowThreshold);
    }
}
