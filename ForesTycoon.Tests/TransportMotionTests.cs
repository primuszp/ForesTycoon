using ForesTycoon.Engine;
using Xunit;

namespace ForesTycoon.Tests;

public sealed class TransportMotionTests
{
    [Theory]
    [InlineData(5, .53)]
    [InlineData(5, .033)]
    [InlineData(.02, .53)]
    public void MotionStopsExactlyAtTheEndOfItsWayWithoutBrakingHarderThanItCan(double way, double dt)
    {
        var motion = new RouteMotion();
        double left = way;
        for (int i = 0; i < 10000 && left > 0; i++) {
            double before = motion.Speed, covered = motion.Step(.65, left, .16, .2, dt);
            Assert.InRange(motion.Speed, covered >= left ? 0 : before - .2 * dt - 1e-9, before + .16 * dt + 1e-9);
            left = covered >= left ? 0 : left - covered;
            Assert.True(RouteMotion.StoppingDistance(motion.Speed, .2) <= left + 1e-9);
        }
        Assert.Equal(0, left);
        Assert.Equal(0, motion.Speed);
    }

    private static GameWorld Flat()
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(33, 42), (_, _) => 4));
        world.Forest.Clear();
        return world;
    }

    [Fact]
    public void TruckKeepsTheMiddleOfMacadamAfterLoadingAndMovesRightAfterPaving()
    {
        using var world = Flat();
        int[] path = Enumerable.Range(3, 18).Select(u => u * 32 + 8).ToArray();
        world.QueueRoadPath(path[0], path[^1], false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        var truck = world.Logistics.Vehicles.SpawnTransit(path);
        var middle = truck.RoadRoute.Sample(8);
        Assert.Equal(middle, truck.RoadRoute.LaneSample(8, 0));
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        world.ExecutePendingCommands();
        truck = Assert.Single(world.Logistics.Vehicles.Vehicles);
        Assert.Equal(middle, truck.RoadRoute.LaneSample(8, 0));
        world.QueueRoadPath(path[6], path[10], false, RoadPaving.Asphalt);
        world.ExecutePendingCommands();
        Assert.True(truck.RoadRoute.LaneSample(8, 0).Y < middle.Y);
        Assert.Equal(truck.RoadRoute.Sample(12), truck.RoadRoute.LaneSample(12, 0));
    }

    // Tiles are u * 32 + v. The router's price of a road and the time a truck needs on it must tell the same story.
    [Fact]
    public void RoutePriceFollowsTheTimeATruckNeeds()
    {
        (double Cost, double Seconds) Road(RoadPaving paving)
        {
            using var world = Flat();
            int[] route = Enumerable.Range(3, 24).Select(u => u * 32 + 8).ToArray();
            world.QueueRoadPath(route[0], route[^1], false, paving);
            world.ExecutePendingCommands();
            var cost = new WorkResult<(int[] Path, float Cost)>();
            SimulationWork.Complete(world.Logistics.TruckPathWork(null, route[0], route[^1], cost));
            var truck = world.Logistics.Vehicles.SpawnTransit(route);
            int ticks = 0;
            for (; ticks < 6000 && !truck.TransitArrived; ticks++) world.Update(1d / 30);
            Assert.True(truck.TransitArrived);
            return (cost.Value.Cost, ticks);
        }
        var asphalt = Road(RoadPaving.Asphalt);
        foreach (var paving in new[] { RoadPaving.Macadam, RoadPaving.Dirt }) {
            var other = Road(paving);
            double time = other.Seconds / asphalt.Seconds, price = other.Cost / asphalt.Cost;
            // Sparing the poorer road may weigh in, but never more than half as much again.
            Assert.InRange(price / time, 1, 1.6);
        }
    }

    private static (GameWorld World, RailLine Line) Railway(bool crossing)
    {
        var world = Flat();
        var l = world.Logistics;
        const int from = 5 * 32 + 8, mill = 25 * 32 + 8;
        world.QueueRoadPath(3 * 32 + 7, 6 * 32 + 7, false, RoadPaving.Macadam);
        world.QueueRoadPath(24 * 32 + 7, 28 * 32 + 7, false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        Assert.True(l.PlaceStack(from), l.Status);
        Assert.True(l.PlaceMill(mill), l.Status);
        world.ExecutePendingCommands();
        world.QueueRailBuild(l.PlanRailway(from, mill));
        world.ExecutePendingCommands();
        if (crossing) { world.QueueRoadPath(15 * 32 + 5, 15 * 32 + 12, false, RoadPaving.Macadam); world.ExecutePendingCommands(); }
        l.StackAt(from).Add(60, 900);
        world.QueueRailService(from, true);
        world.ExecutePendingCommands();
        return (world, Assert.Single(l.Railways));
    }

    // Feeder and trunk: the truck brings the forest landing's wood to the rail station, the train takes it on to the mill.
    [Fact]
    public void ATruckFeedsTheRailStationAndTheTrainTakesItToTheMill()
    {
        var (world, line) = Railway(false);
        using (world) {
            var l = world.Logistics;
            const int station = 5 * 32 + 8, landing = 3 * 32 + 8;
            l.StackAt(station).Take(60);
            Assert.True(l.PlaceStack(landing), l.Status);
            l.StackAt(landing).Add(20, 300);
            world.QueuePlaceDepot(3 * 32 + 4);
            world.ExecutePendingCommands();
            if (l.Trucks.Count == 0) l.AddFleetVehicle(Assert.Single(l.Depots), FleetVehicleType.Truck);
            var truck = l.Trucks[0];
            Assert.True(l.AssignTruck(truck, l.StackAt(landing), station), l.Status);
            var mill = Assert.Single(l.Mills);
            for (int i = 0; i < 40000 && mill.Received < 19.99; i++) world.Update(1d / 30);
            Assert.Equal(20, mill.Received, 2);
            Assert.Equal(0, truck.Ledger.Earned);
            Assert.Equal(20, truck.Ledger.Moved, 2);
            Assert.Equal(20, line.Ledger.Moved, 2);
            Assert.True(line.Ledger.Earned > 0 && line.Ledger.Cost > 0);
        }
    }

    [Fact]
    public void ATrainGathersSpeedBrakesForItsStationAndIsDrawnBetweenSteps()
    {
        var (world, line) = Railway(false);
        using (world) {
            double dt = world.Tuning[Tune.VehicleTimeScale] / 30, top = 0;
            Assert.True(world.Logistics.TrainCapacity(line) > Vehicle.StandardCapacity);
            for (int i = 0; i < 3000 && line.Delivered == 0; i++) {
                double speed = line.Motion.Speed, at = line.Position;
                world.Update(1d / 30);
                Assert.InRange(line.Motion.Speed - speed, -world.Tuning[Tune.TrainBraking] * dt - 1e-9, world.Tuning[Tune.TrainAcceleration] * dt + 1e-9);
                Assert.Equal(at, line.Motion.At(0), 9);
                Assert.Equal((at + line.Position) / 2, line.Motion.At(.5f), 6);
                top = Math.Max(top, line.Motion.Speed);
            }
            Assert.Equal(world.Tuning[Tune.TrainCapacity], line.Delivered, 3);
            Assert.InRange(top, .9 * world.Tuning[Tune.TrainLoadedSpeed], world.Tuning[Tune.TrainLoadedSpeed] + 1e-9);
        }
    }

    [Fact]
    public void TheBarrierIsDownWellBeforeTheTrainArrives()
    {
        var (world, line) = Railway(true);
        using (world) {
            var l = world.Logistics;
            int at = Array.FindIndex(line.Tiles, world.Map.IsRoadTile);
            Assert.True(at > 3, $"crossing at {at} of {line.Tiles.Length}");
            int closed = -1, reached = -1;
            for (int i = 0; i < 3000 && reached < 0; i++) {
                world.Update(1d / 30);
                if (closed < 0 && l.BarrierClosure(line.Tiles[at]) == 1) closed = i;
                if (line.Position + ForestryLogistics.TrainReach >= at - .5) reached = i;
            }
            Assert.True(closed >= 0 && reached >= 0);
            Assert.True((reached - closed) * world.Tuning[Tune.VehicleTimeScale] / 30 > 2, $"closed at {closed}, train there at {reached}");
        }
    }

    private sealed class Car : ServiceCar;

    [Fact]
    public void ATruckStartingBesideTheBarrierLetsTheTrainThrough()
    {
        var (world, line) = Railway(true);
        using (world) {
            var l = world.Logistics;
            int crossing = line.Tiles.Single(world.Map.IsRoadTile);
            for (int i = 0; i < 900 && !l.CrossingClosed(crossing); i++) world.Update(1d / 30);
            Assert.True(l.CrossingClosed(crossing));
            var truck = l.Vehicles.SpawnTransit([crossing - 1, crossing, crossing + 1, crossing + 2]);
            world.Update(1d / 30);
            Assert.Equal(0, truck.RoutePosition);
            Assert.False(l.Vehicles.Occupies(crossing));
            for (int i = 0; i < 1500 && (!truck.TransitArrived || line.Delivered == 0); i++) world.Update(1d / 30);
            Assert.True(truck.TransitArrived && line.Delivered > 0);
        }
    }

    [Fact]
    public void AServiceCarStaysAtTheStopLineUntilTheBarrierOpens()
    {
        var (world, line) = Railway(true);
        using (world) {
            var l = world.Logistics;
            int crossing = line.Tiles.Single(world.Map.IsRoadTile);
            for (int i = 0; i < 900 && !l.CrossingClosed(crossing); i++) world.Update(1d / 30);
            Assert.True(l.CrossingClosed(crossing));
            var car = new Car { Tile = crossing - 3 };
            car.Follow(Enumerable.Range(car.Tile, 7).ToArray());
            l.DriveCar(car, 1.6, 10, world.Map.AreNetworkNeighbours);
            Assert.Equal(2.2, car.Motion.Position, 6);
            Assert.Equal(0, car.Motion.Speed, 6);
            for (int i = 0; i < 900 && l.CrossingClosed(crossing); i++) world.Update(1d / 30);
            l.DriveCar(car, 1.6, 10, world.Map.AreNetworkNeighbours);
            Assert.True(car.AtEnd);
        }
    }

    [Fact]
    public void ServiceCarsLoseTractionInMudAndWaterSlowsTheFireEngine()
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(3, 21).Select(u => u * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Dirt);
        double Run(ServiceCar car, float bearing) {
            l.GroundTrafficability = _ => bearing;
            car.Tile = path[0];
            car.Follow(path);
            l.DriveCar(car, 1.2, 2, (_, _) => true);
            return car.Motion.Position;
        }
        Assert.True(Run(new Forester(), .2f) < Run(new Forester(), 1));
        Assert.True(Run(new FireTruck { Water = 8 }, 1) < Run(new FireTruck(), 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ServiceCarsBrakeBeforeTheBendAndTheVisibleBodyFollowsTheSteeredAxle(bool fire)
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(2, 12).Select(u => u * 32 + 5)
            .Concat(Enumerable.Range(6, 12).Select(v => 13 * 32 + v)).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[11], RoadPaving.Asphalt);
        world.Map.BuildRoadTilePath(path[11], path[^1], RoadPaving.Asphalt);
        ServiceCar car = fire ? new FireTruck { Water = 4 } : new Forester();
        car.Tile = path[0];
        car.Follow(path);
        double approach = 0, arc = 0, largestSteer = 0, maxError = 0;
        for (int i = 0; i < 1800 && !car.AtEnd; i++) {
            double previous = car.Ride?.Steer ?? 0;
            Assert.True(l.DriveCar(car, 1.2, 1d / 30, (_, _) => true));
            var rig = Assert.IsType<VehicleKinematics>(car.Ride);
            Assert.True(ForestryLogistics.CarPose(world.Map, car, 1, out var centre, out var direction));
            var axle = car.RearAxle(centre, direction);
            Assert.InRange((rig.Units[0].Axle - axle.Axle).Length, 0, .001);
            Assert.InRange(Math.Abs(rig.Steer - previous), 0, rig.Profile.SteerRate / 30 + .00001);
            largestSteer = Math.Max(largestSteer, Math.Abs(rig.Steer));
            if (car.Motion.Position < 7) approach = Math.Max(approach, car.Motion.Speed);
            if (car.Motion.Position is >= 10.5 and <= 11.5) arc = Math.Max(arc, car.Motion.Speed);
            double distance = double.MaxValue;
            foreach (var tile in path) {
                world.Map.TryGetTileCenter(tile, out var p);
                distance = Math.Min(distance, (centre.Xy - p.Xy).Length);
            }
            maxError = Math.Max(distance / world.Map.TileWidth, maxError);
        }
        Assert.True(car.AtEnd && largestSteer > .1 && arc > 0 && arc < approach * .6,
            $"cruise {approach:F3} bend {arc:F3} steer {largestSteer:F3}");
        Assert.InRange(maxError, 0, .65);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ServiceCarsStayOnTheRoadAfterSuccessiveOppositeTurns(bool fire, bool rightFirst)
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(2, 8).Select(u => u * 32 + 5)
            .Concat(Enumerable.Range(6, 3).Select(v => 9 * 32 + v))
            .Concat(Enumerable.Range(10, 10).Select(u => u * 32 + 8)).ToArray();
        if (!rightFirst) Array.Reverse(path);
        foreach (var (a,b) in path.Zip(path.Skip(1))) world.Map.BuildRoadTilePath(a, b, RoadPaving.Macadam);
        ServiceCar car = fire ? new FireTruck { Water = world.Tuning[Tune.FireTruckWater] } : new Forester();
        car.Tile = path[0];
        car.Follow(path);
        double lateral = 0, last = 0;
        for (int i = 0; i < 1800 && !car.AtEnd; i++) {
            Assert.True(l.DriveCar(car, world.Tuning[fire ? Tune.FireTruckSpeed : Tune.ForesterSpeed], 1d / 30, (_, _) => true));
            var guide = MachineGuide.Sample(j => MachineGuide.Tile(world.Map, path[j]), path.Length, car.Motion.Position);
            var axle = car.Ride.Units[0];
            var centre = axle.Axle + PlanPoint.Forward(axle.Yaw) * car.RearAxleOffset;
            last = (centre - guide.Point).Dot(PlanPoint.Left(guide.Yaw));
            lateral = Math.Max(lateral, Math.Abs(last));
        }
        Assert.True(car.AtEnd && lateral < 3.5 && Math.Abs(last + 1.8) < .15,
            $"peak {lateral:F3}, final {last:F3}, tile {l.TileMetres:F2}");
    }

    [Fact]
    public void WetRailsReduceStartingAcceleration()
    {
        double Start(double rain) {
            var (world, line) = Railway(false);
            using (world) {
                world.Logistics.RainIntensity = _ => rain;
                for (int i = 0; i < 100 && line.Motion.Speed == 0; i++) world.Logistics.Update(1d / 30);
                Assert.True(line.Motion.Speed > 0);
                return line.Motion.Speed;
            }
        }
        Assert.True(Start(20) < Start(0));
    }

    [Fact]
    public void AServiceCarKeepsItsCruisingSpeedAcrossTileEdges()
    {
        using var world = Flat();
        var car = new Car { Tile = 10 };
        car.Follow(Enumerable.Range(car.Tile, 20).ToArray());
        car.Motion.Speed = 1.6;
        world.Logistics.DriveCar(car, 1.6, 5, (_, _) => true);
        Assert.Equal(8, car.Motion.Position, 8);
        Assert.Equal(18, car.Tile);
    }

    [Fact]
    public void AServiceCarChecksTheNextLinkEvenWhenItCrossesTwoTilesInOneStep()
    {
        using var world = Flat();
        var car = new Car { Tile = 10 };
        car.Follow(Enumerable.Range(car.Tile, 80).ToArray());
        car.Motion.Speed = 8;
        Assert.False(world.Logistics.DriveCar(car, 8, .25, (_, to) => to != 12));
        Assert.Equal(11, car.Tile);
        Assert.Equal(1, car.Motion.Position);
        Assert.Equal(0, car.Motion.Speed);
    }

    [Fact]
    public void AServiceCarFollowsAMovingTruckAndPassesABrokenOne()
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] route = Enumerable.Range(3, 24).Select(u => u * 32 + 8).ToArray();
        world.QueueRoadPath(route[0], route[^1], false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        var truck = l.Vehicles.SpawnTransit(route);
        for (int i = 0; i < 60 && truck.RoutePosition < 3; i++) world.Update(1d / 30);
        var car = new Car { Tile = route[0] };
        car.Follow(route);
        double dt = world.Tuning[Tune.VehicleTimeScale] / 30;
        for (int i = 0; i < 12; i++) {
            world.Update(1d / 30);
            Assert.True(l.DriveCar(car, 5, dt, (_, _) => true));
            Assert.True(car.Motion.Position < truck.RoutePosition - 1.4, $"{car.Motion.Position} runs into {truck.RoutePosition}");
        }
        truck.Broken = true;
        double aside = 0;
        for (int i = 0; i * dt / 8 < 25 && !car.AtEnd; i++) { l.DriveCar(car, 1.5, dt / 8, (_, _) => true); aside = Math.Max(aside, car.Aside); }
        Assert.True(car.AtEnd && aside > .9);
    }
}
