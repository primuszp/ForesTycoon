using System;
using System.Linq;
using ForesTycoon.Engine;
using OpenTK.Mathematics;
using Xunit;

namespace ForesTycoon.Tests;

/// <summary>A hall has four places; more vehicles need a parking lot beside it or another hall.</summary>
public sealed class DepotCapacityTests
{
    private const int Hall = 67, Left = 35, Right = 115;

    // A flat estate with a road along the front of the hall and of both lots.
    private static SimulationWorld Build(bool lots = false)
    {
        var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(1 * 16 + 2, 10 * 16 + 2, RoadPaving.Macadam);
        world.QueuePlaceDepot(Hall);
        if (lots) { world.QueuePlaceParking(Left); world.QueuePlaceParking(Right); }
        world.ExecutePendingCommands();
        Assert.Equal(lots ? 3 : 1, world.Logistics.Depots.Count);
        return world;
    }

    private static void Buy(SimulationWorld world, FleetVehicleType type, int count = 1)
    {
        for (int i = 0; i < count; i++) world.QueuePurchase(Hall, type);
        world.ExecutePendingCommands();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFullHallSellsNothingUntilAParkingLotIsBuilt(bool fire)
    {
        using var world = Build();
        var l = world.Logistics;
        var hall = l.Depots.Single();
        Assert.Equal((3, 4), (l.Occupied(hall), l.Places(hall)));
        Buy(world, fire ? FleetVehicleType.FireTruck : FleetVehicleType.Truck);
        Assert.Equal(4, l.Occupied(hall));
        double spent = world.Expenses;
        Buy(world, FleetVehicleType.Skidder);
        Assert.Equal(spent, world.Expenses);
        Assert.Contains("Nincs szabad férőhely", l.Status);

        world.QueuePlaceParking(Left); world.ExecutePendingCommands();
        Assert.Equal(spent + world.Tuning[Tune.ParkingPrice], world.Expenses, 3);
        Assert.Equal(8, l.Places(hall));
        Buy(world, FleetVehicleType.Skidder);
        Assert.Equal(5, l.Occupied(hall));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 1)] // No road there: the bays would open away from the only way out.
    public void AHallKeepsItsFrontThroughASaveAndANewRoad(int chosen, int front)
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(1 * 16 + 2, 10 * 16 + 2, RoadPaving.Macadam);
        world.Map.BuildRoadTilePath(7 * 16 + 2, 7 * 16 + 5, RoadPaving.Macadam);
        Assert.Equal(2, world.NextFront(Hall, Depot.Side, 0));
        Assert.Equal(1, world.NextFront(Hall, Depot.Side, 2));
        world.QueuePlaceDepot(Hall, chosen); world.ExecutePendingCommands();
        var hall = world.Logistics.Depots.Single();
        Assert.Equal(front, hall.Front);
        var docks = hall.TruckDocks(world.Map);
        Assert.NotEmpty(docks);
        using var stream = new System.IO.MemoryStream();
        world.Save(stream); stream.Position = 0;
        using var loaded = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        loaded.Load(stream);
        var copy = loaded.Logistics.Depots.Single();
        Assert.Equal(front, copy.Front);
        Assert.Equal(docks, copy.TruckDocks(loaded.Map));
        loaded.Map.BuildRoadTilePath(1 * 16 + 6, 12 * 16 + 6, RoadPaving.Asphalt);
        Assert.Equal(hall.YardAngle(world.Map), copy.YardAngle(loaded.Map));
    }

    [Fact]
    public void AHallTakesTwoLotsAndTwelveVehiclesEachInItsOwnBay()
    {
        using var world = Build(lots: true);
        var l = world.Logistics;
        var hall = l.Depots[0];
        world.QueueTuning(new System.Collections.Generic.Dictionary<string, double> { ["CreditLimit"] = 1e6 }); world.ExecutePendingCommands();
        Buy(world, FleetVehicleType.Truck, 5); Buy(world, FleetVehicleType.Skidder, 6);
        Assert.Equal((12, 12), (l.Occupied(hall), l.Places(hall)));
        var places = l.Trucks.Select(t => (t.Home, Bay: l.ParkingBay(t))).Concat(l.Machines.Select(m => (m.Home, Bay: l.ParkingBay(m)))).ToArray();
        Assert.Equal(12, places.Distinct().Count());
        Assert.All(places, p => Assert.InRange(p.Bay, 0, Depot.Places - 1));
        Assert.Contains("Építs új telephelyet", l.FullSite(hall));
    }

    [Fact]
    public void ALotNeedsAHallAndARoadAndTheThirdIsRefused()
    {
        using var world = Build();
        var l = world.Logistics;
        Assert.False(l.PlaceDepot(9 * 16 + 3, lot: true));
        Assert.Contains("csarnok mellé", l.Status);
        Assert.False(l.PlaceDepot(Hall + 3, lot: true)); // Behind the hall, away from the road.
        Assert.Contains("út mellé", l.Status);
        Assert.True(l.PlaceDepot(Left, lot: true)); Assert.True(l.PlaceDepot(Right, lot: true));
        Assert.False(l.PlaceDepot(Hall + 3, lot: true));
        Assert.Contains("már 2 parkolója", l.Status);
    }

    [Fact]
    public void OnlyTheFirstHallIsFreeAndBringsVehicles()
    {
        using var world = Build();
        Assert.Equal(0, world.Expenses);
        world.QueuePlaceDepot(7 * 16 + 3 + 16); world.ExecutePendingCommands();
        Assert.Equal(2, world.Logistics.Depots.Count);
        Assert.Equal(world.Tuning[Tune.DepotPrice], world.Expenses, 3);
        Assert.Equal(3, world.Logistics.Machines.Count + world.Logistics.Trucks.Count);
    }

    [Fact]
    public void AnOccupiedLotStaysUntilItsVehiclesFitElsewhereAndTheHallGoesLast()
    {
        using var world = Build(lots: true);
        var l = world.Logistics;
        void Clear(int tile) { world.QueueBulldoze(tile, tile, BulldozeFilter.Depots); world.ExecutePendingCommands(); }
        Buy(world, FleetVehicleType.Truck, 6); // Nine vehicles: one stands on the second lot.
        Clear(Right);
        Assert.Equal(3, l.Depots.Count);
        Assert.Contains("máshol nem fér el", l.Status);
        Clear(Hall);
        Assert.Equal(3, l.Depots.Count);
        Assert.Contains("parkolóit", l.Status);
        l.Trucks.RemoveAt(1);
        Clear(Right);
        Assert.Equal(2, l.Depots.Count);
        Assert.Equal((8, 8), (l.Occupied(l.Depots[0]), l.Places(l.Depots[0])));
        Assert.All(l.Trucks, t => Assert.InRange(l.ParkingBay(t), 0, Depot.Places - 1));
    }

    [Fact]
    public void OneWorkshopServesTheHallAndItsLots()
    {
        using var world = Build(lots: true);
        var l = world.Logistics;
        Buy(world, FleetVehicleType.Truck, 2);
        var inLot = l.Trucks.Last();
        Assert.NotNull(inLot.Home.Hall);
        inLot.Upkeep.Wear = l.Trucks[0].Upkeep.Wear = .5f;
        world.QueueFleetService(l.Trucks[0].Id, true); world.QueueFleetService(inLot.Id, true);
        world.ExecutePendingCommands();
        Assert.True(l.Trucks[0].Upkeep.ServiceBooked);
        Assert.False(inLot.Upkeep.ServiceBooked);
    }

    [Fact]
    public void ATruckWorksFromAParkingLotAcrossASave()
    {
        var world = Build(lots: true);
        try {
            Buy(world, FleetVehicleType.Truck, 2);
            int id = world.Logistics.Trucks.Last().Id;
            world.QueueStackSite(9 * 16 + 3, false); world.QueuePlaceSawmill(6 * 16 + 0); world.ExecutePendingCommands();
            Assert.Single(world.Logistics.Mills);
            world.Logistics.StackAt(9 * 16 + 3).Add(3, 100);
            world.QueueSendVehicle(id, 9 * 16 + 3, 6 * 16, true); world.ExecutePendingCommands();
            for (int i = 0; i < 300; i++) world.Update(1d / 30);
            using var stream = new System.IO.MemoryStream();
            world.Save(stream); stream.Position = 0;
            var copy = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
            copy.Load(stream);
            world.Dispose(); world = copy;
            var truck = world.Logistics.Trucks.Single(t => t.Id == id);
            Assert.Same(world.Logistics.Depots[0], truck.Home.Hall);
            Assert.NotEqual(TruckPhase.Parked, truck.Phase);
            for (int i = 0; i < 12000 && truck.Phase != TruckPhase.Parked; i++) world.Update(1d / 30);
            Assert.Equal(TruckPhase.Parked, truck.Phase);
            Assert.Equal(3, world.Logistics.Mills.Single().Received, 2);
        } finally { world.Dispose(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARigClearsEveryNeighbourFromEveryGate(bool lot)
    {
        const float tile = 5, facing = -MathF.PI / 2;
        var g = TruckGeometry.Standard;
        Vector3 Bay(int i) => Depot.LocalBay(i, lot) * tile - Vector3.UnitY * g.Rear * g.RoadScale;
        Span<RigBox> parked = stackalloc RigBox[2], moving = stackalloc RigBox[2];
        foreach (float gate in lot ? new[] { -.5f, .5f } : new[] { -1f, 0, 1 })
            foreach (float heading in new[] { 0, MathF.PI, facing })
                foreach (bool parking in new[] { false, true }) {
                    if (parking && heading == facing) continue; // Nobody arrives driving away from the yard.
                    var road = new Vector3(gate, lot ? -1.5f : -2, 0) * tile + new Vector3(MathF.Sin(heading), -MathF.Cos(heading), 0) * WorldScale.LaneOffset;
                    for (int slot = 0; slot < Depot.Places; slot++)
                        for (int other = 0; other < Depot.Places; other++) {
                            if (other == slot) continue;
                            g.YardBoxes(new(Bay(other), facing, 0, 0, 0), parked);
                            for (int i = 0; i <= 250; i++) {
                                g.YardBoxes(Depot.Yard(Bay(slot), facing, road, heading, tile, i / 250f, parking), moving);
                                Assert.False(RigBox.Touch(parked, moving), $"gate {gate}, heading {heading}, parking {parking}, {slot} hits {other} at {i}");
                            }
                        }
                }
    }
}
