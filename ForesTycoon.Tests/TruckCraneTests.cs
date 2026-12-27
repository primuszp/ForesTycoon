using ForesTycoon.Editor;
using ForesTycoon.Rules;
using OpenTK.Mathematics;

namespace ForesTycoon.Tests;

[SpeciesBook]
public class TruckCraneTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TrailerUsesItsOwnLogsAndOnlyRigidTrucksLiftBundles(bool loading)
    {
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Truck, loading ? TrialMotion.Loading : TrialMotion.Unloading, rules);
        using var model = VehicleRenderer.LoadModel(TruckParts.From(PresentationProfile.Default));
        if (model.Geometry.Articulated) {
            trial.Seek(trial.Duration / 2);
            var truck = trial.World.Logistics.Trucks[0].Vehicle;
            var load = trial.World.Logistics.Inventory.Trucks[truck.Id];
            Assert.InRange(load.Fill, .45f, .55f);
            Assert.Equal(load.Fill, VehicleRenderer.TrailerFill(model, load));
            Assert.False(load.Yard);
            return;
        }
        using var crane = new TruckCrane();
        var vehicle = trial.World.Logistics.Trucks[0].Vehicle;
        var map = trial.World.Map;
        float scale = model.Geometry.DisplayScale(vehicle.SavedBody);
        Matrix4 frame;
        if (vehicle.Kinematics != null) {
            var frames = RigRenderer.TruckFrames(vehicle.Kinematics, model, map, scale, vehicle.Spec.ModelBinding);
            frame = frames.HasTrailer ? frames.Trailer : frames.Tractor;
        } else {
            vehicle.RoadRoute.GetPose(vehicle.RoutePosition, out var centre, out var forward, out var left,
                out var up, model.Wheelbase * scale, model.AxleMidpoint * scale);
            frame = Matrix4.CreateScale(scale) * new Matrix4(new(forward, 0), new(left, 0), new(up, 0), new(centre, 1));
        }

        int grabs = 0;
        TruckCranePose previous = default;
        bool installed = MachineModelFile.Load("forwarder", PresentationProfile.Default) != null;
        for (int i = 0; i < trial.Duration / MotionTrial.Step; i++) {
            trial.Seek(i * MotionTrial.Step);
            var load = trial.World.Logistics.Inventory.Trucks[vehicle.Id];
            var lift = TruckCranePose.Sample(model.Geometry.Cargo, frame, map, load);
            crane.Pose(lift);
            if (installed) Assert.InRange(crane.ContactError, 0, .003f);
            if (lift.Held > 0) {
                if (previous.Held == 0) grabs++;
                Assert.Equal(lift.PerLift, lift.Held);
                var grip = lift.Grip * lift.Frame;
                for (int k = lift.Resting; k < lift.Resting + lift.Held; k++) {
                    var log = lift.Log(k);
                    Assert.Equal(grip.Row0, log.Row0);
                    Assert.InRange((log.Row3 - grip.Row3).Length, 0, .65f * WorldScale.MetresToWorld);
                }
            }
            if (i > 0 && previous.Held > 0 && lift.Held == 0) {
                if (loading) Assert.Equal(previous.Resting + previous.Held, lift.Resting);
                for (int k = previous.Resting; k < previous.Resting + previous.Held; k++)
                    Assert.InRange((lift.Log(k).Row3 - previous.Log(k).Row3).Length, 0, .001f);
            }
            previous = lift;
        }
        Assert.Equal(2, grabs);
    }

    [Fact]
    public void PartialUnloadingStartsAtTheTopAndEndsWithAnEmptyBed()
    {
        using var rules = new MotionRules(RuleProject.CreateDefault());
        using var trial = new MotionTrial(MotionTrial.Truck, TrialMotion.Unloading, rules);
        var vehicle = trial.World.Logistics.Trucks[0].Vehicle;
        var cargo = new BodyBounds(new(-5.6f, -1, 0), new(5.6f, 1, 2));
        var load = TruckLoad.Capture(vehicle) with { BatchFill = .35f, Yard = true };
        TruckCranePose At(float fill) => TruckCranePose.Sample(cargo, Matrix4.CreateScale(WorldScale.MetresToWorld),
            trial.World.Map, load with { Fill = fill });
        var start = At(.35f);
        var lifted = At(.2625f);
        Assert.Equal(0, start.Held);
        Assert.Equal(lifted.PerLift, lifted.Resting);
        Assert.InRange(lifted.Held, 1, lifted.PerLift - 1);
        Assert.Equal(start.Resting, lifted.Held + lifted.Resting);
        Assert.Equal(start.Resting, At(.001f).Visible);
        Assert.Equal(0, At(.001f).Resting);

        // A single log above one full bundle still gets a complete lift.
        load = load with { BatchFill = .251f };
        var single = At(.251f * .75f);
        Assert.InRange((At(.12551f).Grip.Row3 - At(.12549f).Grip.Row3).Length, 0, .01f);
        Assert.Equal(1, single.Held);
        Assert.True(single.Jaw < lifted.Jaw);
        Assert.InRange((single.Log(single.Resting).Row3 - (single.Grip * single.Frame).Row3).Length, 0, .0001f);
    }
}
