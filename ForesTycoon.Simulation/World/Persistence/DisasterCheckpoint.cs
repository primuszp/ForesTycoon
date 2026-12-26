namespace ForesTycoon
{
    internal sealed record FireCheckpoint(int Tile, float Intensity, float Burned);
    internal sealed record ScorchCheckpoint(int Tile, double Year);
    internal sealed record PestCheckpoint(int Tile, float Density, float Enemies, float Defoliation);
    internal sealed record FireTruckCheckpoint(int Id, int Home, int Tile, int Target, int PathIndex, int[] Path, double Progress, double Water, FireTruckPhase Phase,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] double Speed = 0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RigState Ride = null);
    /// <summary>Natural disturbances. Pest cells at the endemic level are omitted and restored to it.</summary>
    internal sealed record DisasterCheckpoint(double Accumulated, ulong Step, int InsectYear, int NextTruckId,
        FireCheckpoint[] Fires, ScorchCheckpoint[] Scorched, PestCheckpoint[] Pests, FireTruckCheckpoint[] Trucks,
        int WindthrownTrees, int BurnedTiles, int InsectKilledTrees, int SnowBrokenTrees = 0, double ForcedSnowLoad = 0,
        double BurnedVolume = 0, double BurnedValue = 0);
}
