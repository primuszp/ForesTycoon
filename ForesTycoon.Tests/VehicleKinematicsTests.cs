using System;
using System.Linq;
using ForesTycoon;
using Xunit;

public class VehicleKinematicsTests
{
    private static RigProfile Truck(double hitch = 0, double trailer = 8) => new(SteeringGeometry.Axle, 4, 0, 1.1, .5,
        [new("rear", 0, 0, 2, .5), new("front", 0, 4, 2, .5, true), new("trailer", 1, 0, 2, .5)],
        [new(hitch, trailer, 1.3)]);

    [Theory]
    [InlineData(true, 180)]
    [InlineData(false, 180)]
    [InlineData(true, -135)]
    [InlineData(false, -135)]
    public void ForestMachinesTurnForwardAndRejoinTheExitAfterReload(bool articulated, double degrees)
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default,
            articulated ? ForestMachineKind.Forwarder : ForestMachineKind.Harvester), default, degrees * Math.PI / 180);
        int tick = 0;
        var previous = rig.Units[0];
        while (rig.TurnOut(default, 0, .1, 1d / 30)) {
            var next = rig.Units[0];
            Assert.True((next.Axle - previous.Axle).Dot(PlanPoint.Forward(previous.Yaw)) > 0);
            previous = next;
            if (++tick == 60) rig = VehicleKinematics.Restore(rig.Capture());
            Assert.True(tick < 1800);
        }
        Assert.True(tick > 60);
        Assert.InRange(rig.Units[0].Axle.Length, 0, .7);
        Assert.True(Math.Cos(rig.Units[0].Yaw) > .95);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void TruckTurnsIntoTheOpenSideOfTheMillApron(int buildingSide)
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        const int dock = 8 * 16 + 8;
        map.SetBuildingFootprint([dock + buildingSide, dock - 16 + buildingSide]);
        var origin = MachineGuide.Tile(map, dock);
        var rig = new VehicleKinematics(GameTuning.Default.Truck.Geometry, origin, Math.PI);
        int tick = 0;
        while (rig.TurnOut(origin, 0, .1, 1d / 30, apron: map)) {
            foreach (var unit in rig.Units)
                Assert.True((unit.Axle.Y - origin.Y) * buildingSide < map.TileWidth / (2 * WorldScale.MetresToWorld));
            if (++tick == 60) rig = VehicleKinematics.Restore(rig.Capture());
            Assert.True(tick < 1800);
        }
        Assert.True(tick > 60);
        Assert.True(Math.Cos(rig.Units[0].Yaw) > .95);
    }

    [Fact]
    public void EditorGeometrySelectsAxleOrFrameSteeringAndKeepsThePhysicalAxleCounts()
    {
        var tuning = GameTuning.Default;
        var processor = VehicleGeometryProfiles.Machine(tuning, ForestMachineKind.Harvester);
        var forwarder = VehicleGeometryProfiles.Machine(tuning, ForestMachineKind.Forwarder);
        Assert.Equal(SteeringGeometry.Axle, processor.Steering);
        Assert.Equal(2, processor.Axles.Length); Assert.Contains(processor.Axles, a => a.Steered);
        Assert.Equal(SteeringGeometry.Articulated, forwarder.Steering); Assert.Equal(4, forwarder.Axles.Length);
        var custom = GameTuning.FromOverrides(new System.Collections.Generic.Dictionary<string, double> {
            ["ProcessorSteeringModel"] = 1, ["ProcessorFrontAxles"] = 2, ["ProcessorRearAxles"] = 2,
            ["TruckTrailerLayout"] = 2, ["TruckRearAxles"] = 3, ["TruckTrailerAxles"] = 1 });
        processor = VehicleGeometryProfiles.Machine(custom, ForestMachineKind.Harvester);
        Assert.Equal(SteeringGeometry.Articulated, processor.Steering); Assert.Equal(4, processor.Axles.Length);
        var truck = VehicleGeometryProfiles.Truck(custom); truck.Validate();
        Assert.Equal(2, truck.Trailers.Length); Assert.Equal(6, truck.Axles.Length);
        Assert.Throws<ArgumentException>(() => GameTuning.FromOverrides(new System.Collections.Generic.Dictionary<string, double> { ["TruckRearAxles"] = 1.5 }));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void ExistingTruckCheckpointsKeepTheRightTrailerSteering(int layout, bool steered)
    {
        var spec = GameTuning.FromOverrides(new System.Collections.Generic.Dictionary<string, double> { ["TruckTrailerLayout"] = layout }).Truck;
        var road = new VehicleRoadRoute([new(0, 0, 0), new(5, 0, 0), new(10, 0, 0)], [default, default, default]);
        var fleet = new VehicleSystem(null, _ => road) { Spec = spec };
        var truck = fleet.SpawnTransit([0, 1, 2]);
        fleet.Update(.1);
        var saved = fleet.Capture();
        foreach (var profile in new[] { saved.Physics.Geometry, saved.Vehicles[0].Rig.Profile })
            for (int i = 0; i < profile.Axles.Length; i++)
                if (profile.Axles[i].Unit > 0) profile.Axles[i] = profile.Axles[i] with { Steered = false };
        var restored = new VehicleSystem(null, _ => road);
        restored.Restore(saved, 3);
        foreach (var profile in new[] { restored.Spec.Geometry, restored.Vehicles[0].Kinematics.Profile }) {
            Assert.Equal(layout, profile.Trailers.Length);
            Assert.All(profile.Axles.Where(a => a.Unit > 0), a => Assert.Equal(steered, a.Steered));
        }
        Assert.Equal(truck.Kinematics.Units, restored.Vehicles[0].Kinematics.Units);
    }

    [Fact]
    public void PhysicalTruckTurnsAroundWithoutFlippingItsBodyAndRestoresTheSameWheelState()
    {
        var road = new VehicleRoadRoute([new(0, 0, 0), new(5, 0, 0), new(10, 0, 0)], [default, default, default]);
        var vehicle = new Vehicle(1, [0, 1, 2], .4, roadRoute: road, roadPhysics: false) { Spec = GameTuning.Default.Truck, CargoStopsEnabled = true };
        for (int i = 0; i < 300 && vehicle.RoutePosition < 2; i++) vehicle.Update(1d / 30);
        Assert.Equal(2, vehicle.RoutePosition); double yaw = vehicle.Kinematics.Units[0].Yaw;
        vehicle.Update(1d / 30);
        Assert.InRange(Math.Abs(VehicleKinematics.Wrap(vehicle.Kinematics.Units[0].Yaw - yaw)), 0, .01);
        Assert.False(vehicle.SteeringDriver.Reversing);
        var checkpoint = vehicle.Capture(); var copy = Vehicle.Restore(checkpoint, 3); copy.Spec = GameTuning.Default.Truck;
        for (int i = 0; i < 2400 && vehicle.RoutePosition < 4; i++) {
            var before = vehicle.Kinematics.Units[0];
            vehicle.Update(1d / 30); copy.Update(1d / 30);
            var after = vehicle.Kinematics.Units[0];
            Assert.True((after.Axle - before.Axle).Dot(PlanPoint.Forward(before.Yaw)) >= -1e-6);
            Assert.InRange(Math.Abs(VehicleKinematics.Wrap(after.Yaw - before.Yaw)), 0, .1);
        }
        Assert.Equal(4, vehicle.RoutePosition);
        Assert.True(Math.Cos(vehicle.Kinematics.Units[0].Yaw) < -.95);
        Assert.Equal(vehicle.RoutePosition, copy.RoutePosition);
        var rig = vehicle.Kinematics;
        Span<RigBox> boxes = stackalloc RigBox[5];
        Assert.Equal(2, vehicle.RoadBoxes(boxes));
        Assert.Equal(rig.Units[1].Yaw, Math.Atan2(boxes[1].Forward.Y, boxes[1].Forward.X), 6);
        Assert.Equal(vehicle.Kinematics.Capture(), copy.Kinematics.Capture(), RigStateComparer.Instance);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void PassiveTrailerConvergesToTheForestRoadCircularPath(double hitch)
    {
        var rig = new VehicleKinematics(Truck(hitch), default, 0);
        double steer = Math.Atan(4.0 / 20);
        rig = VehicleKinematics.Restore(rig.Capture() with { Steer = steer });
        for (int i = 0; i < 500; i++) Assert.True(rig.Advance(2, steer, 1));
        var centre = new PlanPoint(0, 20);
        double frontRadius = Math.Sqrt(20 * 20 + 4 * 4);
        double expected = ForestRoadSweptPath.RearRadius(frontRadius, 4, Math.Abs(hitch), 0, 8);
        Assert.InRange(Math.Abs((rig.Units[1].Axle - centre).Length - expected), 0, .002);
        var hitchAt = rig.Units[0].Axle + PlanPoint.Forward(rig.Units[0].Yaw) * hitch;
        Assert.InRange(Math.Abs((hitchAt - rig.Units[1].Axle).Length - 8), 0, 1e-10);
    }

    [Fact]
    public void AxleSteeringHasAckermannAnglesAndDifferentWheelRolls()
    {
        var rig = new VehicleKinematics(Truck(), default, 0);
        Assert.True(rig.Advance(2, .3, 1));
        var wheels = rig.Wheels();
        Assert.True(VehicleKinematics.Wrap(wheels[2].Yaw - rig.Units[0].Yaw) > VehicleKinematics.Wrap(wheels[3].Yaw - rig.Units[0].Yaw));
        Assert.NotEqual(wheels[0].Roll, wheels[1].Roll);
        Assert.Equal(rig.Units[0].Yaw, wheels[0].Yaw);
    }

    [Fact]
    public void EverySteeredWheelRespectsItsMechanicalLimitIncludingTheInsideWheel()
    {
        var profile = Truck() with { MaxSteer = .6 };
        var rig = new VehicleKinematics(profile, default, 0);
        Assert.True(rig.Advance(1, 2, 2));
        var wheels = rig.Wheels();
        Assert.InRange(Math.Abs(VehicleKinematics.Wrap(wheels[2].Yaw - rig.Units[0].Yaw)), .5999, .60000001);
        Assert.InRange(Math.Abs(VehicleKinematics.Wrap(wheels[3].Yaw - rig.Units[0].Yaw)), 0, .6);
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(2.2, 4.8)]
    public void ActiveJointMaintainsLengthsAndHasTheExpectedSteadyTurningRadius(double front, double rear)
    {
        var profile = new RigProfile(SteeringGeometry.Articulated, front, rear, .8, .4,
            [new("front", 0, 0, 2.5, .7), new("rear", 1, 0, 2.5, .7)], []);
        var rig = new VehicleKinematics(profile, default, 0);
        for (int i = 0; i < 10; i++) Assert.True(rig.Advance(1, .6, 1));
        var before = rig.Capture();
        double radius = (rear + front * Math.Cos(.6)) / Math.Sin(.6);
        var centre = before.Units[0].Axle + PlanPoint.Left(before.Units[0].Yaw) * radius;
        Assert.True(rig.Advance(1, .6, 10));
        Assert.InRange(Math.Abs((rig.Units[0].Axle - centre).Length - radius), 0, 1e-4);
        double rearRadius = (rig.Units[1].Axle - centre).Length;
        if (front == rear) Assert.InRange(Math.Abs(rearRadius - radius), 0, 1e-4);
        else Assert.True(rearRadius < radius);
        var state = rig.Capture();
        Assert.Equal(state, VehicleKinematics.Restore(state).Capture(), RigStateComparer.Instance);
    }

    [Fact]
    public void ReversingKeepsBodyHeadingAndWheelSteeringWithinHalfATurn()
    {
        var rig = new VehicleKinematics(Truck(), default, 0);
        Assert.True(rig.Advance(-1, 0, 1));
        Assert.Equal(0, rig.Units[0].Yaw);
        Assert.InRange(rig.Units[0].Axle.X, -1.00001, -.99999);
        foreach (var wheel in rig.Wheels(-1)) Assert.InRange(Math.Abs(wheel.Yaw), 0, 1e-10);
    }

    [Fact]
    public void SaveRestoreContinuesTheSameTrailerAndWheelTrajectoryAndRejectsBrokenHitches()
    {
        var first = new VehicleKinematics(Truck(-2), default, .2);
        Assert.True(first.Advance(2, .3, 2));
        var saved = first.Capture(); var second = VehicleKinematics.Restore(saved);
        Assert.True(first.Advance(2, -.2, 3)); Assert.True(second.Advance(2, -.2, 3));
        Assert.Equal(first.Capture(), second.Capture(), RigStateComparer.Instance);
        var broken = (RigUnitPose[])saved.Units.Clone(); broken[1] = broken[1] with { Axle = default };
        Assert.Throws<ArgumentException>(() => VehicleKinematics.Restore(saved with { Units = broken }));
        // Captures do not expose the running state's mutable arrays.
        saved.Units[0] = default;
        Assert.NotEqual(default, first.Units[0]);
    }

    [Fact]
    public void RenderInterpolationKeepsHitchesClosedAndDoesNotModifySimulationState()
    {
        var rig = new VehicleKinematics(Truck(-2), default, .1); var before = rig.Capture();
        rig.Advance(2, .3, 1); var state = rig.Capture();
        var visual = rig.Interpolated(before, .5);
        _ = VehicleKinematics.Restore(visual.Capture());
        Assert.Equal(state, rig.Capture(), RigStateComparer.Instance);
        Assert.NotEqual(rig.Units[0], visual.Units[0]);
    }

    private sealed class RigStateComparer : System.Collections.Generic.IEqualityComparer<RigState>
    {
        internal static readonly RigStateComparer Instance = new();
        public bool Equals(RigState? a, RigState? b) => a != null && b != null && a.Steer == b.Steer &&
            System.Linq.Enumerable.SequenceEqual(a.Units, b.Units) && System.Linq.Enumerable.SequenceEqual(a.Rolls, b.Rolls);
        public int GetHashCode(RigState value) => value.Steer.GetHashCode();
    }

    public static TheoryData<string, int, double> ConfiguredRigs => new() {
        { "TruckTrailerLayout=0", 0, 25 }, { "TruckTrailerLayout=1", 0, 25 }, { "TruckTrailerLayout=2", 0, 25 },
        { "TruckTrailerLayout=1;TruckRearAxles=1;TruckTrailerAxles=3;TruckTrailerLength=7.7;TruckHitchOffset=0.3", 0, 25 },
        { "ForwarderRearAxles=3", 1, 25 }, { "ProcessorSteeringModel=0", 2, 25 }, { "ProcessorSteeringModel=1;ProcessorFrontAxles=2;ProcessorRearAxles=2", 2, 25 },
    };

    /// <summary>The gameplay controller, not the textbook construction: pure pursuit with the same limits the fleet drives under.</summary>
    [Theory]
    [MemberData(nameof(ConfiguredRigs))]
    public void EveryConfiguredRigFollowsARoadBendWithClosedJointsAndNoBlockage(string overrides, int kind, double radius)
    {
        var tuning = GameTuning.FromOverrides(overrides.Split(';').Select(p => p.Split('=')).ToDictionary(p => p[0], p => double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)));
        var profile = kind == 0 ? VehicleGeometryProfiles.Truck(tuning) : VehicleGeometryProfiles.Machine(tuning, kind == 1 ? ForestMachineKind.Forwarder : ForestMachineKind.Harvester);
        var road = new StudyRoad(StudyManoeuvre.SCurve, radius, 30, 12);
        var driver = new RigPathFollower(new VehicleKinematics(profile, road.Sample(0).Point, 0));
        double position = 0; const double speed = 2, step = 1d / 30;
        for (int tick = 0; tick < 12000 && position < road.Length; tick++) {
            position = driver.Advance(s => road.Sample(s).Point, position, road.Length, 1, speed * step, step, manoeuvreRoom: 6);
            Assert.Null(driver.BlockedReason);
            Assert.InRange(Math.Abs(road.SignedOffset(driver.Rig.Units[0].Axle)), 0, 1.2);
            if (tick % 30 == 0) VehicleKinematics.Restore(driver.Rig.Capture());
        }
        Assert.Equal(road.Length, position, 3);
    }

    [Fact]
    public void RightTurnKeepsClearOfTheOpposingLaneAtThePreviousDock()
    {
        var road = new VehicleRoadRoute([new(0, 0, 0), new(5, 0, 0), new(10, 0, 0), new(10, -5, 0)],
            [default, default, default, default]);
        Assert.Equal(-WorldScale.LaneOffset, road.LaneSample(.5, 0).Y, 4);
        Assert.InRange(road.LaneSample(1, 0).Y, -WorldScale.LaneOffset, 0);
        Assert.Equal(road.Sample(1.5), road.LaneSample(1.5, 0));
    }

    [Fact]
    public void SingleLaneRoadKeepsTheTruckInTheMiddleAndTwoLaneRoadOnItsOwnSide()
    {
        var centres = new OpenTK.Mathematics.Vector3[13];
        for (int i = 0; i < centres.Length; i++) centres[i] = new(5 * i, 0, 0);
        var wide = new VehicleRoadRoute(centres, new OpenTK.Mathematics.Vector2[13]);
        var narrow = new VehicleRoadRoute(centres, new OpenTK.Mathematics.Vector2[13]) { SingleLane = Enumerable.Repeat(true, 13).ToArray() };
        Assert.Equal(-1.8f * WorldScale.MetresToWorld, wide.LaneSample(6, 0).Y, 3);
        Assert.Equal(0, narrow.LaneSample(6, 0).Y, 3);
        // Other traffic sends it to its own side, and so does the bay at the end of its way.
        Assert.Equal(-1.8f * WorldScale.MetresToWorld, narrow.LaneSample(6, 0, meeting: 1).Y, 3);
        Assert.Equal(-1.8f * WorldScale.MetresToWorld, narrow.LaneSample(1, 0).Y, 3);
        // Going round a standing machine takes it to the other side.
        Assert.Equal(1.8f * WorldScale.MetresToWorld, narrow.LaneSample(6, 0, 1).Y, 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ShortTurnIntoSingleLaneCentresTheRigBeforeTheTrailerEnters(int side)
    {
        var route = new VehicleRoadRoute([new(0,0,0),new(5,0,0),new(10,0,0),new(10,5*side,0),new(10,10*side,0)],
            new OpenTK.Mathematics.Vector2[5]) { SingleLane = [false,false,true,true,true] };
        foreach (var t in new[]{1.5, 2, 2.5}) {
            Assert.Equal(route.Sample(t), route.LaneSample(t, 0));
            Assert.Equal(route.Sample(t), route.LaneSample(t, 1));
            Assert.InRange((route.Sample(t) - route.LaneBehind(t + .55, .55)).Length, 0, .00001f);
        }
    }
}
