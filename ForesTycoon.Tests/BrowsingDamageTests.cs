namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class BrowsingDamageTests
{
    [Fact]
    public void WearOpensBoundaryTilesAndRepairRestoresProtectionForTheQuotedPrice()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 2));
        var rules = world.RuleProjectDocument;
        rules.Behaviors.Graphs.Single(g => g.Hook == "forest.fenceWear").Nodes.Single().Value = .5;
        rules.Behaviors.Graphs.Single(g => g.Hook == "forest.fenceRepairCost").Nodes.Single().Value = 3;
        world.QueueRuleProject(rules);
        world.Map.BuildRoadTilePath(101, 117, RoadPaving.Dirt);   // a compartment is drawn only beside a road
        world.QueueCompartment([102, 150, 152, 104]);
        world.QueueCompartmentOrder(102, CompartmentWork.BuildFence);
        world.ExecutePendingCommands();
        var logistics = world.Logistics;
        var parcel = Assert.Single(logistics.Compartments);
        int[] boundary = parcel.Outline.Select(s => s.Tile).Distinct().OrderBy(t => logistics.BreachAt(1, t)).ToArray();
        logistics.AdvanceFenceWear(1);
        Assert.Equal(.5, logistics.FenceDamage(1));
        Assert.False(logistics.FenceBlocks(boundary[0], -1, 42));
        Assert.True(logistics.FenceBlocks(boundary[^1], -1, 42));
        Assert.False(logistics.FenceBlocks(101, boundary[0], 42));
        Assert.True(logistics.FenceBlocks(101, boundary[^1], 42));
        world.QueueCompartmentOrder(102, CompartmentWork.SetFenceMaintenance, 1);
        world.ExecutePendingCommands();
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        logistics = world.Logistics;
        Assert.Contains(1, logistics.MaintainedFences);
        Assert.Equal(.5, logistics.FenceDamage(1));
        Assert.False(logistics.FenceBlocks(boundary[0], -1, 42));
        double before = world.Expenses;
        double price = logistics.FenceRepairPrice(1, logistics.FenceLength(parcel));
        Assert.Equal(1.5 * logistics.FenceLength(parcel), price, 8);
        world.QueueCompartmentOrder(102, CompartmentWork.RepairFence);
        world.QueueCompartmentOrder(102, CompartmentWork.RepairFence);
        world.ExecutePendingCommands();
        Assert.Equal(before + price, world.Expenses, 8);
        Assert.Equal(0, logistics.FenceDamage(1));
        Assert.True(logistics.FenceBlocks(boundary[0], -1, 42));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void FenceUsesEditedPriceAndProtectionAndSurvivesReload(double protection)
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 2));
        var rules = world.RuleProjectDocument;
        rules.Behaviors.Graphs.Single(g => g.Hook == "forest.fenceUnitCost").Nodes.Single().Value = 3.5;
        rules.Behaviors.Graphs.Single(g => g.Hook == "forest.fenceProtection").Nodes.Single().Value = protection;
        world.QueueRuleProject(rules);
        world.Map.BuildRoadTilePath(101, 117, RoadPaving.Dirt);   // a compartment is drawn only beside a road
        world.QueueCompartment([102, 150, 152, 104]);
        world.QueueCompartmentOrder(102, CompartmentWork.BuildFence);
        world.QueueCompartmentOrder(102, CompartmentWork.BuildFence);
        world.ExecutePendingCommands();
        var parcel = Assert.Single(world.Logistics.Compartments);
        Assert.Equal(3.5 * world.Logistics.FenceLength(parcel), world.Expenses, 6);
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        Assert.Contains(parcel.Number, world.Logistics.FencedCompartments);
        Assert.Equal(protection == 1, world.Logistics.FenceBlocks(102, 101, 42));
        Assert.Equal(protection == 1, world.Logistics.FenceBlocks(101, 102, 42));
        Assert.False(world.Logistics.FenceBlocks(103, 102, 42));
    }

    [Trait("Category", "Slow")]
    [Fact]
    public void GrazingHerdDamagesPlantationAtNormalTickRateOnlyWhenTheProjectAllowsIt()
    {
        static (float Damage, int Affected) Grow(bool enabled)
        {
            using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_, _) => 2), 120);
            var project = world.RuleProjectDocument;
            project.Rules.Single(r => r.Id == "forest.browsing").Enabled = enabled;
            world.QueueRuleProject(project);
            world.Forest.Clear();
            world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [17] = ForestSpecies.Oak, [25] = ForestSpecies.Oak, [33] = ForestSpecies.Oak });
            world.QueueCompartment([18, 42, 44, 20]);
            world.Map.BuildRoadTilePath(10, 11, RoadPaving.Dirt);   // work needs a road beside the compartment
            world.QueueCompartmentOrder(18, CompartmentWork.Plant, (int)ForestSpecies.Oak);
            world.ExecutePendingCommands();
            for (int tick = 0; tick < 18000; tick++) world.Update(1d / 30);
            var parcel = world.Logistics.Compartments.Single();
            var trees = world.Forest.IndividualTrees.Patches.Where(p => parcel.Tiles.Contains(p.Key)).SelectMany(p => p.Value.Trees.Take(p.Value.Count)).ToArray();
            return (trees.Sum(t => t.BrowsedHeight), trees.Count(t => t.BrowsedHeight > 0));
        }
        var treated = Grow(true);
        Assert.True(treated.Affected > 0 && treated.Damage > 0);
        Assert.Equal((0f, 0), Grow(false));
        Console.WriteLine($"Browsing after five years: {treated.Affected} living trees, {treated.Damage:F3} m.");
    }

    [Fact]
    public void LocalGrazingShortensReachableOakLeadersAndPersistsTheLoss()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_, _) => 2));
        world.Forest.Clear();
        world.QueueCompartment([18, 42, 44, 20]);
        world.Map.BuildRoadTilePath(10, 11, RoadPaving.Dirt);   // work needs a road beside the compartment
        world.QueueCompartmentOrder(18, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.True(world.Forest.IndividualTrees.TryGet(18, out var visited));
        Assert.True(world.Forest.IndividualTrees.TryGet(19, out var untouched));
        var sapling = visited.Trees[0];
        double year = world.Forest.ForestYear;
        visited.Trees[1] = visited.Trees[1] with { Dimensions = visited.Trees[1].Dimensions with { Height = 3 } };
        world.Wildlife.Animals.Clear();
        world.Wildlife.Animals.Add(new WildlifeSystem.Deer { Id = 1, TileId = 18, TargetTile = 18,
            Hunger = .8f, Initialized = true, World = world, System = world.Wildlife });
        var rules = world.RuleProjectDocument.Rules.Where(r => r.Id is "wildlife.grazing" or "forest.browsing").ToList();
        var engine = new RuleEngine(rules, new(), Array.Empty<string>(), world.ReadRuleValue);
        engine.Run(world, 1, year, "wildlife");
        Assert.True(world.Wildlife.Forage(18) > 0);
        engine.Run(world, 1d / 12, year, "month");
        Assert.Null(engine.LastError);
        Assert.True(visited.Trees[0].BrowsedHeight > 0);
        Assert.Equal(sapling.At(year).Height - visited.Trees[0].At(year).Height, visited.Trees[0].BrowsedHeight, 5);
        Assert.Equal(0, visited.Trees[1].BrowsedHeight);
        Assert.All(untouched.Trees.Take(untouched.Count), t => Assert.Equal(0, t.BrowsedHeight));
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        Assert.True(world.Forest.IndividualTrees.TryGet(18, out var restored));
        Assert.Equal(visited.Trees[0].BrowsedHeight, restored.Trees[0].BrowsedHeight);
    }
}
