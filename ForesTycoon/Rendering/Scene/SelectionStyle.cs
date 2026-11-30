using System;
using System.Drawing;

namespace ForesTycoon
{
    /// <summary>
    /// One palette for every highlight drawn in the world (docs/ui-ux-design.md §8), matched to the HUD: honey amber for
    /// the pointed tile, light moss for a valid plan, clay for an invalid plan or a removal. Fills stay calm; only the
    /// outline breathes, on wall-clock time so it keeps moving while the simulation is paused.
    /// </summary>
    internal static class SelectionStyle
    {
        internal static readonly Color Amber = Color.FromArgb(230, 179, 90), Moss = Color.FromArgb(125, 164, 91),
            Clay = Color.FromArgb(226, 131, 107), Sand = Color.FromArgb(232, 214, 160);

        internal static Color Fill(Color c, int alpha = 56) => Color.FromArgb(alpha, c);
        internal static Color Line(Color c) => Color.FromArgb((int)(150 + 95 * Pulse()), c);

        /// <summary>Valid plans read moss, removals and invalid plans clay; a foundation plan (earthwork) reads sand.</summary>
        internal static Color Plan(bool valid, bool removal = false, bool foundation = false) =>
            !valid || removal ? Clay : foundation ? Sand : Moss;

        /// <summary>A calm 0-1 breathing wave (1.6 s), from wall-clock time.</summary>
        internal static float Pulse(float period = 1.6f) =>
            .5f + .5f * MathF.Sin((float)(Environment.TickCount64 % 1_000_000 / 1000.0 * MathF.Tau / period));
    }
}
