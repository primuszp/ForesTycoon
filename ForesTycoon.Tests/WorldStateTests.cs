using System.Reflection;

namespace ForesTycoon.Tests;

[SpeciesBook]
public class WorldStateTests
{
    [Fact]
    public void AnOrderCutShortByALoadDoesNotContinueOnTheLoadedEstate()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.QueuePlaceForestryOffice(67);
        world.QueueCompartment([8 * 16 + 3, 10 * 16 + 3, 10 * 16 + 5, 8 * 16 + 5]);
        world.ExecutePendingCommands();
        using var save = new MemoryStream(); world.Save(save); save.Position = 0;
        world.QueueCompartmentOrder(world.Logistics.Compartments[0].Tiles[0], CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        for (int i = 0; i < 20000 && world.Logistics.ReadyOrders.Count == 0; i++) world.Logistics.Update(1d / 30);
        world.ContinueCommands(1);
        Assert.True(world.CommandPending);
        world.Load(save);
        Assert.False(world.CommandPending);
        world.ExecutePendingCommands();
        Assert.Equal(0, world.ForestTreeCount);
    }

    [Fact]
    public void ARestartedTrialReadsItsOwnTuning()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        double price = world.Tuning[Tune.DieselPrice] * 2;
        using var next = world.Restarted(new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_, _) => 4),
            GameTuning.FromOverrides(new Dictionary<string, double> { ["DieselPrice"] = price }));
        const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic;
        object state = typeof(SimulationWorld).GetField("state", all)!.GetValue(next)!;
        object binding = state.GetType().GetField("RuleValues", all)!.GetValue(state)!;
        Assert.Equal(price, (double)binding.GetType().GetMethod("ReadRule", all)!.Invoke(binding, ["tuning.DieselPrice"])!, 4);
    }

    [Fact]
    public void RepairingAWornRoadStaysWithinTheCredit()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Asphalt);
        for (int tile = 34; tile <= 210; tile += 16) world.Map.SetRoadCondition(tile, .2f);
        double cost = world.RoadRepairCost(34, 210);
        world.QueueTuning(new Dictionary<string, double> { ["CreditLimit"] = cost / 2 });
        world.QueueRoadRepair(34, 210);
        world.ExecutePendingCommands();
        Assert.Equal(0, world.Expenses);
        Assert.Equal(.2f, world.Map.GetRoadCondition(130));
        Assert.Equal(Economy.NoFunds, world.Logistics.Status);
    }

    [Fact]
    public void PlantingStopsWhereTheCreditEnds()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        double perTile = world.TileArea / 10000 * world.Tuning[Tune.PlantingCostPerHa];
        world.QueueTuning(new Dictionary<string, double> { ["CreditLimit"] = perTile * 2.5 });
        world.QueuePlantForestArea(163, 168, ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Equal(2, world.LastForestryArea.Applied);
        Assert.Equal(2 * perTile, world.Expenses, 6);
    }

    [Fact]
    public void TheEditorStartsFromTheOpeningSceneAndKeepsTheGamesRuleLink()
    {
        string scene = WorldLoader.OpeningScenePath()!;
        var editor = new ForesTycoon.Editor.RuleEditorView(scene);
        const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic;
        Assert.Equal(RuleProject.DefaultPath, typeof(ForesTycoon.Editor.RuleEditorView).GetProperty("projectPath", all)!.GetValue(editor));
        Assert.False(editor.OverwritesOtherScene(scene));
        string other = Path.GetTempFileName();
        try { Assert.True(editor.OverwritesOtherScene(other)); } finally { File.Delete(other); }
        Assert.False(editor.OverwritesOtherScene(other));
    }
}
