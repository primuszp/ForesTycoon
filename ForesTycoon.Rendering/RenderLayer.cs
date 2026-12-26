namespace ForesTycoon.Rendering
{
    public enum RenderLayer
    {
        TerrainBase = 100,
        TerrainSkirts = 110,
        Underwater = 190,
        WaterSurface = 200,
        WaterWalls = 210,
        RiverFallback = 220,
        Foundations = 300,
        // Depth-test against the finished ground, then let shoulders and paving cover the grid.
        Grid = 350,
        DecalBegin = 390,
        Roads = 410,
        HoverOverlay = 420,
        PlacementPreview = 425,
        DecalEnd = 430,
        Props = 500,
        Buildings = 520,
        Animals = 550,
        Vehicles = 600,
        Effects = 700,
        Weather = 710,
        Interface = 800,
        DebugOverlay = 900
    }
}
