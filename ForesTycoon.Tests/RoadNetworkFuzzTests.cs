using System.Text.Json;

namespace ForesTycoon.Tests;

/// <summary>Random strokes, surfaces, bends, removals and bulldozing on flat and hilly ground.</summary>
[SpeciesBook]
public sealed class RoadNetworkFuzzTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    public void AnyOrderOfBuildingAndRemovingLeavesASoundNetwork(int seed, bool hills)
    {
        var settings = TerrainSettings.Default.WithNodeSize(17, 42);
        int Height(int u, int v) => hills ? 4 + (int)Math.Round(2.4 * Math.Sin(u * .45 + seed) + 1.8 * Math.Cos(v * .38 + seed)) : 4;
        using var world = new GameWorld(new TerrainMap(settings, Height));
        world.Forest.Clear();
        var map = world.Map;
        world.Logistics.Income = 1e9; // the network, not money
        var random = new Random(seed);
        int built = 0;
        for (int step = 0; step < 140; step++) {
            int a = random.Next(256), b = random.Next(3) == 0 ? random.Next(256) : Near(a);
            switch (random.Next(10)) {
                case < 6:
                    world.QueueRoadPath(a, b, false, (RoadPaving)random.Next(3), (RoadBend)random.Next(Enum.GetValues<RoadBend>().Length)); break;
                case < 8:
                    world.QueueRoadPath(a, b, true, RoadPaving.Asphalt, (RoadBend)random.Next(Enum.GetValues<RoadBend>().Length)); break;
                case 8: map.MarkSkidTrailPath(a, b); break;
                default: world.QueueBulldoze(a, Near(a), BulldozeFilter.All); break;
            }
            world.ExecutePendingCommands();
            built = Math.Max(built, map.Tiles.Count(t => map.IsRoadTile(t.Id)));
            AssertSound(map);
        }
        Assert.True(built > 40, $"only {built} road tiles");
        for (int row = 0; row < 16; row += 4) world.QueueBulldoze(row * 16, (row + 3) * 16 + 15, BulldozeFilter.All);
        world.ExecutePendingCommands();
        Assert.True(!map.Tiles.Any(t => map.IsNetworkTile(t.Id)), world.Logistics.Status);
        // No foundation stays behind in the ground.
        Assert.Empty(map.Capture().RoadHeights);

        int Near(int tile) => Math.Clamp(tile / 16 + random.Next(-5, 6), 0, 15) * 16 + Math.Clamp(tile % 16 + random.Next(-5, 6), 0, 15);

        void AssertSound(TerrainMap map)
        {
            Span<int> next = stackalloc int[4]; Span<int> back = stackalloc int[4];
            var group = new Dictionary<int, int>();
            foreach (var tile in map.Tiles) {
                int count = map.GetNetworkNeighbours(tile.Id, next);
                if (!map.IsNetworkTile(tile.Id)) Assert.Equal(0, count);
                for (int i = 0; i < count; i++) {
                    Assert.True(map.IsNetworkTile(next[i]));
                    Assert.True(map.AreNetworkNeighbours(tile.Id, next[i]));
                    Assert.True(back[..map.GetNetworkNeighbours(next[i], back)].Contains(tile.Id), $"{tile.Id} -> {next[i]} is one-way");
                }
                if (!map.IsNetworkTile(tile.Id) || group.ContainsKey(tile.Id)) continue;
                var queue = new Queue<int>([tile.Id]); group[tile.Id] = tile.Id;
                while (queue.TryDequeue(out int id)) {
                    int n = map.GetNetworkNeighbours(id, back);
                    for (int i = 0; i < n; i++) if (group.TryAdd(back[i], tile.Id)) queue.Enqueue(back[i]);
                }
            }
            var tiles = group.Keys.ToArray();
            for (int i = 0; i < 6 && tiles.Length > 1; i++) {
                int from = tiles[random.Next(tiles.Length)], to = tiles[random.Next(tiles.Length)];
                var path = map.FindNetworkPath(from, to);
                Assert.Equal(group[from] == group[to], path.Length > 0);
                for (int k = 1; k < path.Length; k++) Assert.True(map.AreNetworkNeighbours(path[k - 1], path[k]));
            }
            var state = map.Capture();
            var restored = new TerrainMap(settings, Height); restored.Restore(state);
            Assert.Equal(JsonSerializer.Serialize(state), JsonSerializer.Serialize(restored.Capture()));
            foreach (var tile in map.Tiles) Assert.Equal(map.GetNetworkEdges(tile.Id), restored.GetNetworkEdges(tile.Id));
        }
    }
}
