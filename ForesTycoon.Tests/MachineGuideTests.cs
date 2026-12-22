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
    [InlineData(1)]
    [InlineData(0)]
    public void AMachineBendsThroughTheCurveAndShuttlesBackWithoutJumping(int machine)
    {
        var profile = VehicleGeometryProfiles.Machine(GameTuning.Default, (ForestMachineKind)machine);
        var way = Bend.Concat(Bend.Reverse().Skip(1)).ToArray();
        var driver = new RigPathFollower(new VehicleKinematics(profile, way[0], 0));
        double largest = 0, reach = profile.Steering == SteeringGeometry.Articulated ? (profile.FrontLength + profile.RearLength) / 12.5 : 0;
        for (double at = .004; at <= way.Length - 1; at += .004) {
            var units = driver.Rig.Units.ToArray();
            var (point, yaw) = MachineGuide.Sample(i => way[i], way.Length, at);
            bool reverse = driver.Reversing(yaw);
            if (reverse) (point, yaw) = MachineGuide.Sample(i => way[i], way.Length, at + reach);
            driver.Rig.Follow(point, yaw, reverse, .075, 1d / 30);
            for (int i = 0; i < units.Length; i++) {
                Assert.InRange((driver.Rig.Units[i].Axle - units[i].Axle).Length, 0, .2);
                Assert.InRange(Math.Abs(VehicleKinematics.Wrap(driver.Rig.Units[i].Yaw - units[i].Yaw)), 0, .06);
            }
            largest = Math.Max(largest, Math.Abs(driver.Rig.Steer));
            VehicleKinematics.Restore(driver.Rig.Capture());
        }
        Assert.InRange(largest, .2, profile.EquivalentSteerLimit + 1e-9);
        Assert.InRange((driver.Rig.Units[0].Axle - way[^1]).Length, 0, .3);
        Assert.InRange(Math.Abs(driver.Rig.Units[0].Yaw), 0, .1); // came home in reverse, still facing out
    }

    [Fact]
    public void SettlingTurnsAtItsRateAndEndsExactlyInPlace()
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Machine(GameTuning.Default, ForestMachineKind.Harvester), default, 0);
        int steps = 0;
        while (!rig.Settle(new(1, 1), 2, .1, .05)) { Assert.InRange(rig.Units[0].Yaw, 0, 2); Assert.True(++steps < 100); }
        Assert.Equal(39, steps);
        Assert.Equal(new PlanPoint(1, 1), rig.Units[0].Axle); Assert.Equal(2, rig.Units[0].Yaw, 9);
    }
}
