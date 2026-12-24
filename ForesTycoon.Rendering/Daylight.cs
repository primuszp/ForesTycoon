using System;
using OpenTK.Mathematics;

namespace ForesTycoon.Rendering
{
    /// <summary>The light of one moment: where it comes from and its colours, and the season's colour shift.</summary>
    /// <param name="Azimuth">Direction the light comes from, degrees (the sun by day, the moon by night).</param>
    /// <param name="Elevation">Height of the light above the horizon, degrees (always above it).</param>
    /// <param name="SunTint">Multiplier on the direct light: warm and low at dawn and dusk, pale blue moonlight at night.</param>
    /// <param name="SkyTint">Multiplier on the ambient sky light.</param>
    /// <param name="GroundTint">Multiplier on green ground: fresh in spring, deep in summer, straw in autumn, faded in winter.</param>
    /// <param name="Night">0 by day … 1 deep night.</param>
    internal readonly record struct DaylightState(float Azimuth, float Elevation, Vector3 SunTint, Vector3 SkyTint, Vector3 GroundTint, float Night);

    /// <summary>The light of the frame being drawn. The game works out what it is; lit shaders read it here.</summary>
    internal static class Daylight
    {
        internal static readonly DaylightState Neutral =
            new(135, 48, Vector3.One, Vector3.One, Vector3.One, 0);

        /// <summary>The light of the frame being drawn; every lit shader reads its tints from here.</summary>
        private sealed class FrameLight { internal DaylightState Current = Neutral; internal DaylightState? Override; }
        private static FrameLight State => RenderDevice.GetState(static () => new FrameLight());
        internal static DaylightState Current { get => State.Current; set => State.Current = value; }
        /// <summary>Diagnostics: a fixed light instead of the calendar's.</summary>
        internal static DaylightState? Override { get => State.Override; set => State.Override = value; }
    }
}
