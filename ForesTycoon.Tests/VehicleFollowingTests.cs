using ForesTycoon.Engine;
using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

public sealed class VehicleFollowingTests
{
    private static VehicleSystem Convoy(double speed, bool reverse = false)
    {
        int[] path = Enumerable.Range(0, 25).ToArray();
        var fleet = new VehicleSystem(null, r => new VehicleRoadRoute(
            r.Select(i => new Vector3(i * 5, 0, 0)).ToArray(), new Vector2[r.Length]));
        var rear = fleet.SpawnTransit(path).Capture() with { Position = 2, CurrentSpeed = .64 };
        var front = fleet.SpawnTransit(path).Capture() with { Position = 6, CurrentSpeed = speed };
        fleet.Restore(fleet.Capture() with { Vehicles = reverse ? [front, rear] : [rear, front] }, path.Length);
        return fleet;
    }

    [Fact]
    public void ClosingFasterAtTheSameDistanceBrakesHarderInEitherUpdateOrder()
    {
        var slow = Convoy(.05);
        var fast = Convoy(.64);
        var reversed = Convoy(.05, true);
        slow.Update(.4);
        fast.Update(.4);
        reversed.Update(.4);
        Assert.True(slow.Find(1).CurrentSpeed < .64);
        Assert.True(slow.Find(1).CurrentSpeed < fast.Find(1).CurrentSpeed);
        Assert.Equal(slow.Find(1).CurrentSpeed, reversed.Find(1).CurrentSpeed);
        Assert.Equal(slow.Find(1).FuelUsed, reversed.Find(1).FuelUsed);
    }

    [Fact]
    public void EqualGapsSelectTheSameLeaderAndBrakeInEitherStorageOrder()
    {
        static Vehicle FollowPair(bool reversed)
        {
            var fleet = Convoy(.05);
            var pair = fleet.Capture().Vehicles;
            var other = fleet.SpawnTransit(fleet.Find(1).Route).Capture() with { Position = 6, CurrentSpeed = .64 };
            fleet.Restore(fleet.Capture() with { Vehicles = reversed ? [other, pair[1], pair[0]] : [pair[0], pair[1], other] }, 25);
            fleet.Update(.4);
            var rear = fleet.Find(1);
            Assert.Equal(2, rear.Leader?.Id);
            Assert.Equal(2, rear.BlockingVehicle);
            return rear;
        }
        var a = FollowPair(false);
        var b = FollowPair(true);
        Assert.Equal(a.CurrentSpeed, b.CurrentSpeed);
        Assert.Equal(a.FuelUsed, b.FuelUsed);
    }

    [Fact]
    public void NearerBarrierClearsTheMoreDistantTrucksIdentity()
    {
        var fleet = Convoy(.05);
        fleet.CrossingClosed = tile => tile == 4;
        fleet.Update(.01);
        var rear = fleet.Find(1);
        Assert.Equal(4, rear.TrafficTile);
        Assert.Equal(-1, rear.BlockingVehicle);
    }

    [Fact]
    public void TheDisplayedBodiesAndStandstillGapSetTheStopLine()
    {
        var fleet = Convoy(.05);
        fleet.Spec = GameTuning.Default.Truck;
        fleet.Find(1).Update(0);
        fleet.Find(2).Update(0);
        fleet.Update(.01);
        // 5.32 m ahead of the cab axle and 11.10 m behind the leader's axle.
        Assert.Equal(6 - (5.32 + 11.10 + 2) / 15.625, fleet.Find(1).TrafficLimit, 4);
    }

    [Fact]
    public void AShortRigidMeshStillLeavesRoomForThePhysicalTrailer()
    {
        var fleet = Convoy(.05);
        fleet.Spec = GameTuning.Default.Truck;
        fleet.TruckModel = TruckGeometry.Standard with { Trailer = BodyBounds.Empty, Kingpin = 0, TrailerAxle = 0 };
        var rear = fleet.Find(1);
        var front = fleet.Find(2);
        front.SavedBody = fleet.TruckModel;
        rear.Update(0);
        front.Update(0);
        var rig = front.Kinematics;
        double tail = (rig.Units[0].Axle - rig.Units[^1].Axle).Length +
            rig.Profile.Axles.Where(a => a.Unit == rig.Units.Count - 1).Max(a => a.Radius - a.X);
        Assert.True(tail > 5);
        fleet.Update(.01);
        Assert.True(rear.TrafficLimit <= 6 - (5.32 + tail + 2) / 15.625 + 1e-5);
    }

