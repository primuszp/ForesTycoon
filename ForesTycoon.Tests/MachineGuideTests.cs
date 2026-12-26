namespace ForesTycoon.Tests;

public sealed class MachineGuideTests
{
    static readonly PlanPoint[] Bend = [new(0, 0), new(12.5, 0), new(25, 0), new(25, 12.5), new(25, 25), new(37.5, 25), new(50, 25)];

    [Fact]
    public void TheGuideRunsThroughEveryBendWithoutAKinkOrAJump()
    {
        var before = MachineGuide.Sample(i => Bend[i], Bend.Length, 0);
        for (double at = .01; at <= Bend.Length - 1; at += .01) {
            var now = MachineGuide.Sample(i => Bend[i], Bend.Length, at);
            Assert.InRange((now.Point - before.Point).Length, .05, .13);
            Assert.InRange(Math.Abs(VehicleKinematics.Wrap(now.Yaw - before.Yaw)), 0, .03);
            before = now;
        }
        Assert.Equal(Bend[^1].X, before.Point.X, 1); Assert.Equal(Bend[^1].Y, before.Point.Y, 6);
    }

    [Theory]
    [InlineData(8, 16)]
    [InlineData(16, 8)]
    [InlineData(12.5, 12.5)]
    public void TheSameArcMeetsOnBothSidesOfAShortenedLandingLink(double approach, double exit)
    {
        PlanPoint[] path = [new(-approach, 0), new(0, 0), new(0, exit)];
        var before = MachineGuide.Sample(i => path[i], path.Length, 1 - 1e-6, 7, i => i == 1);
        var after = MachineGuide.Sample(i => path[i], path.Length, 1 + 1e-6, 7, i => i == 1);
        Assert.InRange((after.Point - before.Point).Length, 0, .0001);
        Assert.Equal(Math.PI / 4, before.Yaw, 4);
        Assert.Equal(before.Yaw, after.Yaw, 4);
    }

