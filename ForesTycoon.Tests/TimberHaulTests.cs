namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public sealed class TimberHaulTests
{
    private static GameWorld Estate() => WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, OakHaulScenario.ScenePath), enableRendering:false);

    [Fact]
    public void RefusedRoadCannotMeasureAnUnrelatedEdit()
    {
        using var world = RoadTrafficTrack.Create();
        var l = world.Logistics;
        var view = l.Traffic;
        view.Select(l, l.Trucks[0]);
        ulong revision = world.Map.NavigationVersion;
        for (int i = 0; i < HaulTraffic.Window; i++) view.Sample(l, revision);
        int mill = l.Mills[0].TileId;
        world.QueueRoadPath(mill, mill, false, RoadPaving.Macadam, measureTraffic: true);
        world.ExecutePendingCommands();
        Assert.Equal(revision, world.Map.NavigationVersion);
        view.Sample(l, revision);
        world.QueueRoadPath(5, 11, false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        Assert.NotEqual(revision, world.Map.NavigationVersion);
        view.Sample(l, world.Map.NavigationVersion);
        Assert.Null(view.Before);
    }

    [Fact]
    public void HaulComparisonUsesEqualWindowsAndInvalidatesOnRecall()
    {
        using var world = RoadTrafficTrack.Create();
        var l = world.Logistics;
        var truck = l.Trucks[0];
        var view = l.Traffic;
        view.Select(l, truck);
        Assert.False(view.Network);
        Assert.True(view.Includes(truck));
        Assert.False(view.Includes(l.Trucks[1]));
        for (int i = 0; i < 1800; i++) {
            truck.DeliveredOnOrder += .25;
            view.Sample(l, world.Map.NavigationVersion);
        }
        Assert.Equal(1800, view.Samples);
        world.QueueRoadPath(5, 11, false, RoadPaving.Macadam, measureTraffic: true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 1800; i++) {
            truck.DeliveredOnOrder += .5;
            view.Sample(l, world.Map.NavigationVersion);
        }
        Assert.Equal(450, view.Before?.Volume);
        Assert.Equal(900, view.After?.Volume);
        truck.Phase = TruckPhase.Parked;
        truck.DeliveredOnOrder = 0;
        view.Sample(l, world.Map.NavigationVersion);
        Assert.Null(view.After);
        Assert.Equal(0, view.Samples);
    }

    [Fact]
    public void TruckOnlyEstateCanReturnToTheRouteOverview()
    {
        using var world = Estate();
        var l = world.Logistics;
        l.Machines.Clear();
        var draft = new TimberHaulDraft();
        draft.Begin(l);
        Assert.Equal(HaulStop.Compartment, draft.Next);
        Assert.Equal((1, 4), draft.Step);
        Assert.False(draft.Order.Direct);
        draft.BeginDirect(l);
        Assert.Equal(HaulStop.Stack, draft.Next);
        Assert.Equal((1, 3), draft.Step);
        Assert.Null(draft.Pick(l, 147));
        Assert.Equal((2, 3), draft.Step);
        draft.Begin(l);
        Assert.Equal(HaulStop.Compartment, draft.Next);
        Assert.Equal(0, draft.Order.StackId);
        Assert.Equal((1, 4), draft.Step);
    }

    [Fact]
    public void DirectDraftPicksStacksAndRetainsOnlyOtherVehicles()
    {
        using var world = Estate();
        var l = world.Logistics;
        l.AddFleetVehicle(l.Depots.Single(), FleetVehicleType.Truck);
        var draft = new TimberHaulDraft();
        draft.BeginDirect(l);
        Assert.Equal(HaulStop.Stack, draft.Next);
        Assert.Null(draft.Pick(l,147));
        Assert.NotNull(draft.Pick(l,147));
        Assert.Null(draft.Pick(l,151));
        Assert.True(draft.Order.Direct);
        Assert.Equal(HaulStop.Review, draft.Next);
        Assert.Equal((3, 3), draft.Step);
        Assert.True(draft.Order.Repeat);
        draft.ToggleExtra(draft.Order.CarrierId);
        Assert.Null(draft.Order.AdditionalTrucks);
        draft.Back();
        Assert.Equal(HaulStop.Mill, draft.Next);
        Assert.Equal((2, 3), draft.Step);
    }

    [Fact]
    public void DirectHaulDoesNotRequireHarvestAndSurvivesFirstTruckRecall()
    {
        using var world = Estate();
        var l = world.Logistics;
        var a = l.StackAt(147);
        a.Add(22, 100);
        var first = l.Trucks.Single();
        l.AddFleetVehicle(first.Home, FleetVehicleType.Truck);
        var second = l.Trucks.Last();
        var order = new TimberHaulOrder(0, a.Id, l.Mills.Single().TileId, -1, FleetVehicleType.Truck, first.Id);
        world.QueueTimberHaul(order);
        world.ExecutePendingCommands();
        Assert.True(l.LastTimberHaul.Accepted, l.Status);
        Assert.All(l.Machines, m => Assert.Null(m.Haul));
        Assert.True(l.AssignTruck(second, a, order.MillTile));
        l.SendHome(first);
        Assert.Same(second, l.TruckForHaul(order));
        Assert.True(l.HaulInService(order));
        l.SendHome(second);
        Assert.Null(l.TruckForHaul(order));
        Assert.False(l.HaulInService(order));
    }

    [Fact]
    public void AnotherTruckCanKeepTheSameHaulInService()
    {
        using var world = Estate();
        var l = world.Logistics;
        var first = Assert.Single(l.Trucks);
        var a = l.StackAt(147);
        l.AddFleetVehicle(first.Home, FleetVehicleType.Truck);
        var order = new TimberHaulOrder(1, a.Id, l.Mills.Single().TileId, 1, FleetVehicleType.Truck, first.Id);
        Assert.True(l.AssignTruck(l.Trucks.Last(), a, order.MillTile));
        l.Trucks.Last().RepeatHaul = true;
        l.SendHome(first);
        for (int i = 0; i < 1800 && first.Phase != TruckPhase.Parked; i++) {
            l.Update(.1); l.Vehicles.Update(1d / 30);
        }
        Assert.Equal(TruckPhase.Parked, first.Phase);
        Assert.True(l.HaulInService(order));
    }

    [Fact]
    public void DirectFleetOrderLeavesBusyTruckAndItsRepeatModeAlone()
    {
        using var world = Estate();
        var l = world.Logistics;
        var busy = Assert.Single(l.Trucks);
        l.AddFleetVehicle(busy.Home, FleetVehicleType.Truck);
        l.AddFleetVehicle(busy.Home, FleetVehicleType.Truck);
        var saved = (busy.Source, busy.Destination, busy.RepeatHaul);
        var a = l.StackAt(147);
        var b = l.StackAt(151);
        var order = new TimberHaulOrder(0, a.Id, b.Tile, -1, FleetVehicleType.Truck, l.Trucks[1].Id) {
            AdditionalTrucks = [busy.Id, l.Trucks[2].Id], Repeat = true
        };
        world.QueueTimberHaul(order);
        world.ExecutePendingCommands();
        Assert.True(l.LastTimberHaul.Accepted, l.Status);
        Assert.Equal(saved, (busy.Source, busy.Destination, busy.RepeatHaul));
        Assert.All(l.Trucks.Skip(1), t => { Assert.Same(b, t.Target); Assert.True(t.RepeatHaul); });
        Assert.Contains($"#{busy.Id}", l.LastTimberHaul.Message);
        Assert.Contains("más fuvaron", l.LastTimberHaul.Message);
    }

    [Fact]
    public void TerrainStopsAcceptTheWholeMillFootprintAndCanBeCorrectedBeforeDispatch()
    {
        using var world = Estate();
        var logistics = world.Logistics;
        var draft = new TimberHaulDraft();
        draft.Begin(logistics);
        Assert.NotNull(draft.Pick(logistics, 0));
        Assert.Equal(HaulStop.Compartment, draft.Next);
        Assert.Null(draft.Pick(logistics, 136));
        Assert.NotNull(draft.Pick(logistics, 137));
        Assert.Null(draft.Pick(logistics, 151));
        var mill = Assert.Single(logistics.Mills);
        Assert.NotNull(draft.Pick(logistics, 147));
        mill.Works = new IndustrialWorks { MaterialNeeded = 1 };
        Assert.NotNull(draft.Pick(logistics, mill.Footprint[^1]));
        mill.Works = null;
        Assert.Null(draft.Pick(logistics, mill.Footprint[^1]));
        Assert.Equal(mill.TileId, draft.Order.MillTile);
        Assert.Equal(HaulStop.Review, draft.Next);
        draft.Back(); draft.Back();
        Assert.Equal(HaulStop.Stack, draft.Next);
        Assert.Null(draft.Pick(logistics, 147));
        Assert.Equal(logistics.StackAt(147).Id, draft.Order.StackId);
        Assert.Null(draft.Pick(logistics, mill.TileId));
        Assert.Equal(FleetVehicleType.Truck,draft.Order.Carrier);
        draft.Back();
        draft.SelectCarrier(FleetVehicleType.Forwarder,logistics.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder).Id);
        Assert.Null(draft.Pick(logistics, mill.TileId));
        Assert.Equal(FleetVehicleType.Forwarder,draft.Order.Carrier);
        Assert.All(logistics.Machines, machine => Assert.Equal(0, machine.SourceCompartment));
    }

    [Trait("Category", "Slow")]
    [Theory]
    [InlineData(true, 147)]
    [InlineData(false, 151)]
    public void BothLegsTakeTimberFromOnlyTheSelectedParcelAndTheMillReceivesIt(bool byTruck, int landing)
    {
        using var world = Estate();
        // A second designated stand sits right beside the depot road, closer to the processor.
        const int otherTile = 99;
        world.Forest.IndividualTrees.Create(otherTile, new ForestStand(ForestSpecies.Oak,75,.7f,1),
            world.Forest.ForestYear,42,authoredCount:12);
        world.QueueHarvestForest(otherTile);
        world.ExecutePendingCommands();
        var l = world.Logistics;
        Assert.NotNull(l.SiteAt(otherTile));
        Assert.Null(l.CompartmentAt(otherTile));
        var parcel = Assert.Single(l.Compartments);
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var forwarder = l.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var truck = Assert.Single(l.Trucks);
        var mill = Assert.Single(l.Mills);
        var stack = l.StackAt(landing);
        var order = new TimberHaulOrder(parcel.Number, stack.Id, mill.TileId, processor.Id,
            byTruck ? FleetVehicleType.Truck : FleetVehicleType.Forwarder, byTruck ? truck.Id : forwarder.Id);
        var preview = new WorkResult<TimberHaulPreview>();
        SimulationWork.Complete(l.PreviewExtractionWork(order,preview));
        Assert.Null(preview.Value.Problem);
        Assert.Contains(preview.Value.Extraction[0], parcel.Tiles);
        Assert.Equal(landing, preview.Value.Extraction[^1]);
        SimulationWork.Complete(l.PreviewDeliveryWork(order,preview));
        Assert.Null(preview.Value.Problem);
        int[] route = preview.Value.Delivery;
        Assert.Contains(route[0],world.Map.FindNetworkDocks([landing]));
        Assert.Contains(route[^1],world.Map.FindNetworkDocks(mill.Footprint));
        Assert.All(route.Zip(route.Skip(1)), pair => Assert.True(world.Map.AreNetworkNeighbours(pair.First,pair.Second)));

        world.QueueTimberHaul(order);
        Reload(world); // the pending command must still name both machines and all three stops
        world.ExecutePendingCommands();
        Assert.Equal(order,world.Logistics.LastTimberHaul.Order);
        Assert.True(world.Logistics.LastTimberHaul.Accepted, world.Logistics.Status);
        Reload(world); // the running processor must retain its scope too
        l = world.Logistics;
        processor = l.Machines.Single(m => m.Id == order.ProcessorId);
        Assert.Equal(parcel.Number,processor.SourceCompartment);
        Assert.Equal(order,processor.Haul);
        Assert.True(l.HaulInService(processor.Haul));
        Assert.Equal(order.StackId,processor.Target.Id);
        stack = l.StackAt(landing); mill = l.MillAt(order.MillTile);
        if (byTruck) {
            truck = Assert.Single(l.Trucks);
            Assert.Same(stack,truck.Source); Assert.Equal(mill.TileId,truck.Destination);
        } else {
            forwarder = l.Machines.Single(m => m.Id == order.CarrierId);
            Assert.Same(stack,forwarder.Source); Assert.Equal(mill.TileId,forwarder.Destination);
        }
        bool usedLanding = false, transported = false;
        for (int tick = 0; tick < 18000 && mill.Received == 0; tick++) {
            world.Update(1d / 30);
            usedLanding |= stack.Volume > 0;
            transported |= byTruck ? (truck.Vehicle?.CargoAmount ?? 0) > 0 : forwarder.Cargo > 0;
        }
        Assert.True(usedLanding && transported && mill.Received > 0,
            $"Landing used={usedLanding}, transported={transported}, received={mill.Received}, status={l.Status}");
        Assert.Equal(0,l.SiteAt(otherTile).ExtractedVolume);
        Assert.Contains(l.Sites,s => s.CompartmentNumber == parcel.Number && s.ExtractedVolume > 0);
    }

    [Fact]
    public void ChangedDestinationRejectsTheEntirePreviouslyValidOrder()
    {
        using var world = Estate();
        var l = world.Logistics;
        var p = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var f = l.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var stack = l.StackAt(147); var mill = Assert.Single(l.Mills);
        var order = new TimberHaulOrder(1,stack.Id,mill.TileId,p.Id,FleetVehicleType.Forwarder,f.Id);
        var result = new WorkResult<TimberHaulPreview>();
        SimulationWork.Complete(l.PreviewDeliveryWork(order,result));
        Assert.Null(result.Value.Problem);
        var previous = (p.Target, p.SourceCompartment, f.Source, f.Destination);
        world.QueueTimberHaul(order);
        mill.Works = new IndustrialWorks { WorkRemaining = 20 };
        world.ExecutePendingCommands();
        Assert.False(l.LastTimberHaul.Accepted);
        Assert.Equal(ForestryLogistics.WoodRejected, l.LastTimberHaul.Message);
        Assert.Equal(previous,(p.Target,p.SourceCompartment,f.Source,f.Destination));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BrokenRoadLeavesTheExtractionPreviewAndRejectsDispatch(bool truck)
    {
        using var world = Estate();
        var l = world.Logistics;
        var machine = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var carrierId = truck ? Assert.Single(l.Trucks).Id : l.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder).Id;
        var order = new TimberHaulOrder(1,l.StackAt(147).Id,195,machine.Id,
            truck ? FleetVehicleType.Truck : FleetVehicleType.Forwarder,carrierId);
        var leg = new WorkResult<TimberHaulPreview>();
        SimulationWork.Complete(l.PreviewDeliveryWork(order,leg));
        Assert.NotNull(leg.Value.Delivery);
        world.Map.RemoveRoadTilePath(162,194);
        Assert.False(world.Map.IsNetworkTile(178));
        SimulationWork.Complete(l.PreviewExtractionWork(order,leg));
        Assert.NotNull(leg.Value.Extraction);
        SimulationWork.Complete(l.PreviewDeliveryWork(order,leg));
        Assert.Null(leg.Value.Delivery);
        Assert.NotNull(leg.Value.Problem);
        world.QueueTimberHaul(order);
        world.ExecutePendingCommands();
        Assert.False(l.LastTimberHaul.Accepted);
        Assert.Null(machine.Haul);
        Assert.Equal(151,machine.Target.Tile);
    }

    private static void Reload(GameWorld world)
    {
        using var stream = new MemoryStream();
        world.Save(stream);
        stream.Position = 0;
        world.Load(stream);
    }
}
