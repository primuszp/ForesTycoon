namespace ForesTycoon.Rendering
{
    /// <summary>Asset units converted to the same world coordinates as the terrain and trees.</summary>
    internal static class DioramaScale
    {
        // Land and water tile borders share a screen-space width at every zoom.
        internal static float TileGridPixels => 1.4f * RenderDevice.Environment.PixelScale;
        internal const float ToolOutlinePoints = 1.5f, ParcelBoundaryPoints = 1f;

        /// <summary>World size of one unit of a truck model that is <paramref name="modelWidth"/> wide: a road truck is 2.55 m.</summary>
        internal static float Truck(float modelWidth) => WorldScale.TruckWidth / modelWidth;

        // The rail models use the distance between the two wheel contact lines as their reference.
        internal const float RailUnit = WorldScale.RailGauge / (2 * RailwayTrack.HalfGauge);
        internal const float HallWidth = 16f * WorldScale.MetresToWorld;
        // The depot's arched hall, 26.7 × 12.3 m: it fits between its bays and the fence with a drive to the door in its end.
        internal const float DepotHallWidth = 26.7f * WorldScale.MetresToWorld;
        internal const float CabinWidth = 5f * WorldScale.MetresToWorld;

        /// <summary>
        /// Longest side of the sawmill building (not its scattered yard props) as a share of the
        /// 2×2 tile footprint. The log piles around it are pulled inside the footprint edge.
        /// </summary>
        internal const float SawmillFootprintFill = 0.90f;

        /// <summary>Uniform scale applied to the imported elk (raw model: ≈2.3 long, ≈2.4 tall).</summary>
        internal const float Elk = WildlifeSystem.BodyScale;

        /// <summary>Longest side of the fish model in world units.</summary>
        internal const float FishLength = .7f * WorldScale.MetresToWorld;

        internal static float SawmillFootprint(float tileWidth, float tileHeight) =>
            2f * System.Math.Min(tileWidth, tileHeight);

        internal static float SawmillWidth(float tileWidth, float tileHeight) =>
            System.Math.Min(28 * WorldScale.MetresToWorld, SawmillFootprint(tileWidth, tileHeight) * SawmillFootprintFill);
    }
}
