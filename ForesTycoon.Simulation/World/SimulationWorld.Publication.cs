using System;
using System.Collections.Generic;

namespace ForesTycoon;

partial class SimulationWorld
{
    private readonly List<(RigPresentation Target, RigPresentationSample Sample)> motion = new();
    private readonly List<(WorkAnimationPresentation Target, WorkAnimationSample Sample)> workAnimations = new();

    private IEnumerable<int> PublishPresentationWork()
    {
        foreach (int unit in Logistics.PrepareInventoryWork()) yield return unit;
        int connected = 0;
        foreach (var parcel in Logistics.Compartments) { yield return 1; if (Logistics.AccessOf(parcel).Connected) connected++; }
        List<ActorSoundSample> machineSounds = null;

        try {
            foreach (var v in vehicles.Vehicles) {
                if (ActorPresentationEvents.Sample(v, map) is { } sound) (machineSounds ??= new()).Add(sound);
                if (v.Kinematics != null) motion.Add((v.Presentation, new(v.Kinematics.CapturePresentation(), v.CurrentSpeed > .0001 && !v.RouteBlocked && !v.Broken)));
                yield return 1;
            }
            foreach (var m in Logistics.Machines) {
                if (ActorPresentationEvents.Sample(m, map) is { } sound) (machineSounds ??= new()).Add(sound);
                workAnimations.Add((m.WorkPresentation, WorkAnimationSample.Capture(m, Logistics)));
                if (m.Kinematics != null) motion.Add((m.Presentation, new(m.Kinematics.CapturePresentation(), (m.State == ForestMachineState.Driving || m.ApproachingStem) && !m.Upkeep.Broken)));
                yield return 1;
            }
            // The entire set is committed without a yield, before the host advances its logical tick.
            Logistics.CommitInventory();
            connectedCompartments = connected;
            foreach (var item in motion) item.Target.Publish(item.Sample);
            foreach (var item in workAnimations) item.Target.Publish(item.Sample);
            MachineSoundSnapshot = machineSounds ?? (IReadOnlyList<ActorSoundSample>)Array.Empty<ActorSoundSample>();
        }
        finally {
            motion.Clear();
            workAnimations.Clear();
        }
    }
}
