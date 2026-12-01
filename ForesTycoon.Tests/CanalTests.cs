namespace ForesTycoon.Tests;

public class CanalTests
{
    [Fact]
    public void CanalBedNeverRisesAlongTheStroke()
    {
        // A ridge (height 4) between a low start (2) and the rest of the map (3).
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (u, v) => u < 2 ? 2 : u == 4 ? 4 : 3);
        int start = map.GetTile(0, 4).Id, end = map.GetTile(7, 4).Id;

        Assert.NotEmpty(map.DigCanal(start, end));

        int previous = int.MaxValue;
        for (int u = 0; u < 8; u++)
        {
            int low = map.GetTile(u, 4).Low;
            Assert.True(low <= previous, $"bed rose at column {u}");
            previous = low;
        }
        Assert.Equal(map.GetTile(0, 4).Low, map.GetTile(4, 4).Low); // the ridge is cut down to the start's level
    }

    [Fact]
    public void PreviewMatchesDigOutcome()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (u, v) => u == 4 ? 4 : 3);
        int start = map.GetTile(0, 4).Id, end = map.GetTile(7, 4).Id;
        Assert.True(map.CanDigCanal(start, end));
        Assert.NotEmpty(map.DigCanal(start, end));
        Assert.False(map.CanDigCanal(start, end)); // nothing left to cut
    }

    [Fact]
    public void CanalCommandRunsInsideSlicedCommandWork()
    {
        using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        world.QueueDigCanal(0, 15); // regression: synchronous completion inside sliced work threw here
        world.ExecutePendingCommands();
    }
}
