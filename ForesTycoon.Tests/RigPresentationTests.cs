namespace ForesTycoon.Tests;

public class RigPresentationTests
{
    [Fact]
    public void CraneAnimationInterpolatesOnlyPublishedWorkAndRestartsAtACycleBoundary()
    {
        var work = new WorkAnimationPresentation();
        work.Publish(new(1, ForestMachineState.Loading)); work.Publish(new(2, ForestMachineState.Loading));
        Assert.Equal(1.5, work.Sample(2.8, .5f));
        Assert.Equal(2, work.Sample(2.8, 2));
        work.Publish(new(.2, ForestMachineState.Loading));
        Assert.Equal(.1, work.Sample(5, .5f));
        work.Publish(new(.4, ForestMachineState.Unloading));
        Assert.Equal(.2, work.Sample(5, .5f));
    }
    [Fact]
    public void UnfinishedCooperativeTicksNeverLeakIntoThePublishedMotion()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4);
        using var world = new SimulationWorld(map);
        world.Forest.Clear(); map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        world.Logistics.Vehicles.UseCargoStops = false;
        var vehicle = world.Logistics.Vehicles.Spawn(new[] { 34, 50, 66, 82, 98, 114, 130, 146, 162, 178, 194, 210 });
        world.Update(1d / 30);
        Assert.NotNull(vehicle.Presentation.Current);
        var published = vehicle.Presentation.Current;
        var publishedSounds = world.MachineSoundSnapshot;
        Assert.Contains(publishedSounds, s => s.Event == "truck.driving");
        var pose = vehicle.Presentation.Sample(.5f).Units[0];
        var weather = world.PresentationEnvironment;
        bool sawUnpublishedWeather = false;
        bool sawUnpublishedMotion = false;
        // A whole forest day, so the day stream changes the weather inside this tick.
        while (!world.ContinueUpdate(world.DaySeconds, 1)) {
            Assert.Equal(weather, world.PresentationEnvironment);
            sawUnpublishedWeather |= weather != EnvironmentSample.From(world.Environment);
            Assert.Same(published, vehicle.Presentation.Current);
            Assert.Same(publishedSounds, world.MachineSoundSnapshot);
            Assert.Equal(pose, vehicle.Presentation.Sample(.5f).Units[0]);
            sawUnpublishedMotion |= vehicle.Kinematics.Units[0] != published.State.Units[0];
        }
        Assert.True(sawUnpublishedMotion);
        Assert.True(sawUnpublishedWeather);
        Assert.Equal(EnvironmentSample.From(world.Environment), world.PresentationEnvironment);
        Assert.NotSame(published, vehicle.Presentation.Current);
        Assert.NotSame(publishedSounds, world.MachineSoundSnapshot);
    }

    [Fact]
    public void LateTicksKeepConstantSpeedMotionContinuousAtSixtyFramesPerSecond()
    {
        var clock = new FixedStepClock(30) { Speed = .25 };
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Truck(GameTuning.Default), default, 0);
        var history = new RigPresentation();
        void Publish() => history.Publish(new(rig.CapturePresentation(), true));
        Publish(); rig.Advance(3, 0, clock.StepSeconds); Publish();
        int slices = 0; double previous = history.Sample(0).Units[0].Axle.X;
        for (int frame = 0; frame < 240; frame++) {
            bool CanComplete(double dt) {
                // A logical tick spans three rendering frames, with the simulation mutated in its first slice.
                if (slices++ == 0) rig.Advance(3, 0, dt);
                if (slices < 3) return false;
                Publish(); slices = 0; return true;
            }
            clock.AdvanceWork(1d / 60, CanComplete, () => false);
            double x = history.Sample(clock.MotionInterpolationAlpha).Units[0].Axle.X;
            Assert.InRange(x - previous, .012499, .012501);
            previous = x;
        }
        Assert.Equal(0, clock.DroppedSimulationSeconds);
    }

    [Fact]
    public void RoadVehiclesNeverRollBackAfterALateStopAndResetDropsTheOldLeg()
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Forester, default, 0);
        var history = new RigPresentation();
        history.Publish(new(rig.CapturePresentation(), false));
        rig.Advance(10, 0, .1);
        history.Publish(new(rig.CapturePresentation(), true));
        // The last moving tick is followed by a stop, published partway through a frame.
        history.Publish(new(rig.CapturePresentation(), false));
        double At(float alpha) => history.Sample(RigPresentation.RoadAlpha(alpha)).Units[0].Axle.X;
        Assert.Equal(.5, At(.5f), 5);
        Assert.Equal(1, At(1.6f), 5);
        history.Publish(new(rig.CapturePresentation(), false));
        Assert.Equal(1, At(.7f), 5);
        Assert.Equal(1, At(1.5f), 5);
        history.Reset();
        rig.Advance(10, 0, .1);
        history.Publish(new(rig.CapturePresentation(), true));
        Assert.Equal(2, At(.2f), 5);
    }

    [Fact]
    public void PredictionIsBoundedStopsAtRestAndKeepsTrailerJointsClosed()
    {
        var rig = new VehicleKinematics(VehicleGeometryProfiles.Truck(GameTuning.Default), default, 0);
        var history = new RigPresentation(); history.Publish(new(rig.CapturePresentation(), true));
        rig.Advance(2, .15, .1); history.Publish(new(rig.CapturePresentation(), true));
        var future = history.Sample(2); var capped = history.Sample(100);
        Assert.Equal(future.Units, capped.Units);
        VehicleKinematics.Restore(future.Capture()); // validates every joint and mechanical limit
        history.Publish(new(rig.CapturePresentation(), false));
        Assert.Equal(rig.Units, history.Sample(2).Units);
        Assert.Equal(rig.Capture().Rolls, history.Sample(2).Capture().Rolls);
    }
}
