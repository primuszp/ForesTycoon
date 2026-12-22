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
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var trial = new MotionTrial(kind, Enum.Parse<TrialMotion>(motion), RuleProject.CreateDefault());
        Assert.True(trial.Duration is > .5 and < MotionTrial.Longest, $"{trial.Duration:0.0} s, {clock.ElapsedMilliseconds} ms");
        Assert.True(trial.Warnings.Count == 0, string.Join(" | ", trial.Warnings));
        Assert.True(clock.Elapsed.TotalSeconds < 8, clock.Elapsed.ToString());
        Console.WriteLine($"{kind} {motion}: {trial.Duration:0.0} s, built in {clock.ElapsedMilliseconds} ms, steering {trial.Steering.DefaultIfEmpty().Min():0}..{trial.Steering.DefaultIfEmpty().Max():0}");
    }

    [Fact]
    public void GoingBackShowsTheSameMomentAgain()
    {
        using var trial = new MotionTrial(MotionTrial.Forwarder, TrialMotion.SCurve, RuleProject.CreateDefault());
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
        project.Tuning["ForwarderSpeed"] = 2 * GameTuning.Default[Tune.ForwarderSpeed];
        project.Tuning["ForwarderMaxSteer"] = GameTuning.Specs[(int)Tune.ForwarderMaxSteer].Min;
        using var before = new MotionTrial(MotionTrial.Forwarder, TrialMotion.Curve, RuleProject.CreateDefault(), loaded: false);
        using var after = new MotionTrial(MotionTrial.Forwarder, TrialMotion.Curve, project, loaded: false);
        Assert.InRange(after.Duration, before.Duration * .4, before.Duration * .65);
        Assert.Contains(after.Warnings, w => w.Text.Contains("végállásán"));
    }
}