    [Fact]
    public void PositiveMotionSettingsSurviveSamplingAndCheckpoint()
    {
        var tuning = GameTuning.FromOverrides(new Dictionary<string, double> {
            ["StandstillGap"] = 3, ["FollowingTime"] = 2, ["FollowingAcceleration"] = .5,
            ["ComfortableBraking"] = 1.5, ["LateralAcceleration"] = 1.25 });
        var spec = tuning.SampleTruck();
        Assert.Equal(spec with { ModelBinding = null, Geometry = null }, TruckPhysicsCheckpoint.From(spec).Restore() with { Geometry = null });
        foreach (var key in tuning.ToOverrides().Keys)
            Assert.Throws<ArgumentException>(() => GameTuning.FromOverrides(new Dictionary<string, double> { [key] = 0 }));
    }

    [Fact]
    public void NoGapOrNoTargetNeverProducesAForwardCommand()
    {
        Assert.Equal(0, VehicleDynamics.FollowingTarget(TruckSpec.Default, 2, 8, 0, 0, .03));
        Assert.Equal(0, VehicleDynamics.FollowingTarget(TruckSpec.Default, 2, 0, 10, 0, .03));
        Assert.Equal(0, VehicleDynamics.FollowingTarget(TruckSpec.Default, 2, 8, double.NaN, 0, .03));
    }

    [Fact]
    public void ATruckOnAnotherLevelDoesNotChangeFreeMotion()
    {
        var fleet = Convoy(.05);
        var solo = Convoy(.05);
        solo.Remove(solo.Find(2));
        var lead = fleet.Find(2);
        lead.ReplaceRoute(lead.Route, new VehicleRoadRoute(lead.Route.Select(i => new Vector3(i * 5, 0, 8)).ToArray(),
            new Vector2[lead.Route.Length]), 6);
        fleet.Update(.5);
        solo.Update(.5);
        Assert.Null(fleet.Find(1).Leader);
        Assert.Equal(solo.Find(1).RoutePosition, fleet.Find(1).RoutePosition);
        Assert.Equal(solo.Find(1).FuelUsed, fleet.Find(1).FuelUsed);
    }

    [Fact]
    public void ATruckBrakesBeforeTheBendAndRespectsItsRadius()
    {
        var centres = Enumerable.Range(0, 21).Select(i => new Vector3(Math.Min(i, 10) * 5, Math.Max(0, i - 10) * 5, 0)).ToArray();
        var road = new VehicleRoadRoute(centres, new Vector2[centres.Length]) { Surface = RoadSurface.Asphalt };
        var truck = new Vehicle(1, Enumerable.Range(0, 21).ToArray(), 1.5, roadRoute: road);
        for (int tick = 0; tick < 2000 && truck.RoutePosition < 10; tick++) truck.Update(1d / 30);
        Assert.InRange(truck.RoutePosition, 10, 10.1);
        // Radius 7.8125 m, lateral acceleration 2 m/s².
        Assert.InRange(truck.CurrentSpeed * truck.MetresPerTile, 3.8, 4.1);
    }

