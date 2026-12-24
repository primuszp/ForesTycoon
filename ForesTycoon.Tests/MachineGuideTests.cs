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

    // Sideways travel of the leading frame in one step, metres: a wheel rolls along its heading and nowhere else.
    static double Slip(RigUnitPose before, RigUnitPose now) =>
        Math.Abs((now.Axle - before.Axle).Dot(PlanPoint.Left(before.Yaw + VehicleKinematics.Wrap(now.Yaw - before.Yaw) * .5)));
    static double Forwards(RigUnitPose before, RigUnitPose now) =>
        (now.Axle - before.Axle).Dot(PlanPoint.Forward(before.Yaw + VehicleKinematics.Wrap(now.Yaw - before.Yaw) * .5));

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void AMachineRollsThroughTheCurveAndComesBackForwardsWithoutSliding(int machine)
    {
        var profile = VehicleGeometryProfiles.Machine(GameTuning.Default, (ForestMachineKind)machine);
        var way = Bend.Concat(Bend.Reverse().Skip(1)).ToArray();
        var rig = new VehicleKinematics(profile, way[0], 0);
        double largest = 0; int turnedRound = 0; string flips = "";
        for (double at = .004; at <= way.Length - 1 + 1; at += .004) {
            var before = rig.Units[0];
            var (point, yaw) = MachineGuide.Sample(i => way[i], way.Length, Math.Min(at, way.Length - 1));
            rig.Follow(point, yaw, .075, 1d / 30);
            var now = rig.Units[0];
            // Turning round on the spot is the game's one licence; every other step rolls.
            if (Math.Abs(VehicleKinematics.Wrap(now.Yaw - before.Yaw)) > 1) { turnedRound++; flips += $" {at:F2}"; continue; }
            Assert.InRange(Slip(before, now), 0, .002);
            Assert.InRange(Forwards(before, now), -1e-9, .08);
            Assert.InRange(Math.Abs(VehicleKinematics.Wrap(now.Yaw - before.Yaw)), 0, .06);
            largest = Math.Max(largest, Math.Abs(rig.Steer));
            VehicleKinematics.Restore(rig.Capture());
        }
        Assert.True(turnedRound == 1, "turned round at" + flips);
        Assert.InRange(largest, .2, profile.EquivalentSteerLimit + 1e-9);
        Assert.InRange((rig.Units[0].Axle - way[^1]).Length, 0, .5);
        Assert.InRange(Math.Abs(VehicleKinematics.Wrap(rig.Units[0].Yaw - Math.PI)), 0, .1); // came home forwards, facing in
    }

    [Theory]
    [InlineData(1, 6, 3, 2)]     // ahead and to the side, facing another way
    [InlineData(0, 1, 1, 2)]     // right beside it: no room to steer in
    [InlineData(0, 0, 0, .6)]    // on the spot, askew
    [InlineData(1, -8, 1, 0)]    // behind it
    public void ParkingRollsIntoPlaceWithoutSlidingAndEndsExactlyThere(int machine, double x, double y, double yaw)
    {
        var driver = new RigPathFollower(new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, (ForestMachineKind)machine), default, 0));
        var place = new PlanPoint(x, y);
        int steps = 0; double slid = 0;
        while (true) {
            var before = driver.Rig.Units[0];
            bool there = driver.Park(place, yaw, .1, .05, 1d / 30);
            var now = driver.Rig.Units[0];
            if (Math.Abs(VehicleKinematics.Wrap(now.Yaw - before.Yaw)) < 1) slid += Slip(before, now);
            if (there) break;
            Assert.True(++steps < 2000);
        }
        // Lined up within a hand's breadth it creeps straight in; up to there the wheels roll.
        Assert.InRange(slid, 0, .2);
        Assert.Equal(place, driver.Rig.Units[0].Axle); Assert.Equal(yaw, driver.Rig.Units[0].Yaw, 9);
        Assert.Equal(0, driver.Capture().DriveGear);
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
