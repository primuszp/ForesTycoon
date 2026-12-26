namespace ForesTycoon.Engine
{
    /// <summary>Simulation distances and model dimensions are in metres. Convert once at the world boundary.</summary>
    internal static class WorldScale
    {
        internal const float MetresToWorld = .32f;
        internal const float SawHeight = .22f * MetresToWorld;
        internal const float TruckWidth = 2.55f * MetresToWorld;
        internal const float LaneWidth = 3.6f * MetresToWorld;
        internal const float LaneOffset = LaneWidth / 2;
        internal const float RailGauge = 1.435f * MetresToWorld;
        internal const float RailHeadHeight = .7f * MetresToWorld;
        internal const float CrossingHalfDeck = 1.35f * MetresToWorld;
        internal const float CrossingHalfRamp = 6.4f * MetresToWorld;

        // Match the flat tangents on the OpenCascade approach panels at the rail and road.
        internal static float CrossingRise(float distance)
        {
            float t = System.Math.Clamp((CrossingHalfRamp - System.Math.Abs(distance)) / (CrossingHalfRamp - CrossingHalfDeck), 0, 1);
            return RailHeadHeight * t * t * (3 - 2 * t);
        }
    }
}