    [Fact]
    public void RoadCostUsesTheTravelTimeOfOneLevelSegment()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        map.BuildRoadTilePath(34, 66, RoadPaving.Asphalt);
        var logistics = new ForestryLogistics(map, new ForestSystem(map, new ForestStand[256]));
        var cost = new WorkResult<(int[] Path, float Cost)>();
        SimulationWork.Complete(logistics.TruckPathWork(null, 34, 50, cost));
        // The driver has 6.3 clear tiles to brake. With longer sight distance, cruise speed is attainable.
        Assert.Equal(Math.Sqrt(15.625 / (2 * 2.5 * 6.3)), cost.Value.Cost, 4);
        Assert.Equal(1 / (1.5 * 1.15), VehicleDynamics.SegmentTime(TruckSpec.Default, 15.625, 0,
            RoadSurface.Asphalt, 0, 0, 25, 30), 4);
    }

    [Fact]
    public void ALearnedDelaySendsTrucksRoundUntilTheRoadIsFreeAgain()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        foreach (var (a, b) in new[] { (34, 114), (34, 36), (36, 116), (116, 114) }) map.BuildRoadTilePath(a, b, RoadPaving.Asphalt);
        VehicleSystem Fleet() => new(null, r => VehicleRoadRoute.Create(map, r)) { Terrain = map, Spec = GameTuning.Default.Truck };
        var fleet = Fleet();
        var logistics = new ForestryLogistics(map, new ForestSystem(map, new ForestStand[256])) { Vehicles = fleet };
        bool Direct()
        {
            var way = new WorkResult<(int[] Path, float Cost)>();
            SimulationWork.Complete(logistics.TruckPathWork(null, 34, 114, way));
            return way.Value.Path.Contains(66);
        }
        Assert.True(Direct());
        fleet.Restore(fleet.Capture() with { RoadDelays = [new(66, 82, 0, 300, 2)], DelayClock = 59 }, 256);
        for (int i = 0; i < 2; i++) fleet.Update(1);
        Assert.Equal(30, fleet.RoadDelaySeconds(66, 82));
        Assert.Equal(0, fleet.RoadDelaySeconds(82, 66));
        Assert.False(Direct());
        var copy = Fleet();
        copy.Restore(fleet.Capture(), 256);
        for (int i = 0; i < 60 * 40; i++) { fleet.Update(1); copy.Update(1); }
        Assert.Equal(fleet.RoadDelaySeconds(66, 82), copy.RoadDelaySeconds(66, 82));
        Assert.True(Direct());
        Assert.Throws<InvalidDataException>(() => copy.Restore(fleet.Capture() with { RoadDelays = [new(66, 82, double.NaN, 0, 0)] }, 256));
    }

    [Fact]
    public void ATruckStandingInTrafficTeachesTheDelayOfItsSegment()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        int[] road = Enumerable.Range(1, 13).Select(x => x * 16 + 7).ToArray();
        map.BuildRoadTilePath(road[0], road[^1]);
        var fleet = new VehicleSystem(null, r => VehicleRoadRoute.Create(map, r)) { Spec = GameTuning.Default.Truck, IsJunction = _ => false };
        var stalled = fleet.SpawnTransit(road);
        for (int i = 0; i < 900 && stalled.RoutePosition < 6; i++) fleet.Update(1d / 30);
        stalled.Broken = true;
        var truck = fleet.SpawnTransit(road);
        for (int i = 0; i < 900 && truck.TrafficWait < 2; i++) fleet.Update(1d / 30);
        int at = (int)truck.RoutePosition;
        var delay = Assert.Single(fleet.Capture().RoadDelays, d => d.From == road[at] && d.To == road[at + 1]);
        Assert.True(delay.Lost >= 2, $"{delay}");
        Assert.DoesNotContain(fleet.Capture().RoadDelays, d => d.From == road[(int)stalled.RoutePosition]);
    }

    [Fact]
    public void ANewWorldAndAProjectPredatingFollowingUseTheSameDefaultGap()
    {
        using var world = FoundationPersistenceTests.FlatWorld();
        Assert.Equal(2, world.Tuning[Tune.StandstillGap]);
        var old = world.RuleProjectDocument;
        old.Tuning.Remove("StandstillGap");
        old.Behaviors.Graphs.RemoveAll(g => g.Hook == "tuning.StandstillGap");
        world.QueueRuleProject(old);
        world.ExecutePendingCommands();
        Assert.Equal(2, world.Tuning[Tune.StandstillGap]);
        Assert.Equal(.3f, world.Tuning.Truck.FollowingAcceleration);
    }

    [Theory]
    [InlineData(RoadSurface.Asphalt)]
    [InlineData(RoadSurface.Gravel)]
    [InlineData(RoadSurface.Dirt)]
    internal void SteadyTravelTimeTracksMeasuredGradeAndLoadResponse(RoadSurface surface)
    {
        foreach (float grade in new[] { -.1f, 0, .1f })
        foreach (float cargo in new[] { 0f, 25f }) {
            var route = Enumerable.Range(0, 350).ToArray();
            var road = new VehicleRoadRoute(route.Select(i => new Vector3(i * 5, 0, i * 5 * grade)).ToArray(),
                route.Select(_ => new Vector2(grade, 0)).ToArray()) { Surface = surface };
            var truck = new Vehicle(1, route, 1.5, roadRoute: road);
            truck.Load(cargo);
            truck.Update(150);
            double seconds = VehicleDynamics.SegmentTime(truck.Spec, truck.MetresPerTile, grade, surface, 0, cargo, 25, 30);
            Assert.InRange(seconds * truck.CurrentSpeed, .98, 1.02);
        }
    }

    [Fact]
    public void TheNearestSampleStaysFrozenUntilTheNextDecision()
    {
        var fleet = Convoy(.05, true);
        var far = fleet.SpawnTransit(fleet.Find(1).Route);
        far.ReplaceRoute(far.Route, far.RoadRoute, 8);
        fleet.Update(.4);
        var rear = fleet.Find(1);
        var sample = Assert.IsType<LeaderSample>(rear.Leader);
        Assert.Equal(2, sample.Id);
        Assert.Equal(.05 * 15.625, sample.Speed, 5);
        Assert.NotEqual(sample.Speed, fleet.Find(2).CurrentSpeed * 15.625);
        fleet.Remove(fleet.Find(2));
        fleet.Remove(far);
        fleet.Update(.4);
        Assert.Null(rear.Leader);
        Assert.Equal(-1, rear.BlockingVehicle);
    }
}
