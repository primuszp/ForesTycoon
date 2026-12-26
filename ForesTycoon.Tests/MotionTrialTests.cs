using ForesTycoon.Editor;
using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class MotionTrialTests
{
    public static TheoryData<int, string> Every()
    {
        var all = new TheoryData<int, string>();
        foreach (int kind in new[] { MotionTrial.Truck, MotionTrial.Forwarder, MotionTrial.Harvester, MotionTrial.Train })
            foreach (var motion in MotionTrial.Motions(kind)) all.Add(kind, motion.ToString());
        return all;
    }

    [Theory, MemberData(nameof(Every))]
    public void EveryMotionRunsUnderTheShippedRulesWithoutAWarning(int kind, string motion)
    {
        using var shipped = new MotionRules(RuleProject.CreateDefault());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var trial = new MotionTrial(kind, Enum.Parse<TrialMotion>(motion), shipped);
        Assert.True(trial.Duration is > .5 and < MotionTrial.Longest, $"{trial.Duration:0.0} s, {clock.ElapsedMilliseconds} ms");
        Assert.Empty(trial.Warnings);
        Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
        Console.WriteLine($"{kind} {motion}: {trial.Duration:0.0} s, built in {clock.ElapsedMilliseconds} ms, steering {trial.Steering.DefaultIfEmpty().Min():0}..{trial.Steering.DefaultIfEmpty().Max():0}");
    }

    [Theory]
    [InlineData(3, 4)]
    [InlineData(5, 4)]
    [InlineData(6, 8)]
    [InlineData(7, 4)]
    [InlineData(8, 6)]
    public void ServiceAndWorkVehiclesUseThePlayingWorldOnTheEditorSCurve(int kind, int minimumContacts)
    {
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(kind, TrialMotion.SCurve, rules);
        Assert.InRange(trial.Duration, .5, MotionTrial.Longest - .1);
        trial.Seek(.5 * trial.Duration);
        var rig = trial.Rig;
        Assert.NotNull(rig);
        Assert.True(rig.Wheels().Length >= minimumContacts);
        Assert.Contains(trial.Steering, a => Math.Abs(a) > 2);
        var pose = rig.Units[0];
        trial.Seek(0);
        trial.Seek(.5 * trial.Duration);
        Assert.Equal(pose, trial.Rig.Units[0]);
        trial.Seek(trial.Duration);
        Assert.NotNull(trial.Rig);
        if (kind is MotionTrial.FireEngine or MotionTrial.Car)
            Assert.DoesNotContain(trial.Warnings, warning => warning.Text.Contains("lefut"));
    }

    [Fact]
    public void EmptyTrainRunsBackFromTheMillThroughTheSwitch()
    {
        using var shipped = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Train, TrialMotion.Switch, shipped, loaded: false);
        var line = trial.World.Logistics.Railways.Last();
        Assert.Equal(line.Tiles.Length - 1, line.Position);
        trial.Seek(trial.Duration / 2);
        Assert.InRange(line.Position, .1, line.Tiles.Length - 1.1);
        trial.Seek(trial.Duration);
        Assert.Equal(0, line.Position);
        Assert.Equal(0, line.Cargo);
    }

    [Fact]
    public void TheMeetingTrialRunsTwoRigsThroughTheSameBends()
    {
        using var rules = new MotionRules(RuleProject.CreateDefault());
        Assert.Contains(TrialMotion.Meeting, MotionTrial.Motions(MotionTrial.Truck));
        using var trial = new MotionTrial(MotionTrial.Truck, TrialMotion.Meeting, rules);
        var trucks = trial.World.Logistics.Vehicles.Vehicles;
        Assert.Equal(2, trucks.Count);
        Span<RigBox> left = stackalloc RigBox[5], right = stackalloc RigBox[5];
        while (trial.Time < trial.Duration) {
            trial.Advance(MotionTrial.Step);
            Assert.False(RigBox.Touch(left[..trucks[0].RoadBoxes(left)], right[..trucks[1].RoadBoxes(right)]),
                $"Contact at {trial.Time:F2} s");
        }
        Assert.Equal(trucks[0].Route, trucks[1].Route.Reverse());
        Assert.True(trucks[0].CargoAmount > 0 && trucks[1].CargoAmount == 0);
        Assert.All(trucks, t => Assert.True(t.TransitArrived));
        Assert.Empty(trial.Warnings);
    }

    [Theory]
    [InlineData(MotionTrial.Harvester)]
    [InlineData(MotionTrial.FireEngine)]
    [InlineData(MotionTrial.Forwarder)]
    [InlineData(MotionTrial.Skidder)]
    public void StockMachinesLeaveSteeringReserveThroughTheSCurve(int kind)
    {
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(kind, TrialMotion.SCurve, rules);
        double peak = trial.Steering.Max(x => Math.Abs(x));
        Assert.True(peak < trial.SteeringLimit * .99, $"peak {peak:F2}°, limit {trial.SteeringLimit:F2}°");
        Assert.Empty(trial.Warnings);
    }

    [Fact]
    public void GoingBackShowsTheSameMomentAgain()
    {
        using var shipped = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Forwarder, TrialMotion.SCurve, shipped);
        var clock = System.Diagnostics.Stopwatch.StartNew(); trial.Seek(4); var first = trial.Rig.Capture();
        clock.Restart(); trial.Seek(9); Assert.NotEqual(first.Units[0], trial.Rig.Units[0]);
        trial.Seek(4);
        Assert.InRange(clock.ElapsedMilliseconds, 0, 1000);
        Assert.Equal(first.Units, trial.Rig.Capture().Units); Assert.Equal(first.Rolls, trial.Rig.Capture().Rolls);
    }

    [Fact]
    public void ARuleChangesTheMotionAndATooStiffJointIsReported()
    {
        var project = RuleProject.CreateDefault();
        using var shipped = new MotionRules(project);
        project.Tuning["ForwarderSpeed"] = 2 * GameTuning.Default[Tune.ForwarderSpeed];
        project.Tuning["ForwarderMaxSteer"] = GameTuning.Specs[(int)Tune.ForwarderMaxSteer].Min;
        using var before = new MotionTrial(MotionTrial.Forwarder, TrialMotion.Curve, shipped, loaded: false);
        using var after = new MotionTrial(MotionTrial.Forwarder, TrialMotion.Curve, shipped, loaded: false, GameTuning.FromOverrides(project.Tuning));
        Assert.InRange(after.Duration, before.Duration * .4, before.Duration * .65);
        Assert.Contains(after.Warnings, w => w.Text.Contains("végállásán"));
    }
}
