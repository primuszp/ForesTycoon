using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class ManagementInvestmentTests
{
    private static GameWorld Build(bool editor)
    {
        using var seed = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        var project = seed.RuleProjectDocument;
        project.World = SimulationLoader.CaptureScenario(seed);
        if (editor) {
            var document = new EditorDocument();
            document.Load(EditorProjectLoader.Prepare(project));
            project = document.Capture().Clone();
        }
        var world = WorldLoader.CreateProject(project);
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.QueuePlaceDepot(67);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.Depots);
        return world;
    }

    [Fact]
    public void MapOrdersAndIndependentEmptyPoliciesSurviveSavingWithCommandsPending()
    {
        using var world = Build(false);
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [136] = ForestSpecies.Oak });
        world.QueueSkidTrailPath(130, 135, false);
        world.QueueStackSite(151, false);
        world.QueueStackSite(147, false);
        world.QueuePlaceSawmill(195);
        world.QueueCompartment([136, 152, 153, 137]);
        world.QueueCompartmentOrder(136, CompartmentWork.Harvest);
        world.ExecutePendingCommands();
        var processor = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var forwarder = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var truck = world.Logistics.Trucks.Single();
        world.QueueRepeatHaul(processor.Id, true, machine: true);
        world.QueueSendVehicle(processor.Id, 136, 151, false);
        world.QueueSendVehicle(forwarder.Id, 151, 147, false);
        world.QueueSendVehicle(truck.Id, 147, 195, true);
        using var copy = Reload(world);
        copy.ExecutePendingCommands();
        var l = copy.Logistics;
        processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        forwarder = l.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        truck = l.Trucks.Single();
        Assert.NotNull(processor.Site);
        Assert.Contains(136, processor.Site.Tiles);
        Assert.True(processor.WaitWhenEmpty);
        Assert.False(truck.RepeatHaul);
        Assert.Same(l.StackAt(151), processor.Target);
        Assert.Same(processor.Target, forwarder.Source);
        Assert.Equal(147, forwarder.Destination);
        Assert.Same(l.StackAt(147), truck.Source);
        Assert.Equal(195, truck.Destination);
    }

    private static void SetTruckAccess(SimulationWorld world, string formula)
    {
        var project = world.RuleProjectDocument;
        var hook = LogisticsRules.Hooks.Single(h => h.Id == "route.allow" && h.Kind == "logisticsTruck");
        var graphs = project.Behaviors.Graphs;
        int i = graphs.FindIndex(g => g.Hook == hook.Id && g.Kind == hook.Kind);
        graphs[i] = RuleFormula.Compile(formula, new() { Id = graphs[i].Id, Hook = hook.Id, Kind = hook.Kind },
            hook.Inputs.Select(k => new FormulaName(k, BehaviorOperation.Input, k)).ToArray());
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData("ha(machine.cargo > 10; 0; 1)", false, 10, 10, 2)]
    [InlineData("ha(machine.cargo > 10; 0; 1)", true, 10, 10, 2)]
    [InlineData("1", false, 22)]
    [InlineData("0", false)]
    public void TruckChecksItsLoadBeforeEachTrip(string formula, bool startEmpty, params int[] expected)
    {
        using var world = Build(true);
        world.QueueStackSite(147, false);
        world.QueuePlaceSawmill(195);
        SetTruckAccess(world, formula);
        var truck = world.Logistics.Trucks.Single();
        var stack = world.Logistics.StackAt(147);
        if (!startEmpty) stack.Add(22, 100);
        world.QueueSendVehicle(truck.Id, 147, 195, true);
        world.QueueRepeatHaul(truck.Id, true);
        world.ExecutePendingCommands();
        if (expected.Length == 0) {
            Assert.Equal(TruckPhase.Parked, truck.Phase);
            Assert.Equal(22, stack.Volume);
            return;
        }
        Assert.NotEqual(TruckPhase.Parked, truck.Phase);
        var loads = new List<float>();
        bool moving = false;
        for (int i = 0; i < 2400 && world.Logistics.MillAt(195).Received < 21.999; i++) {
            if (startEmpty && i == 150) stack.Add(22, 100);
            world.Update(1d / 30);
            bool hauling = truck.Vehicle is { Transit: false, TransportState: VehicleTransportState.Hauling };
            if (hauling && !moving) loads.Add(truck.Vehicle!.CargoAmount);
            moving = hauling;
        }
        Assert.Equal(expected.Length, loads.Count);
        for (int i = 0; i < loads.Count; i++) Assert.Equal(expected[i], loads[i], 3);
        Assert.Equal(22, world.Logistics.MillAt(195).Received, 3);
        Assert.Equal(0, stack.Volume, 3);
    }

    [Fact]
    public void WaitingTruckUsesTheNewWeightLimitWhenStockArrives()
    {
        using var world = Build(true);
        world.QueueStackSite(147, false);
        world.QueuePlaceSawmill(195);
        SetTruckAccess(world, "ha(machine.cargo > 10; 0; 1)");
        var truck = world.Logistics.Trucks.Single();
        world.QueueSendVehicle(truck.Id, 147, 195, true);
        world.QueueRepeatHaul(truck.Id, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 250; i++) world.Update(1d / 30);
        Assert.Equal(VehicleTransportState.Waiting, truck.Vehicle!.TransportState);
        SetTruckAccess(world, "ha(machine.cargo > 23; 0; 1)");
        world.Logistics.StackAt(147).Add(22, 100);
        // Allow one full 50-second crane cycle at the default 4x vehicle pace.
        const int cycleTicks = 50 * 30 / 4;
        for (int i = 0; i < cycleTicks && truck.Vehicle!.TransportState != VehicleTransportState.Hauling; i++) world.Update(1d / 30);
        Assert.Equal(VehicleTransportState.Hauling, truck.Vehicle!.TransportState);
        Assert.Equal(22, truck.Vehicle!.CargoAmount, 3);
    }

    [Fact]
    public void ReloadMidSecondPartialLoadPreservesThePlanAndBalance()
    {
        using var world = Build(true);
        world.QueueStackSite(147, false);
        world.QueuePlaceSawmill(195);
        SetTruckAccess(world, "ha(machine.cargo > 10; 0; 1)");
        var l = world.Logistics;
        var truck = l.Trucks.Single();
        l.StackAt(147).Add(22, 100);
        world.QueueSendVehicle(truck.Id, 147, 195, true);
        world.QueueRepeatHaul(truck.Id, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 1200 && !(truck.DeliveredOnOrder > 9.99 &&
            truck.Vehicle is { TransportState: VehicleTransportState.Loading, CargoAmount: > 1 }); i++) world.Update(1d / 30);
        Assert.Equal(10, truck.PlannedLoad);
        using var copy = Reload(world);
        var other = copy.Logistics.Trucks.Single();
        Assert.Equal(truck.PlannedLoad, other.PlannedLoad);
        Assert.Equal(truck.DeliveredOnOrder, other.DeliveredOnOrder);
        for (int i = 0; i < 1200 && truck.DeliveredOnOrder < 21.999; i++) {
            world.Update(1d / 30);
            copy.Update(1d / 30);
            Assert.Equal(truck.Vehicle.Route, other.Vehicle.Route);
            Assert.Equal(truck.Vehicle.RoutePosition, other.Vehicle.RoutePosition, 7);
            Assert.Equal(truck.Vehicle.CargoAmount, other.Vehicle.CargoAmount);
            Assert.InRange(Math.Abs(22 - l.StackAt(147).Volume - truck.Vehicle.CargoAmount - truck.DeliveredOnOrder), 0, .01);
        }
        Assert.Equal(22, other.DeliveredOnOrder, 3);
        Assert.Equal(world.Balance, copy.Balance, 5);
    }

    private static SimulationWorld Reload(SimulationWorld world)
    {
        using var saved = new MemoryStream();
        world.Save(saved);
        saved.Position = 0;
        var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(saved);
        return restored;
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConversionRetainsLiveTreesAndRemembersTheEditedReturnInterval(bool editor)
    {
        using var world = Build(editor);
        world.QueueCompartment([136, 152, 153, 137]);
        world.Map.BuildRoadTilePath(135, 151, RoadPaving.Dirt);   // work needs a road beside the compartment
        world.ExecutePendingCommands();
        world.Forest.IndividualTrees.Create(136, new ForestStand(ForestSpecies.Oak, 75, .7f, 1),
            world.Forest.ForestYear, 42, authoredCount: 24);
        var project = world.RuleProjectDocument;
        project.Behaviors.Graphs.Single(g => g.Hook == "forest.selectionInterval").Nodes.Single().Value = 12;
        world.QueueRuleProject(project);
        world.QueueCompartmentOrder(136, CompartmentWork.PlanConversion, 25);
        world.ExecutePendingCommands();
        Assert.True(world.Forest.IndividualTrees.TryGet(136, out var patch));
        var stems = patch.Trees.Take(patch.Count).ToArray();
        var conversion = world.Logistics.PreviewThinning(136, 25);
        Assert.NotEmpty(conversion.Marks);
        world.QueueCompartmentOrder(136, CompartmentWork.PlanContinuousCover, 25);
        world.ExecutePendingCommands();
        var selection = world.Logistics.PreviewThinning(136, 25);
        Assert.False(conversion.Marks.SetEquals(selection.Marks));
        Assert.Equal(stems, patch.Trees.Take(patch.Count));
        world.QueueCompartmentOrder(136, CompartmentWork.PlanConversion, 25);
        world.QueueCompartmentOrder(136, CompartmentWork.ApplyTreatment);
        world.ExecutePendingCommands();
        using var restored = Reload(world);
        Assert.True(restored.Logistics.TreatmentAt(136).Conversion);
        Assert.True(conversion.Marks.SetEquals(Assert.Single(restored.Logistics.Sites).MarkedTrees));
        Assert.Equal(12, restored.Logistics.NextSelection(restored.Logistics.CompartmentAt(136)) - world.Forest.ForestYear, 5);
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PurchasedTruckReturnsFromRealHaulForBookedWorkshopAcrossSave(bool editor)
    {
        using var world = Build(editor);
        world.QueueStackSite(147, false);
        world.QueuePlaceSawmill(195);
        var project = world.RuleProjectDocument;
        project.Behaviors.Graphs.Single(g => g.Hook == "fleet.truckPrice").Nodes.Single().Value = 325;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        world.QueueTuning(new Dictionary<string, double> { ["CreditLimit"] = 350 });
        world.ExecutePendingCommands();
        double before = world.Expenses;
        world.QueuePurchase(67, FleetVehicleType.Truck);
        world.QueuePurchase(67, FleetVehicleType.Truck);
        world.ExecutePendingCommands();
        Assert.Equal(before + 325, world.Expenses);
        Assert.Equal(2, world.Logistics.Trucks.Count);
        var truck = world.Logistics.Trucks.Last();
        world.Logistics.StackAt(147).Add(2, 100);
        world.QueueLandingCapacity(147, 2);
        world.QueueSendVehicle(truck.Id, 147, 195, true);
        world.QueueRepeatHaul(truck.Id, true);
        world.ExecutePendingCommands();
        Assert.True(truck.RepeatHaul, world.Logistics.Status);
        for (int i = 0; i < 30000 && world.Logistics.MillAt(195).Received < 1.999; i++) world.Update(1d / 30);
        Assert.Equal(2, world.Logistics.MillAt(195).Received, 3);
        truck.Upkeep.Wear = .5f;
        world.QueueFleetService(truck.Id, true);
        world.ExecutePendingCommands();
        Assert.True(truck.Upkeep.ServiceBooked);
        using var restored = Reload(world);
        truck = restored.Logistics.Trucks.Single(t => t.Id == truck.Id);
        Assert.True(truck.Upkeep.ServiceBooked);
        Assert.Equal(2, restored.Logistics.StackAt(147).Capacity);
        Assert.Equal(before + 325, restored.Expenses);
        for (int i = 0; i < 30000 && truck.Upkeep.ServiceBooked; i++) {
            restored.Update(1d / 30);
            world.Update(1d / 30);
        }
        Assert.Equal(world.Logistics.RunningCosts, restored.Logistics.RunningCosts, 6);
        Assert.Equal(world.Balance, restored.Balance, 6);
        Assert.False(truck.Upkeep.ServiceBooked);
        Assert.Equal(0, truck.Upkeep.Wear);
        Assert.Equal(TruckPhase.Parked, truck.Phase);
        Assert.Equal(2, restored.Logistics.MillAt(195).Received, 3);
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedLandingOnlyLoadsTheOwnedMillsAssortmentAndSellsTheProductOnce(bool editor)
    {
        using var world = Build(editor);
        var project = world.RuleProjectDocument;
        foreach (var (hook, value) in new[] { ("industry.buildPrice", 100), ("industry.buildMaterials", 0), ("industry.buildSeconds", 0) })
            project.Behaviors.Graphs.Single(g => g.Hook == hook).Nodes.Single().Value = value;
        world.QueueRuleProject(project);
        world.QueuePlantInvestment(195, ForestIndustry.Sawmill);
        world.QueueStackSite(147, false);
        world.ExecutePendingCommands();
        var stack = world.Logistics.StackAt(147);
        stack.Add(21, 880, new(new(16, 800), new(3, 60), new(2, 20)));
        world.QueueSendVehicle(world.Logistics.Trucks.Single().Id, 147, 195, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 20000 && world.Logistics.Trucks[0].Vehicle?.CargoAmount is not > 1; i++) world.Update(1d / 30);
        Assert.True(world.Logistics.Trucks[0].Grades.Sawlog.Volume > 0);
        using var restored = Reload(world);
        var mill = restored.Logistics.MillAt(195);
        stack = restored.Logistics.StackAt(147);
        for (int i = 0; i < 30000 && mill.Received < 15.999; i++) restored.Update(1d / 30);
        Assert.Equal(16, mill.Received, 3);
        Assert.Equal(0, restored.Income);
        Assert.Equal(5, stack.Volume, 3);
        Assert.Equal(80, stack.Value, 3);
        Assert.Equal(3, stack.Grades.Pulp.Volume);
        Assert.Equal(2, stack.Grades.Fuel.Volume);
        if (mill.Accepts(IndustrySupply.Labour)) restored.QueueIndustrySupply(195, IndustrySupply.Labour);
        restored.ExecutePendingCommands();
        for (int i = 0; i < 30000 && mill.Output < restored.Logistics.ContractSize; i++) restored.Update(1d / 30);
        restored.QueueIndustrySupply(195, IndustrySupply.Export);
        restored.ExecutePendingCommands();
        Assert.True(restored.Logistics.InTransit(195, IndustrySupply.Export) > 0, restored.Logistics.Status);
        Assert.Equal(0, restored.Income);
        for (int i = 0; i < 30000 && mill.Shipped == 0; i++) restored.Update(1d / 30);
        Assert.Equal(restored.Logistics.ContractSize, mill.Shipped);
        Assert.True(mill.Accounts.Sales > 0);
        Assert.Equal(mill.Accounts.Sales, restored.Income);
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoParcelsShareAFiniteLandingWithAStoppedTruckAndResumeAfterReload(bool editor)
    {
        using var world = Build(editor);
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [136] = ForestSpecies.Oak, [119] = ForestSpecies.Oak });
        world.QueueSkidTrailPath(130, 135, false);
        world.QueueStackSite(151, false);
        world.QueueStackSite(147, false);
        world.QueueLandingCapacity(147, 1);
        world.QueuePlaceSawmill(195);
        world.QueueCompartment([136, 152, 153, 137]);
        world.QueueCompartment([103, 119, 120, 104]);
        world.QueueCompartmentOrder(136, CompartmentWork.Harvest);
        world.QueueCompartmentOrder(119, CompartmentWork.Harvest);
        world.ExecutePendingCommands();
        Assert.Equal(2, world.Logistics.Sites.Count);
        double marked = world.Logistics.Sites.Sum(s => s.InitialVolume);
        var processor = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var forwarder = world.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        world.QueueSendVehicle(processor.Id, 151, -1, false);
        world.QueueSendVehicle(forwarder.Id, 151, 147, false);
        world.ExecutePendingCommands();
        static void Step(SimulationWorld live)
        {
            live.Logistics.Update(1d / 30);
            live.VehicleState.Update(1d / 30);
            SimulationWork.Complete(live.TrafficWork());
            Assert.InRange(live.Logistics.StackAt(147).Volume, 0, 1.00001f);
        }
        for (int i = 0; i < 30000 && world.Logistics.StackAt(147).FreeSpace > 0; i++) Step(world);
        Assert.Equal(1, world.Logistics.StackAt(147).Volume, 4);
        var truck = world.Logistics.Trucks.Single();
        world.QueueSendVehicle(truck.Id, 147, 195, true);
        world.QueueRepeatHaul(truck.Id, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 30000 && truck.Vehicle?.CargoAmount is not > .1f; i++) Step(world);
        Assert.True(truck.Vehicle?.CargoAmount > 0);
        truck.Upkeep.Broken = true;
        truck.Upkeep.RepairLeft = 5;
        world.QueueRoadPath(162, 162, true);
        world.ExecutePendingCommands();
        Step(world);
        using var restored = Reload(world);
        Assert.True(restored.Logistics.Trucks.Single().RepeatHaul);
        restored.QueueRoadPath(162, 162, false);
        restored.ExecutePendingCommands();
        var mill = restored.Logistics.MillAt(195);
        for (int i = 0; i < 240000 && marked - mill.Received > .001; i++) Step(restored);
        var endTruck = restored.Logistics.Trucks.Single();
        Assert.True(Math.Abs(marked - mill.Received) < .001, $"marked {marked}, received {mill.Received}, stacks {string.Join(",", restored.Logistics.Stacks.Select(s => s.Volume))}, machines {string.Join(",", restored.Logistics.Machines.Select(m => $"{m.Tile}/{m.State}/{m.Cargo}"))}, truck {endTruck.Phase}/{endTruck.Vehicle?.TransportState}/{endTruck.Vehicle?.CargoAmount}/{endTruck.Vehicle?.RouteBlocked}, road {restored.Map.IsRoadTile(162)}, remaining {restored.Logistics.Sites.Sum(s => restored.Logistics.Volume(s))}, {restored.Logistics.Status}");
        Assert.Equal(mill.Received * ForestryLogistics.TimberPrice(ForestSpecies.Oak) * restored.Tuning[Tune.TimberPriceFactor], restored.Income, tolerance: .001);
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(ForestIndustry.Sawmill, false)]
    [InlineData(ForestIndustry.Sawmill, true)]
    [InlineData(ForestIndustry.PaperMill, false)]
    [InlineData(ForestIndustry.PaperMill, true)]
    [InlineData(ForestIndustry.PowerPlant, false)]
    [InlineData(ForestIndustry.PowerPlant, true)]
    public void PaidConstructionWaitsForMaterialTruckAcrossSaveAndRenovates(ForestIndustry kind, bool editor)
    {
        using var world = Build(editor);
        var project = world.RuleProjectDocument;
        foreach (var (hook, value) in new[] { ("industry.buildPrice", 350), ("industry.buildMaterials", 4), ("industry.buildSeconds", 3) })
            project.Behaviors.Graphs.Single(g => g.Hook == hook).Nodes.Single().Value = value;
        world.QueueRuleProject(project);
        world.QueuePlantInvestment(195, kind);
        world.ExecutePendingCommands();
        Assert.True(world.Logistics.Mills.Count == 1, world.Logistics.Status);
        var works = Assert.Single(world.Logistics.Mills).Works;
        Assert.False(works.Operational);
        Assert.Equal(world.Logistics.PlantPrice(kind), world.Expenses);
        world.QueueIndustrySupply(195, IndustrySupply.ConstructionMaterials);
        world.QueueIndustrySupply(195, IndustrySupply.ConstructionMaterials);
        world.ExecutePendingCommands();
        Assert.Equal(4, world.Logistics.InTransit(195, IndustrySupply.ConstructionMaterials));
        double expense = world.Expenses;
        using var restored = Reload(world);
        works = restored.Logistics.MillAt(195).Works;
        Assert.Equal(4, works.MaterialNeeded);
        for (int i = 0; i < 30000 && !works.Operational; i++) restored.Update(1d / 30);
        Assert.True(works.Operational, restored.Logistics.Status);
        Assert.Equal(expense, restored.Expenses);
        Assert.True(restored.Logistics.MillAt(195).Accounts.Freight > 0);
        works.Condition = .5;
        restored.QueuePlantRenovation(195);
        restored.QueuePlantRenovation(195);
        restored.ExecutePendingCommands();
        Assert.Equal(expense + restored.Logistics.Gameplay.Evaluate("industry.renovationCost") * .5, restored.Expenses, 5);
        Assert.False(works.Operational);
        for (int i = 0; i < 1000 && !works.Operational; i++) restored.Update(1d / 30);
        Assert.Equal(1, works.Condition);
    }
}
