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
    public void ReturningCarAcceleratesFromItsActualTurnaroundSpeed()
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(4, 20).Select(x => x * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
        var car = new Forester { Tile = path[0] };
        car.Follow(path);
        var start = MachineGuide.Tile(world.Map, path[0]);
        car.Ride = new(car.Profile, start, Math.PI);
        double previous = 0;
        for (int i = 0; i < 900; i++) {
            var before = car.Ride.Units[0].Axle;
            l.DriveCar(car, 1.6, 1d / 30, (_, _) => true);
            double speed = (car.Ride.Units[0].Axle - before).Length * 30;
            Assert.True(speed <= previous + .6, $"Speed changed from {previous} to {speed} m/s");
            previous = speed;
            if (car.Motion.Position > 2) return;
        }
        Assert.Fail("Car never completed the turn");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TruckRespectsWorkingVanAndCanContinueAfterItClears(bool pullOver)
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(3, 25).Select(x => x * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
        var office = new ForestryOffice();
        l.Offices.Add(office);
        var van = l.AddForester(office);
        van.Phase = ForesterPhase.Driving;
        van.Tile = path[0];
        van.Follow(path[..12]);
        // Earlier saves can have a working van stopped in the travel lane.
        if (pullOver) van.Job = new ForesterJob();
        l.DriveCar(van, 1.6, 25, (_, _) => true);
        Assert.True(van.AtEnd);
        van.Job ??= new ForesterJob();
        van.Phase = ForesterPhase.Working;
        var pose = van.Ride.Units[0];
        var obstacle = van.BodyAt(world.Map, pose.Axle, pose.Yaw);
        var truck = l.Vehicles.SpawnTransit(path);
        Span<RigBox> boxes = stackalloc RigBox[5];
        for (int i = 0; i < 1800 && !truck.TransitArrived; i++) {
            l.Vehicles.Update(1d / 30);
            int n = truck.RoadBoxes(boxes);
            for (int j = 0; j < n; j++) Assert.False(boxes[j].Touches(obstacle));
        }
        Assert.Equal(pullOver, truck.TransitArrived);
        van.Phase = ForesterPhase.Parked;
        van.Follow([]);
        for (int i = 0; i < 1800 && !truck.TransitArrived; i++) l.Vehicles.Update(1d / 30);
        Assert.True(truck.TransitArrived);
    }

    [Fact]
    public void CarWaitsForItsTurnaroundArcToClearThenFinishes()
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(10, 15).Select(x => x * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
        var start = MachineGuide.Tile(world.Map, path[0]);
        Forester Returning() {
            var car = new Forester { Tile = path[0] };
            car.Follow(path);
            car.Ride = new(car.Profile, start, Math.PI);
            return car;
        }

        // Place another car halfway round the physical swing, behind the outbound route.
        var reference = Returning();
        l.DriveCar(reference, 1.6, 5, (_, _) => true);
        Assert.True(reference.Ride.Turning);
        var office = new ForestryOffice();
        l.Offices.Add(office);
        var parked = l.AddForester(office);
        parked.Phase = ForesterPhase.Driving;
        parked.Tile = path[^1];
        parked.Follow(path.Reverse().ToArray());
        parked.Ride = reference.Ride;
        var pose = parked.Ride.Units[0];
        var obstacle = parked.BodyAt(world.Map, pose.Axle, pose.Yaw);
        var returning = Returning();
        for (int i = 0; i < 80; i++) {
            l.DriveCar(returning, 1.6, 4d / 30, (_, _) => true);
            var here = returning.Ride.Units[0];
            Assert.False(obstacle.Touches(returning.BodyAt(world.Map, here.Axle, here.Yaw)));
        }
        Assert.Equal(0, returning.Motion.Speed);
        // The entire manoeuvre now starts after the obstruction clears.
        Assert.False(returning.Ride.Turning);
        l.Offices.Clear();
        l.DriveCar(returning, 1.6, 30, (_, _) => true);
        Assert.True(returning.Motion.Position > 2);
    }

    [Fact]
    public void CarBehindOneWaitingToTurnBackDrivesPastAndFreesTheTurn()
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(4, 22).Select(x => x * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
        var office = new ForestryOffice();
        l.Offices.Add(office);
        var follower = l.AddForester(office);
        follower.Phase = ForesterPhase.Returning;
        follower.Tile = path[0];
        follower.Follow(path);
        while (follower.Motion.Position < 5.6) l.DriveCar(follower, 1.6, 1d / 30, (_, _) => true);

        // The other car finishes a job on the opposite shoulder and has to turn round to go home.
        var turning = l.AddForester(office);
        turning.Phase = ForesterPhase.Driving;
        turning.Job = new ForesterJob();
        turning.Tile = path[^1];
        turning.Follow(path[6..].Reverse().ToArray());
        l.DriveCar(turning, 1.6, 60, (_, _) => true);
        Assert.True(turning.AtEnd);
        turning.Job = null;
        turning.Phase = ForesterPhase.Returning;
        turning.Follow(path[6..]);

        for (int i = 0; i < 1800 && turning.Motion.Position < 2; i++) {
            l.DriveCar(turning, 1.6, 1d / 30, (_, _) => true);
            l.DriveCar(follower, 1.6, 1d / 30, (_, _) => true);
            var a = turning.Ride.Units[0];
            var b = follower.Ride.Units[0];
            Assert.False(turning.BodyAt(world.Map, a.Axle, a.Yaw).Touches(follower.BodyAt(world.Map, b.Axle, b.Yaw)));
        }
        Assert.True(turning.Motion.Position >= 2, $"turning {turning.Motion.Position}, follower {follower.Motion.Position}");
    }

    [Fact]
    public void ACarDoesNotTurnBackInFrontOfOneThatCannotStopInTime()
    {
        // Every distance between the two at the moment the job is done.
        for (int lead = 0; lead < 40; lead++) {
            using var world = Flat();
            var l = world.Logistics;
            int[] path = Enumerable.Range(4, 22).Select(x => x * 32 + 8).ToArray();
            world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
            var office = new ForestryOffice();
            l.Offices.Add(office);
            Forester Start(int[] way) {
                var car = l.AddForester(office);
                car.Phase = ForesterPhase.Driving;
                car.Tile = way[0];
                car.Follow(way);
                return car;
            }
            var turning = Start(path[..12]);
            turning.Job = new ForesterJob();
            l.DriveCar(turning, 1.6, 60, (_, _) => true);
            Assert.True(turning.AtEnd);
            var passing = Start(path);
            while (passing.Motion.Position < 9.5 + lead * .05) l.DriveCar(passing, 1.6, 1d / 30, (_, _) => true);
            turning.Job = null;
            turning.Phase = ForesterPhase.Returning;
            turning.Follow(path[..12].Reverse().ToArray());
            for (int i = 0; i < 450 && !(passing.AtEnd && turning.Motion.Position > 2); i++) {
                l.DriveCar(turning, 1.6, 4d / 30, (_, _) => true);
                l.DriveCar(passing, 1.6, 4d / 30, (_, _) => true);
            }
            Assert.True(turning.Motion.Position > 2, $"lead {lead}: turning {turning.Motion.Position}, passing {passing.Motion.Position}");
        }
    }

    [Fact]
    public void ACarPassingABrokenTruckDoesNotMeetAnOncomingCarNoseToNose()
    {
        for (int start = 12; start < 24; start++) {
            using var world = Flat();
            var l = world.Logistics;
            int[] path = Enumerable.Range(2, 28).Select(x => x * 32 + 8).ToArray();
            world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
            var truck = l.Vehicles.SpawnTransit(path);
            while (truck.RoutePosition < 9) l.Vehicles.Update(1d / 30);
            truck.Broken = true;
            var office = new ForestryOffice();
            l.Offices.Add(office);
            Forester Start(int[] way) {
                var car = l.AddForester(office);
                car.Phase = ForesterPhase.Driving;
                car.Tile = way[0];
                car.Follow(way);
                return car;
            }
            var passing = Start(path);
            var oncoming = Start(path[..(start + 1)].Reverse().ToArray());
            for (int i = 0; i < 600 && !(passing.AtEnd && oncoming.AtEnd); i++) {
                l.DriveCar(passing, .55, 4d / 30, (_, _) => true);
                if (passing.Motion.Position > 4) l.DriveCar(oncoming, 1.6, 4d / 30, (_, _) => true);
            }
            Assert.True(passing.AtEnd && oncoming.AtEnd, $"start {start}: passing {passing.Motion.Position}, oncoming {oncoming.Motion.Position}");
        }
    }

    [Fact]
    public void AnApproachingTruckLeavesATurningCarTheRoomToFinish()
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(4, 22).Select(x => x * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
        var office = new ForestryOffice();
        l.Offices.Add(office);
        var car = l.AddForester(office);
        car.Phase = ForesterPhase.Driving;
        car.Job = new ForesterJob();
        car.Tile = path[0];
        car.Follow(path[..12]);
        l.DriveCar(car, 1.6, 60, (_, _) => true);
        car.Job = null;
        car.Phase = ForesterPhase.Returning;
        car.Follow(path[..12].Reverse().ToArray());
        l.DriveCar(car, 1.6, 4, (_, _) => true);
        Assert.True(car.Ride.Turning);
        var truck = l.Vehicles.SpawnTransit(path);
        for (int i = 0; i < 900; i++) l.Vehicles.Update(1d / 30);
        Assert.InRange(truck.RoutePosition, 6, 12);
        // The car stops 60 cm short of any body on its way round.
        var arc = new List<RigBox>();
        ForestryLogistics.TurnaroundArc(world.Map, car, arc.Add, margin: .6f);
        var rig = new RigBox[5];
        Assert.False(RigBox.Touch(rig.AsSpan(0, truck.RoadBoxes(rig)), arc.ToArray()));
        for (int i = 0; i < 1800 && !truck.TransitArrived; i++) {
            l.DriveCar(car, 1.6, 4d / 30, (_, _) => true);
            l.Vehicles.Update(1d / 30);
        }
        Assert.True(truck.TransitArrived);
    }

    [Fact]
    public void TruckBrakesProgressivelyForAKnownStopLine()
    {
        using var world = Flat();
        int[] path = Enumerable.Range(2, 28).Select(x => x * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
        var truck = world.Logistics.Vehicles.SpawnTransit(path);
        truck.TrafficLimit = 19.3;
        const double dt = 4d / 30;
        double peak = 0;
        for (int i = 0; i < 800; i++) {
            double before = truck.CurrentSpeed * truck.MetresPerTile;
            truck.Update(dt);
            double speed = truck.CurrentSpeed * truck.MetresPerTile;
            peak = Math.Max(peak, speed);
            Assert.True(before - speed <= truck.Spec.Braking * dt + .12,
                $"At {truck.RoutePosition} speed fell from {before} to {speed} m/s");
            if (speed == 0 && truck.RoutePosition > 19) break;
        }
        Assert.True(peak > 6);
        Assert.Equal(19.3, truck.RoutePosition, 4);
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
    public void TurningCarPublishesOnlyFinishedTicksEvenWhenRouteDistanceStaysZero()
    {
        using var world = Flat();
        var l = world.Logistics;
        var office = new ForestryOffice();
        l.Offices.Add(office);
        var car = l.AddForester(office);
        car.Phase = ForesterPhase.Driving;
        car.Tile = 8 * 32 + 5;
        car.Follow([car.Tile, car.Tile + 32, car.Tile + 64]);
        l.DriveCar(car, 1, 5, (_, _) => true);
        car.Follow(car.Path.Reverse().ToArray());
        SimulationWork.Complete(world.PublishPresentationWork());
        var first = car.Ride.Units[0];
        l.DriveCar(car, 1, .6, (_, _) => true);
        Assert.Equal(0, car.Motion.Position);
        Assert.NotEqual(first, car.Ride.Units[0]);
        Assert.Equal(first, car.VisualRide(1).Units[0]);
        SimulationWork.Complete(world.PublishPresentationWork());
        var mid = car.VisualRide(.5f).Units[0];
        Assert.NotEqual(first, mid);
        Assert.NotEqual(car.Ride.Units[0], mid);
    }

    [Fact]
    public void CarStopsWithNoseJustOutsideIntersectionAndTurnsOnlyAfterRelease()
    {
        using var world = Flat();
        var l = world.Logistics;
        int tile = 16 * 32 + 16;
        int[] across = Enumerable.Range(6, 21).Select(y => 16 * 32 + y).ToArray();
        world.Map.BuildRoadTilePath(across[0], across[^1], RoadPaving.Asphalt);
        world.Map.BuildRoadTilePath(tile - 10 * 32, tile, RoadPaving.Asphalt);
        var truck = l.Vehicles.SpawnTransit(across);
        truck.ReplaceRoute(across, truck.RoadRoute, 10);
        var office = new ForestryOffice();
        l.Offices.Add(office);
        var car = l.AddForester(office);
        car.Tile = tile - 10 * 32;
        car.Phase = ForesterPhase.Driving;
        car.Follow([.. Enumerable.Range(6, 11).Select(x => x * 32 + 16), .. across[11..15]]);
        void Drive() {
            for (int i = 0; i < 160 && !car.AtEnd; i++) {
                l.Vehicles.PrepareSharedRoad();
                l.DriveCar(car, 1.6, 4d / 30, (_, _) => true);
            }
        }
        Drive();
        Assert.Equal(0, car.Motion.Speed, 6);
        var (axle, yaw) = car.Ride.Units[0];
        var nose = axle.X + car.RearAxleOffset + 2.37;
        var edge = MachineGuide.Tile(world.Map, tile).X - l.TileMetres / 2;
        Assert.InRange(edge - nose, .65, .85);
        Assert.InRange(Math.Abs(yaw), 0, .01);
        Assert.InRange(Math.Abs(car.Ride.Steer), 0, .01);
        truck.ReplaceRoute(across, truck.RoadRoute, 17);
        Drive();
        Assert.True(car.AtEnd);
    }

    [Fact]
    public void QueuedCarsLeaveTheConfiguredBumperGapAndRestart()
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] path = Enumerable.Range(3, 25).Select(x => x * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
        var office = new ForestryOffice();
        l.Offices.Add(office);
        Forester Arrive(double at)
        {
            var car = l.AddForester(office);
            car.Phase = ForesterPhase.Driving;
            car.Tile = path[(int)at];
            car.Follow(path);
            car.Motion.Place(at);
            l.DriveCar(car, 1.6, 0, (_, _) => true);
            return car;
        }
        var leader = Arrive(10);
        var follower = Arrive(0);
        for (int i = 0; i < 180; i++) l.DriveCar(follower, 1.6, 4d / 30, (_, _) => true);
        double metres = world.Map.TileWidth / WorldScale.MetresToWorld;
        double gap = (leader.Motion.Position - follower.Motion.Position) * metres - 2 * ServiceCar.BodyHalfLength;
        Assert.InRange(gap, world.Tuning[Tune.StandstillGap] - .05, world.Tuning[Tune.StandstillGap] + .1);
        Assert.Equal(0, follower.Motion.Speed);
        leader.Follow([]);
        l.DriveCar(follower, 1.6, 4, (_, _) => true);
        Assert.True(follower.Motion.Position > 10);
    }

    [Fact]
    public void FourWayQueueYieldsWhenTheFirstCarsExitIsBlocked()
    {
        using var world = Flat();
        var l = world.Logistics;
        var fleet = l.Vehicles;
        int centre = 16 * 32 + 16;
        var office = new ForestryOffice();
        l.Offices.Add(office);
        foreach (int d in new[] { 1, 32 }) world.Map.BuildRoadTilePath(centre - d * 8, centre + d * 8, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        double line = VehicleSystem.CarLine(world.Map.TileWidth / WorldScale.MetresToWorld);
        Forester Arrive(int step, double at) {
            var car = l.AddForester(office);
            car.Phase = ForesterPhase.Driving;
            int[] path = Enumerable.Range(-8, 17).Select(k => centre + k * step).ToArray();
            car.Tile = path[0];
            car.Follow(path);
            car.Motion.Place(at);
            car.Tile = path[car.PathIndex];
            return car;
        }
        var first = Arrive(32, 8 - line);
        var cross = Arrive(1, 8 - line);
        var other = Arrive(-32, 8 - line);
        var last = Arrive(-1, 8 - line);
        var eastQueue = Arrive(32, 9.2);
        var westQueue = Arrive(-32, 9.2);
        for (int i = 0; i < 100; i++) {
            fleet.PrepareSharedRoad();
            foreach (var car in new[] { first, cross, other, last }) l.DriveCar(car, 1.6, 4d / 30, (_, _) => true);
        }
        Assert.True(cross.AtEnd && last.AtEnd);
        Assert.True(first.Motion.Position < 8 && other.Motion.Position < 8);
        eastQueue.Follow([]);
        westQueue.Follow([]);
        for (int i = 0; i < 100; i++) {
            fleet.PrepareSharedRoad();
            l.DriveCar(first, 1.6, 4d / 30, (_, _) => true);
            l.DriveCar(other, 1.6, 4d / 30, (_, _) => true);
        }
        Assert.True(first.AtEnd && other.AtEnd);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(0, 3)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(4, 1)]
    [InlineData(4, 2)]
    [InlineData(4, 3)]
    public void FourSimultaneousApproachesAllClearTheJunction(int trucks, int exit)
    {
        using var world = Flat();
        var l = world.Logistics;
        var fleet = l.Vehicles;
        fleet.TimeScale = 4;
        var office = new ForestryOffice();
        l.Offices.Add(office);
        int centre = 16 * 32 + 16;
        int[] arms = [32, 1, -32, -1];
        foreach (int d in arms) world.Map.BuildRoadTilePath(centre, centre + d * 10, RoadPaving.Asphalt);
        fleet.IsJunction = tile => tile == centre;
        var cars = new List<Forester>();
        var rigs = new List<Vehicle>();
        for (int i = 0; i < 4; i++) {
            int[] path = Enumerable.Range(-10, 21).Select(k => centre + (k <= 0 ? -k * arms[i] : k * arms[(i + exit) % 4])).ToArray();
            if (i < trucks) {
                var rig = fleet.SpawnTransit(path);
                rig.ReplaceRoute(path, rig.RoadRoute, 10 - (exit == 2 ? VehicleSystem.StopLine : VehicleSystem.BendClearance));
                rig.Update(0);
                rigs.Add(rig);
            } else {
                var car = l.AddForester(office);
                car.Phase = ForesterPhase.Driving;
                car.Tile = path[0];
                car.Follow(path);
                car.Motion.Place(10 - (trucks > 0 && exit != 2 ? 1.75 : VehicleSystem.CarLine(world.Map.TileWidth / WorldScale.MetresToWorld)));
                car.Tile = path[car.PathIndex];
                cars.Add(car);
            }
        }
        Span<RigBox> boxes = stackalloc RigBox[20];
        for (int i = 0; i < 1600; i++) {
            fleet.PrepareSharedRoad();
            fleet.Update(1d / 30);
            int n = 0;
            foreach (var rig in rigs.Where(v => !v.TransitArrived)) {
                int count = rig.RoadBoxes(boxes[n..]);
                Assert.False(RigBox.Touch(boxes[..n], boxes.Slice(n, count)));
                n += count;
            }
            foreach (var car in cars.Where(c => !c.AtEnd)) {
                l.DriveCar(car, 1.6, 4d / 30, (_, _) => true);
                var pose = car.Ride.Units[0];
                boxes[n] = car.BodyAt(world.Map, pose.Axle, pose.Yaw);
                Assert.False(RigBox.Touch(boxes[..n], boxes.Slice(n, 1)));
                n++;
            }
            if (cars.All(c => c.AtEnd) && rigs.All(v => v.TransitArrived)) return;
        }
        Assert.Fail(string.Join(", ", rigs.Select(v => $"{v.Id} {v.RoutePosition:F2} {v.TrafficReason} {v.BlockingVehicle}").Concat(cars.Select(c => $"car {c.Motion.Position:F2}"))));
    }

    [Fact]
    public void CarsFromTwoApproachesCrossOneAtATimeAndBothFinish()
    {
        using var world = Flat();
        var l = world.Logistics;
        var office = new ForestryOffice();
        l.Offices.Add(office);
        Forester Start(int[] path) {
            world.Map.BuildRoadTilePath(path[0], path[^1], RoadPaving.Asphalt);
            var car = l.AddForester(office);
            car.Tile = path[0];
            car.Phase = ForesterPhase.Driving;
            car.Follow(path);
            return car;
        }
        var a = Start(Enumerable.Range(6, 21).Select(x => x * 32 + 16).ToArray());
        var b = Start(Enumerable.Range(6, 21).Select(y => 16 * 32 + y).ToArray());
        for (int i = 0; i < 500 && !(a.AtEnd && b.AtEnd); i++) {
            l.Vehicles.PrepareSharedRoad();
            l.DriveCar(a, 1.6, 4d / 30, (_, _) => true);
            l.DriveCar(b, 1.6, 4d / 30, (_, _) => true);
            Assert.False(Math.Abs(a.Motion.Position - 10) < .5 && Math.Abs(b.Motion.Position - 10) < .5);
        }
        Assert.True(a.AtEnd && b.AtEnd);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PassengerCarCompletesPassOnlyWithClearSight(bool oncoming)
    {
        using var world = Flat();
        var l = world.Logistics;
        int[] route = Enumerable.Range(2, 28).Select(u => u * 32 + 8).ToArray();
        world.Map.BuildRoadTilePath(route[0], route[^1], RoadPaving.Asphalt);
        var office = new ForestryOffice();
        l.Offices.Add(office);
        Forester Start(int[] path) {
            var car = l.AddForester(office);
            car.Tile = path[0];
            car.Phase = ForesterPhase.Driving;
            car.Follow(path);
            return car;
        }
        var slow = Start(route);
        slow.CruiseLimit = .55;
        var fast = Start(route);
        var opposite = oncoming ? Start(route.Take(16).Reverse().ToArray()) : null;
        double max = 0;
        for (int i = 0; i < 390; i++) {
            l.DriveCar(slow, .55, 1d / 30, (_, _) => true);
            if (i < 155) continue;
            if (opposite != null) l.DriveCar(opposite, 1.6, 1d / 30, (_, _) => true);
            l.DriveCar(fast, 1.6, 1d / 30, (_, _) => true);
            if (!oncoming) Assert.InRange(slow.Motion.Speed, .54, .56);
            max = Math.Max(max, fast.Aside);
            if (Math.Abs(fast.Motion.Position - slow.Motion.Position) < .24)
                Assert.True((fast.Ride.Units[0].Axle - slow.Ride.Units[0].Axle).Length > 2.3);
        }
        if (oncoming) {
            Assert.Equal(0, max);
            Assert.True(fast.Motion.Position < slow.Motion.Position);
        } else {
            Assert.True(max > .95);
            Assert.True(fast.Motion.Position > slow.Motion.Position);
            Assert.Equal(0, fast.Aside, 2);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PassengerCarIsBackInItsLaneBeforeTheLineOfTheNextJunctionOrBend(bool bend)
    {
        int passes = 0;
        for (int junction = 8; junction < 16; junction++) {
            using var world = Flat();
            var l = world.Logistics;
            int[] route = Enumerable.Range(2, 28).Select(u => u * 32 + 8).ToArray();
            if (bend) route = [.. route[..(junction + 1)], .. Enumerable.Range(1, 12).Select(v => route[junction] + v)];
            world.Map.BuildRoadTilePath(route[0], route[junction], RoadPaving.Asphalt);
            world.Map.BuildRoadTilePath(route[junction], route[^1], RoadPaving.Asphalt);
            if (!bend) world.Map.BuildRoadTilePath(route[junction] - 4, route[junction] + 4, RoadPaving.Asphalt);
            Assert.Equal(!bend, l.Vehicles.IsJunction(route[junction]));
            var office = new ForestryOffice();
            l.Offices.Add(office);
            Forester Start() {
                var car = l.AddForester(office);
                car.Tile = route[0];
                car.Phase = ForesterPhase.Driving;
                car.Follow(route);
                return car;
            }
            var slow = Start();
            slow.CruiseLimit = .55;
            var fast = Start();
            for (int i = 0; i < 390; i++) {
                l.DriveCar(slow, .55, 1d / 30, (_, _) => true);
                if (i < 155) continue;
                l.DriveCar(fast, 1.6, 1d / 30, (_, _) => true);
                if (fast.Passing is not { } pass) continue;
                passes++;
                double end = pass.Centre + PassingMove.HalfLength;
                Assert.False(end < junction + 1 && end > junction - 2.75, $"junction {junction}, pass ends at {end}");
            }
        }
        Assert.True(passes > 0);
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
