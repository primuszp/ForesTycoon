namespace ForesTycoon.Tests;

public class PreparedClimateTests
{
    private sealed class Habitat : IForestHabitat
    {
        public int TileCount => 128 * 128;
        public int Seed => 42;
        public (int Columns, int Rows) TileGrid => (128, 128);
        public bool CanSupportForest(int id) => true;
        public float GetMoisture(int id) => .5f;
        public float GetNormalizedElevation(int id) => id % 17 / 17f;
        public int GetAdjacentTileIds(int id, Span<int> result) => 0;
    }

}
