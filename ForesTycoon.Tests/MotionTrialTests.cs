using ForesTycoon.Editor;
using ForesTycoon.Rules;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class MotionTrialTests
{
    public static TheoryData<int, string> Every()
    {
        var all = new TheoryData<int, string>();
        for (int kind = MotionTrial.Truck; kind <= MotionTrial.Tipper; kind++)
            foreach (var motion in MotionTrial.Motions(kind)) all.Add(kind, motion.ToString());
        return all;
    }

    [Theory]
    [InlineData(.25)]
    [InlineData(.50)]
    public void HarvesterAndWorkSiteStayInFrameDuringBundleDropAndRewind(double share)
    {
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Harvester, TrialMotion.Unloading, rules);
        trial.Seek(share * trial.Duration);
        var focus = trial.Focus;
        var machine = trial.World.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        Assert.True(trial.World.Map.TryGetTileCenter(machine.Target.Tile, out var stack));
        Assert.True((stack.Xy - focus.Xy).Length < 4.5);
        foreach (var unit in trial.Rig.Units) {
            var axle = new OpenTK.Mathematics.Vector2((float)unit.Axle.X, (float)unit.Axle.Y) * WorldScale.MetresToWorld;
            Assert.True((axle - focus.Xy).Length < 4.5);
        }
        trial.Seek(trial.Duration);
        trial.Seek(share * trial.Duration);
        Assert.Equal(focus, trial.Focus);
    }

    [Theory, MemberData(nameof(Every))]
    public void EveryMotionRunsUnderTheShippedRulesWithoutAWarning(int kind, string motion)
    {
        using var shipped = new MotionRules(RuleProject.CreateDefault());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var trial = new MotionTrial(kind, Enum.Parse<TrialMotion>(motion), shipped);
        Assert.True(trial.Duration > .5 && trial.Duration < MotionTrial.LongestOf(kind), $"{trial.Duration:0.0} s, {clock.ElapsedMilliseconds} ms");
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

    [Theory]
    [InlineData("Following")]
    [InlineData("Braking")]
    [InlineData("Breakdown")]
    [InlineData("BlockedExit")]
    [InlineData("SingleTrack")]
    [InlineData("PassingPlace")]
    [InlineData("Crossing")]
    [InlineData("MixedConvoy")]
    public void TrafficTrialsShowARealEncounterAndClearTheRoad(string name)
    {
        Assert.Contains(name, MotionTrial.Motions(MotionTrial.Truck).Select(m => m.ToString()));
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Truck, Enum.Parse<TrialMotion>(name), rules);
        var trucks = trial.World.VehicleState.Vehicles;
        var driver = trucks[0];
        bool stopped = false, moving = false, broken = false, closed = false, slowed = false, queue = false;
        double? meeting = null;
        Span<RigBox> left = stackalloc RigBox[5], right = stackalloc RigBox[5];
        while (trial.Time < trial.Duration) {
            double before = driver.CurrentSpeed;
            trial.Advance(MotionTrial.Step);
            moving |= driver.CurrentSpeed > .05;
            slowed |= moving && driver.CurrentSpeed < before && driver.RoutePosition < driver.Route.Length - 3;
            stopped |= driver.TrafficWait > 0;
            closed |= trial.World.Logistics.CrossingClosed(118);
            if (trucks.Count < 2) continue;
            var other = trucks[1];
            broken |= other.Broken;
            queue |= other.TrafficWait > 0 && driver.Leader?.Id == other.Id;
            Assert.False(RigBox.Touch(left[..driver.RoadBoxes(left)], right[..other.RoadBoxes(right)]),
                $"Contact at {trial.Time:F2} s");
            if (driver.RoutePosition + other.RoutePosition >= driver.Route.Length - 1) meeting ??= driver.RoutePosition;
        }
        Assert.All(trucks, t => Assert.True(t.TransitArrived, $"{t.Id} at {t.RoutePosition:F2} / {t.Route.Length - 1} {t.TrafficReason}"));
        if (name is "PassingPlace" or "SingleTrack") Assert.InRange(meeting ?? -1, 3.5, 9.5);
        if (name == "Crossing") Assert.True(closed && stopped);
        if (name is "Breakdown" or "BlockedExit") Assert.True(broken);
        if (name == "Braking") Assert.True(slowed && stopped && queue, $"slow={slowed}, stop={stopped}, queue={queue}");
        if (name == "MixedConvoy") Assert.Contains(trial.World.Logistics.Machines, m => m.PathPosition > 0);
        trial.Seek(1);
        var position = trial.World.VehicleState.Vehicles[0].RoutePosition;
        trial.Seek(0);
        trial.Seek(1);
        Assert.Equal(position, trial.World.VehicleState.Vehicles[0].RoutePosition);
    }

    [Fact]
    public void FollowingKeepsBothTrucksInViewAndMeasuresTheGap()
    {
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Truck, TrialMotion.Following, rules);
        trial.Seek(.5 * trial.Duration);
        Assert.True(trial.Driver.Leader is { Gap: > 0, DesiredGap: > 0 }, $"{trial.Driver.RoutePosition} {trial.Driver.TrafficReason} {trial.Other.RoutePosition} {trial.Driver.Leader}");
        foreach (var truck in trial.World.VehicleState.Vehicles) {
            var axle = truck.Kinematics.Units[0].Axle;
            var at = new OpenTK.Mathematics.Vector2((float)axle.X, (float)axle.Y) * WorldScale.MetresToWorld;
            Assert.InRange((trial.Focus.Xy - at).Length, 0, 9);
        }
    }

    [Fact]
    public void FollowingControlsUseTheSameTuningAsTheDriver()
    {
        var controls = VehicleGeometryView.MotionNumbers(MotionTrial.Truck, TrialMotion.Following);
        Assert.Contains(Tune.StandstillGap, controls);
        Assert.Contains(Tune.FollowingTime, controls);
        Assert.Contains(Tune.ComfortableBraking, controls);
    }

    [Fact]
    public void DepotTrialFollowsTheTruckIntoItsBay()
    {
        Assert.Contains("Parking", MotionTrial.Motions(MotionTrial.Truck).Select(m => m.ToString()));
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Truck, Enum.Parse<TrialMotion>("Parking"), rules);
        trial.Seek(trial.Duration / 2);
        Assert.True(trial.World.Logistics.Trucks[0].Parking);
        trial.Seek(trial.Duration);
        Assert.Equal(TruckPhase.Parked, trial.World.Logistics.Trucks[0].Phase);
    }

    [Theory]
    [InlineData("Bulk", "Kaolin")]
    [InlineData("Tank", "Chemicals")]
    public void ATrainCarriesTheRightFreightForItsWagon(string motion, string goods)
    {
        Assert.Contains(motion, MotionTrial.Motions(MotionTrial.Train).Select(m => m.ToString()));
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Train, Enum.Parse<TrialMotion>(motion), rules);
        trial.Seek(trial.Duration / 2);
        var line = Assert.Single(trial.World.Logistics.Railways);
        Assert.Equal(Enum.Parse<IndustrySupply>(goods), line.Supply);
        Assert.True(line.Cargo > 0 && line.Position > 0);
        trial.Seek(trial.Duration);
        Assert.True(line.Returning);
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

    // On a single-lane dirt road both draw over to the edge and drive on: nobody waits at the far end.
    [Fact]
    public void TwoTrucksPassEachOtherOnADirtRoadWithoutStopping()
    {
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Truck, TrialMotion.SingleTrack, rules);
        var trucks = trial.World.Logistics.Vehicles.Vehicles;
        Span<RigBox> left = stackalloc RigBox[5], right = stackalloc RigBox[5];
        while (trial.Time < trial.Duration) {
            trial.Advance(MotionTrial.Step);
            Assert.False(RigBox.Touch(left[..trucks[0].RoadBoxes(left)], right[..trucks[1].RoadBoxes(right)]), $"Contact at {trial.Time:F2} s");
            Assert.All(trucks, t => Assert.True(t.TransitArrived || t.RoutePosition < 1 || t.CurrentSpeed > 0, $"{t.TrafficReason} at {t.RoutePosition:F1}"));
        }
        Assert.All(trucks, t => Assert.True(t.TransitArrived));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSkidderTrialShowsTheCrewAtWork(bool loading)
    {
        var motion = loading ? TrialMotion.Loading : TrialMotion.Unloading;
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Skidder, motion, rules);
        var logistics = trial.World.Logistics; var machine = logistics.Machines.Single(m => m.Skidder);
        Assert.Equal(motion == TrialMotion.Loading ? SkidderPhase.Choke : SkidderPhase.Unhook, machine.Crew.Phase);
        bool full = machine.Cargo > 0; float stacked = logistics.Stacks.Sum(s => s.Volume);
        var tasks = new HashSet<CrewTask>();
        while (trial.Time < trial.Duration) { trial.Advance(MotionTrial.Step); foreach (var man in machine.Crew.Members) tasks.Add(man.Task); }
        Assert.True(trial.Duration < MotionTrial.LongestOf(MotionTrial.Skidder), $"{trial.Duration:0} s");
        Assert.Equal(motion == TrialMotion.Unloading, full);
        if (motion == TrialMotion.Loading) { Assert.True(machine.Cargo > 0); Assert.Contains(CrewTask.Choke, tasks); }
        else { Assert.Contains(CrewTask.Buck, tasks); Assert.True(logistics.Stacks.Sum(s => s.Volume) > stacked); }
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