    // Sideways travel of the leading frame in one step, metres: a wheel rolls along its heading and nowhere else.
    [Fact]
    public void BothBogiesMustBeLinedUpToWorkWithoutAnotherParkingPass()
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Forwarder), default, 0);
        var original = rig.Capture();
        Assert.True(rig.BesideLanding(new(.03, .04), 0));
        Assert.False(rig.BesideLanding(default, .08));
        Assert.False(rig.BesideLanding(new(.12, 0), 0));
        Assert.Equal(original.Units, rig.Capture().Units);
    }

    static double Slip(RigUnitPose before, RigUnitPose now) =>
        Math.Abs((now.Axle - before.Axle).Dot(PlanPoint.Left(before.Yaw + VehicleKinematics.Wrap(now.Yaw - before.Yaw) * .5)));
    static double Forwards(RigUnitPose before, RigUnitPose now) =>
        (now.Axle - before.Axle).Dot(PlanPoint.Forward(before.Yaw + VehicleKinematics.Wrap(now.Yaw - before.Yaw) * .5));

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void AMachineRollsThroughTheCurveAndReturnsWithoutSliding(int machine)
    {
        var profile = VehicleGeometryProfiles.Machine(GameTuning.Default, (ForestMachineKind)machine);
        var way = Bend.Concat(Bend.Reverse().Skip(1)).ToArray();
        var rig = new VehicleKinematics(profile, way[0], 0);
        double largest = 0;
        for (double at = .004; at <= way.Length - 1 + 1; at += .004) {
            var before = rig.Units[0];
            double steer = rig.Steer;
            RigUnitPose? rear = rig.Units.Count > 1 ? rig.Units[1] : null;
            var (point, yaw) = MachineGuide.Sample(i => way[i], way.Length, Math.Min(at, way.Length - 1));
            rig.Follow(point, yaw, .075, 1d / 30);
            var now = rig.Units[0];
            Assert.InRange(Math.Abs(rig.Steer - steer), 0, profile.SteerRate / 30 + 1e-8);
            if (rear is {} r) {
                Assert.InRange(Slip(r, rig.Units[1]), 0, .002);
                Assert.InRange((rig.Units[1].Axle - r.Axle).Length, 0, .12);
            }
            Assert.InRange(Slip(before, now), 0, .002);
            double sign = at > Bend.Length - 1 + .001 ? -1 : 1;
            Assert.InRange(sign * Forwards(before, now), -1e-9, .08);
            Assert.InRange(Math.Abs(VehicleKinematics.Wrap(now.Yaw - before.Yaw)), 0, .06);
            largest = Math.Max(largest, Math.Abs(rig.Steer));
            VehicleKinematics.Restore(rig.Capture());
        }
        Assert.InRange(largest, .2, profile.EquivalentSteerLimit + 1e-9);
        Assert.InRange((rig.Units[0].Axle - way[^1]).Length, 0, .5);
        Assert.InRange(Math.Abs(VehicleKinematics.Wrap(rig.Units[0].Yaw)), 0, .1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ParkingCannotTurnTighterThanTheInsideWheelAllows(int direction)
    {
        var profile = VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Harvester);
        var rig = new VehicleKinematics(profile, default, 0);
        rig.Roll(direction, 1, 1);
        Assert.InRange(Math.Abs(rig.Units[0].Yaw), 0.001, 1 / profile.MinimumRadius + 1e-9);
    }

    [Theory]
    [InlineData(1, 6, 3, 2)]     // ahead and to the side, facing another way
    [InlineData(0, 1, 1, 2)]     // right beside it: no room to steer in
    [InlineData(0, 0, 0, .6)]    // on the spot, askew
    [InlineData(1, 0, 0, Math.PI)]
    [InlineData(1, -8, 1, 0)]    // behind it
    public void ParkingRollsIntoPlaceWithoutSlidingAndEndsExactlyThere(int machine, double x, double y, double yaw)
    {
        var driver = new RigPathFollower(new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, (ForestMachineKind)machine), default, 0));
        var place = new PlanPoint(x, y);
        int steps = 0; double slid = 0;
        while (true) {
            var before = driver.Rig.Units[0];
            double joint = driver.Rig.Steer;
            bool there = driver.Park(place, yaw, .1, .05, 1d / 30);
            var now = driver.Rig.Units[0];
            if (machine == 1) {
                double distance = (now.Axle - before.Axle).Length;
                Assert.InRange(distance, 0, .10001);
                Assert.InRange(Math.Abs(VehicleKinematics.Wrap(now.Yaw - before.Yaw)), 0, .5 * distance + 1e-8);
                Assert.InRange(Math.Abs(driver.Rig.Steer - joint), 0, driver.Rig.Profile.SteerRate / 30 + 1e-8);
            }
            slid += Slip(before, now);
            if (there) break;
            Assert.True(++steps < 2000);
        }
        // Lined up within a hand's breadth it creeps straight in; up to there the wheels roll.
        Assert.InRange(slid, 0, .2);
        Assert.Equal(place, driver.Rig.Units[0].Axle); Assert.Equal(yaw, driver.Rig.Units[0].Yaw, 9);
        Assert.Equal(0, driver.Capture().DriveGear);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ActualSteeringRateLimitsTheFirstArcAndTheFrontWheelTravel(int direction)
    {
        var profile = VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Harvester);
        var rig = new VehicleKinematics(profile, default, 0);
        const double dt = 1d / 30;
        var before = rig.Wheels();
        rig.Roll(direction * .1, direction, dt);
        Assert.InRange(Math.Abs(rig.Units[0].Yaw), 1e-8, .1 * Math.Tan(profile.SteerRate * dt) / profile.FrontLength);
        var wheels = rig.Wheels();
        for (int i = 0; i < wheels.Length; i++) {
            double length = (wheels[i].Position - before[i].Position).Length;
            Assert.InRange(Math.Abs(wheels[i].Roll * profile.Axles[i / 2].Radius - direction * length), 0, .0001);
        }
    }

    [Fact]
    public void AStoppedForwarderCannotPivotEitherBogieEvenAtFullLock()
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Forwarder), default, 0);
        rig.Advance(-1, .4, 1);
        var before = rig.Capture();
        rig.Advance(0, -rig.Profile.MaxSteer, 3);
        rig.Follow(new(-30, 0), Math.PI, 0, 1);
        Assert.Equal(before.Units, rig.Units.ToArray());
        Assert.Equal(before.Rolls, rig.Capture().Rolls);
        Assert.Equal(before.Steer, rig.Steer);
    }

    [Fact]
    public void TheLastStepOfSettlingEndsExactlyInPlace()
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Harvester), default, 0);
        int steps = 0;
        while (!rig.Settle(new(.3, .1), .1, .1, .05)) Assert.True(++steps < 100);
        Assert.Equal(new PlanPoint(.3, .1), rig.Units[0].Axle); Assert.Equal(.1, rig.Units[0].Yaw, 9);
    }
}
