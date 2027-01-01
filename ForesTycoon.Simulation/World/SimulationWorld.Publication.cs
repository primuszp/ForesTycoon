using System;
using System.Collections.Generic;

namespace ForesTycoon;

partial class SimulationWorld
{
    private readonly List<(RigPresentation Target, RigPresentationSample Sample)> motion = new();
    private readonly List<(WorkAnimationPresentation Target, WorkAnimationSample Sample, CutLog[] Pieces)> workAnimations = new();
    private readonly List<(Presented<SkidderView> Target, SkidderView View)> crews = new();
    private readonly record struct CoverageVersion(ulong Network, ulong Wear, int Depots, int Parcels, int Boundaries, double Reach, double Minimum);
    private ref CoverageVersion? publishedCoverage => ref state.PublishedCoverage;

    internal IEnumerable<int> PublishPresentationWork()
    {
        Logistics.Act(0);   // what is shown is the player's
        foreach (int unit in Logistics.PrepareInventoryWork()) yield return unit;
        // Keep the last complete count visible until the whole road survey has finished.
        var coverage = new CoverageVersion(map.NavigationVersion, map.NetworkWearVersion, Logistics.Depots.Count, Logistics.Compartments.Count,
            Logistics.FenceRevision, Tuning[Tune.ForestWorkReach], Tuning[Tune.MinimumServiceCondition]);
        int connected = coverage == publishedCoverage ? connectedCompartments : coverage.Parcels;
        if (coverage != publishedCoverage && connected > 0 && coverage.Reach > 0) {
            var access = new ForestAccess(this);
            foreach (int unit in access.SurveyWork()) yield return unit;
            foreach (var parcel in Logistics.Compartments) {
                foreach (int tile in parcel.Tiles) {
                    yield return 1;
                    if (!access.Serves(tile)) { connected--; break; }
                }
            }
        }
        List<ActorSoundSample> machineSounds = null;

        try {
            foreach (var v in vehicles.Vehicles) {
                if (ActorPresentationEvents.Sample(v, map) is { } sound) (machineSounds ??= new()).Add(sound);
                if (v.Kinematics != null) motion.Add((v.Presentation, new(v.Kinematics.CapturePresentation(), v.CurrentSpeed > .0001 && !v.RouteBlocked && !v.Broken)));
                yield return 1;
            }
            foreach (var m in Logistics.Machines) {
                if (ActorPresentationEvents.Sample(m, map) is { } sound) (machineSounds ??= new()).Add(sound);
                workAnimations.Add((m.WorkPresentation, WorkAnimationSample.Capture(m, Logistics), m.Pieces));
                if (m.Crew != null) {
                    crews.Add((m.Crew.Presentation, Logistics.CaptureCrew(m)));
                    foreach (var man in m.Crew.Members) if (ActorPresentationEvents.Sample(m, man, map) is { } saw) (machineSounds ??= new()).Add(saw);
                }
                if (m.Kinematics != null) motion.Add((m.Presentation, new(m.Kinematics.CapturePresentation(), (m.State == ForestMachineState.Driving || m.ApproachingStem) && !m.Upkeep.Broken)));
                yield return 1;
            }
            foreach (var car in Logistics.Foresters) {
                if (car.Ride != null)
                    motion.Add((car.Presentation, new(car.Ride.CapturePresentation(), car.Motion.Speed > .0001)));
                yield return 1;
            }
            // The entire set is committed without a yield, before the host advances its logical tick.
            Logistics.CommitInventory();
            publishedCoverage = coverage;
            connectedCompartments = connected;
            foreach (var item in motion) item.Target.Publish(item.Sample);
            foreach (var v in vehicles.Vehicles) v.PublishTraffic();
            foreach (var animal in wildlife.Animals) animal.Presentation.Publish(new(animal.Position, animal.Yaw, animal.WalkTime, animal.Blend));
            Logistics.PublishMotion();
            foreach (var item in crews) item.Target.Publish(item.View);
            foreach (var item in workAnimations) item.Target.Publish(item.Sample, item.Pieces);
            MachineSoundSnapshot = machineSounds ?? (IReadOnlyList<ActorSoundSample>)Array.Empty<ActorSoundSample>();
        }
        finally {
            motion.Clear();
            workAnimations.Clear();
            crews.Clear();
        }
    }
}
