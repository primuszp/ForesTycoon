namespace ForesTycoon.Rendering
{
    /// <summary>
    /// One shared size table for everything placed on the terrain. Land and trees use
    /// <see cref="WorldScale.MetresToWorld"/> (a tile is 5 world units); road vehicles use
    /// <see cref="WorldScale.RoadMetre"/>, forest machines and logs <see cref="WorldScale.ModelMetre"/>.
    ///
    ///   elk (≈1.3 tall)  &lt;  truck (2.04 wide, two pass on a road)  &lt;  road = tile (5)
    ///   truck  &lt;  sawmill (building ≈8 × 7, roof ≈6, chimney ≈10; yard props fill the 2×2 tiles)
    ///   sawmill roof  ≈  mature trees (≈6–8 tall)
    ///
    /// Only animals are drawn a little larger, to stay visible from the default camera.
    /// </summary>
    internal static class DioramaScale
    {
        // Land and water tile borders share a screen-space width at every zoom.
        internal const float TileGridPixels = 1.08f;
        internal const float ToolOutlinePoints = 1.5f, ParcelBoundaryPoints = 1f;

        /// <summary>World size of one unit of a truck model that is <paramref name="modelWidth"/> wide: a road truck is 2.55 m.</summary>
        internal static float Truck(float modelWidth) => 2.55f * WorldScale.RoadMetre / modelWidth;

        /// <summary>Rails and trains as a share of the tile-wide drawing they were modelled in.</summary>
        internal const float Railway = 1f;

        /// <summary>
        /// Longest side of the sawmill building (not its scattered yard props) as a share of the
        /// 2×2 tile footprint. The log piles around it are pulled inside the footprint edge.
        /// </summary>
        internal const float SawmillFootprintFill = 0.90f;

        /// <summary>Upward stretch of the sawmill: its plot cannot grow, but it has to stand well above a truck.</summary>
        internal const float SawmillHeight = 1.3f;

        /// <summary>Uniform scale applied to the imported elk (raw model: ≈2.3 long, ≈2.4 tall).</summary>
        internal const float Elk = WildlifeSystem.BodyScale;

        /// <summary>Longest side of the fish model in world units.</summary>
        internal const float FishLength = 0.55f;

        internal static float SawmillFootprint(float tileWidth, float tileHeight) =>
            2f * System.Math.Min(tileWidth, tileHeight);

        internal static float SawmillWidth(float tileWidth, float tileHeight) =>
            SawmillFootprint(tileWidth, tileHeight) * SawmillFootprintFill;
    }
}
