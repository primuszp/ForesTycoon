namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public class ForestRailTests
{
    private const int Landing = 99, Mill = 195;

    private static GameWorld Estate()
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        Assert.True(world.Logistics.PlaceDepot(67));
        Assert.True(world.Logistics.PlaceMill(Mill), world.Logistics.Status);
        Assert.True(world.Logistics.PlaceStack(Landing));
        return world;
    }

    [Fact]
    public void ApprovedLineReservesItsTrackAndRejectsDuplicateSpending()
    {
        using var world = Estate();
        var l = world.Logistics;
        var plan = l.PlanRailway(Landing, Mill);
        Assert.Null(plan.Problem);
        Assert.True(plan.Tiles.Length >= 2 && plan.Cost > 0);
        Assert.Empty(l.Railways);
        double before = world.Expenses;
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        var line = Assert.Single(l.Railways);
        Assert.Equal(plan.Tiles, line.Tiles);
        Assert.False(line.Running);
        Assert.All(line.Tiles, tile => Assert.True(world.Map.HasGroundReservation(tile)));
        Assert.False(l.RemoveStack(Landing));
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        Assert.Single(l.Railways);
        Assert.Equal(before + plan.Cost, world.Expenses, 5);
    }

    [Fact]
    public void ConstructionNeverSubstitutesANewRouteAfterConfirmation()
    {
        using var world = Estate();
        var plan = world.Logistics.PlanRailway(Landing, Mill);
        Assert.Null(plan.Problem);
        int tile = plan.Tiles[1];
        world.Forest.PaintInitialForest(new Dictionary<int, ForestSpecies> { [tile] = ForestSpecies.Oak });
        var changed = world.Logistics.PlanRailway(Landing, Mill);
        Assert.Null(changed.Problem);
        Assert.DoesNotContain(tile, changed.Tiles);
        double before = world.Expenses;
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.Railways);
        Assert.Equal(before, world.Expenses);
    }

    [Fact]
    public void RailDraftRetainsTheLineAndAsksOnlyForTheSourceBeforeReview()
    {
        using var world = WorldLoader.CreateStart(
            Path.Combine(AppContext.BaseDirectory, "Content/Scenes/erdoev.project.json"), enableRendering: false);
        var l = world.Logistics;
        var line = Assert.Single(l.Railways);
        var draft = new TimberHaulDraft();
        draft.Begin(l, line);
        Assert.Equal(HaulStop.Compartment, draft.Next);
        Assert.NotNull(draft.Pick(l, 136));
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        Assert.Null(draft.Pick(l, 136));
        Assert.Equal(HaulStop.Review, draft.Next);
        Assert.Equal(l.StackAt(line.From).Id, draft.Order.StackId);
        Assert.Equal(draft.Order.StackId, draft.Order.CarrierId);
        Assert.Equal(line.To, draft.Order.MillTile);
        Assert.Equal(FleetVehicleType.Train, draft.Order.Carrier);
        draft.Back();
        Assert.Equal(HaulStop.Compartment, draft.Next);
        Assert.Null(draft.Pick(l, 136));
        Assert.False(line.Running);
        Assert.Equal(0, l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester).SourceCompartment);
        world.QueueTimberHaul(draft.Order);
        world.ExecutePendingCommands();
        Assert.True(l.LastTimberHaul.Accepted, l.Status);
        Assert.True(line.Running);
        draft.Begin(l);
        Assert.Null(draft.Pick(l, 136));
        Assert.Null(draft.Pick(l, line.From));
        Assert.Equal(FleetVehicleType.Train, draft.ToMill(l, l.MillAt(line.To)).Carrier);
        Assert.Null(draft.Pick(l, line.To));
        draft.Back();
        Assert.True(l.PlaceMill(176), l.Status);
        Assert.Equal(FleetVehicleType.Truck, draft.ToMill(l, l.MillAt(176)).Carrier);
        draft.SelectCarrier(FleetVehicleType.Truck, l.Trucks.Single().Id);
        Assert.Null(draft.Pick(l, line.To));
        Assert.Equal(FleetVehicleType.Truck, draft.Order.Carrier);
    }

    [Fact]
    public void ShippedForestYearLetsThePlayerChooseTheTrainForRealThinning()
    {
        using var world = WorldLoader.CreateStart(
            Path.Combine(AppContext.BaseDirectory, "Content/Scenes/erdoev.project.json"), enableRendering: false);
        var l = world.Logistics;
        var line = Assert.Single(l.Railways);
        Assert.False(line.Running);
        Assert.True(line.Tiles.Length >= 3);
        Assert.Empty(world.SceneProblems);
        world.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        world.ExecutePendingCommands();
        var site = Assert.Single(l.Sites);
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var stack = l.StackAt(line.From);
        var order = new TimberHaulOrder(1, stack.Id, line.To, processor.Id, FleetVehicleType.Train, stack.Id);
        world.QueueTimberHaul(order);
        world.ExecutePendingCommands();
        Assert.True(l.LastTimberHaul.Accepted, l.Status);
        Assert.True(l.HaulInService(order));
        for (int tick = 0; tick < 3600 && line.Delivered == 0; tick++) world.Update(1d / 30);
        Assert.True(line.Delivered > 0 && line.Delivered <= site.ExtractedVolume + .01, l.Status);
        Assert.Equal(line.Delivered, world.DeliveredTimber, 4);
        Assert.Equal(TruckPhase.Parked, l.Trucks.Single().Phase);
    }

    [Fact]
    public void IndependentLinesSurviveQueuedSaveAndUseTheSharedVehicleClockOnce()
    {
        using var world = Estate();
        const int north = 49, sawmill = 176;
        var l = world.Logistics;
        Assert.True(l.PlaceStack(north), l.Status);
        Assert.True(l.PlaceMill(sawmill), l.Status);
        foreach (var (from, to) in new[] { (Landing, Mill), (north, sawmill) }) {
            var plan = l.PlanRailway(from, to);
            Assert.Null(plan.Problem);
            l.StackAt(from).Add(6, 90);
            world.QueueRailBuild(plan);
            world.QueueRailService(from, true);
        }
        using var data = new MemoryStream();
        world.Save(data);
        data.Position = 0;
        world.Load(data);
        world.ExecutePendingCommands();
        l = world.Logistics;
        Assert.Equal(2, l.Railways.Count);
        var first = l.Railways.Single(r => r.From == Landing);
        var other = l.Railways.Single(r => r.From == north);
        Assert.Empty(first.Tiles.Intersect(other.Tiles));
        for (int i = 0; i < 60 && first.Position == 0; i++) world.Update(1d / 30);
        Assert.Equal(.65 * world.Tuning[Tune.VehicleTimeScale] / 30, first.Position, 6);
        Assert.Equal(first.Position, other.Position);
        world.QueueRailService(north, false);
        world.ExecutePendingCommands();
        for (int i = 0; i < 300; i++) world.Update(1d / 30);
        Assert.Equal(6, first.Delivered);
        Assert.Equal(6, other.Cargo);
        Assert.Equal(6, world.DeliveredTimber, 4);
        world.QueueRailService(north, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 300; i++) world.Update(1d / 30);
        Assert.Equal(6, other.Delivered);
        Assert.Equal(12, world.DeliveredTimber, 4);
    }

    [Fact]
    public void ATrainSharesRealStockAndReloadsMidJourneyWithoutDuplicatePayment()
    {
        using var world = Estate();
        var l = world.Logistics;
        var stack = l.StackAt(Landing);
        stack.Add(9, 180);
        world.QueueRailBuild(l.PlanRailway(Landing, Mill));
        world.ExecutePendingCommands();
        var line = Assert.Single(l.Railways);
        world.Update(1d / 30);
        Assert.Equal(9, stack.Volume);
        stack.Take(2);
        double income = world.Income;
        world.QueueRailService(Landing, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 900 && line.Position == 0; i++) world.Update(1d / 30);
        Assert.True(line.Position > 0 && line.Cargo > 0);
        Assert.Equal(7, line.Cargo + stack.Volume, 4);
        Assert.Equal(7, l.PublishedRemaining, 4);
        Assert.Equal(income, world.Income);
        using var data = new MemoryStream();
        world.Save(data);
        data.Position = 0;
        world.Load(data);
        var saved = Assert.Single(world.Logistics.Railways);
        Assert.Equal(line.Position, saved.Position);
        Assert.Equal(line.Cargo, saved.Cargo);
        for (int i = 0; i < 2400; i++) world.Update(1d / 30);
        Assert.Equal(7, world.DeliveredTimber, 4);
        Assert.Equal(7, world.Logistics.MillAt(Mill).Received, 4);
        Assert.Equal(0, saved.Cargo);
        Assert.True(world.Income > income && world.Logistics.RunningCosts > 0);
        Assert.Equal(0, saved.Position);
    }
}
