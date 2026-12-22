namespace ForesTycoon;

internal sealed record RigPresentationSample(RigState State, bool Moving);

internal readonly record struct WorkAnimationSample(double Time, ForestMachineState State)
{
    internal float Cargo { get; private init; }
    /// <summary>Mean trunk diameter of the wood carried and held, metres; 0 when unknown.</summary>
    internal float LogDiameter { get; private init; }
    internal ProcessorStem? ProcessorStem { get; private init; }
    internal float HeldVolume { get; private init; }
    internal bool Held => HeldVolume > 0;
    internal bool ProcessorDrop { get; private init; }
    internal float BunkVolume => ProcessorDrop ? Cargo - HeldVolume : Cargo;
    internal int StackTile { get; private init; }
    internal float StackVolume { get; private init; }
    internal OpenTK.Mathematics.Vector3? MillPosition { get; private init; }
    internal double CycleDuration { get; private init; }
    internal double Grip { get; private init; }
    internal double Release { get; private init; }

    internal static WorkAnimationSample Capture(ForestMachine machine, ForestryLogistics logistics)
    {
        var sample = new WorkAnimationSample(machine.WorkTime, machine.State) { Cargo = machine.Cargo, LogDiameter = (machine.Grades.Total + machine.GrappleGrades.Total).MeanDiameter, ProcessorStem = machine.ApproachingStem ? null : machine.ProcessorStem };
        if (machine.Kind == ForestMachineKind.Harvester && machine.State == ForestMachineState.Unloading && machine.Target != null) {
            double duration = machine.LogCycleDuration > 0 ? machine.LogCycleDuration : ForestryLogistics.ProcessorDropSeconds;
            bool held = machine.WorkTime >= duration * ForwarderLoading.Grip && machine.WorkTime < duration * ForwarderLoading.Release;
            return sample with {
                ProcessorDrop = true, StackTile = machine.Target.Tile, StackVolume = machine.Target.Volume,
                HeldVolume = held ? ForwarderLoading.TopPiece(machine.Cargo) : 0, CycleDuration = duration,
                Grip = ForwarderLoading.Grip, Release = ForwarderLoading.Release
            };
        }
        if (machine.Kind != ForestMachineKind.Forwarder || machine.State is not (ForestMachineState.Loading or ForestMachineState.Unloading))
            return sample;
        bool unloading = machine.State == ForestMachineState.Unloading;
        var mill = unloading ? logistics?.MillAt(machine.Destination) : null;
        return sample with {
            StackTile = unloading ? machine.Destination : machine.Source.Tile,
            MillPosition = mill?.Position,
            StackVolume = !unloading ? machine.Source.Volume : mill != null ? (float)mill.Stock : logistics?.StackAt(machine.Destination)?.Volume ?? 0,
            HeldVolume = machine.LogTransferVolume, CycleDuration = ForwarderLoading.Duration(machine),
            Grip = machine.LogGripPhase, Release = machine.LogReleasePhase
        };
    }

    internal double Phase(double time) => System.Math.Clamp(time / CycleDuration, 0, 1);

    // Interpolation or an edited playback speed must never put the arm across an inventory boundary.
    internal float TransferPhase(double time)
    {
        double phase = Phase(time);
        if (Held) phase = System.Math.Clamp(phase, Grip, Release);
        else if (Phase(Time) >= Release) phase = System.Math.Max(phase, Release);
        else phase = System.Math.Min(phase, Grip);
        return ForwarderLoading.AnimationPhase(phase, Grip, Release);
    }
}
internal sealed class WorkAnimationPresentation
{
    private WorkAnimationSample? previous, current;
    internal WorkAnimationSample? Current => current;
    internal void Publish(WorkAnimationSample next) { previous = current ?? next; current = next; }
    internal double Sample(double fallback, float alpha)
    {
        if (current is not { } now) return fallback;
        var before = previous.Value;
        double start = before.State == now.State && before.Time <= now.Time ? before.Time : 0;
        return start + (now.Time - start) * System.Math.Clamp(alpha, 0, 1);
    }
}

/// <summary>Only complete world ticks become visible. Cooperative, unfinished motion never leaks into interpolation.</summary>
internal sealed class RigPresentation
{
    internal RigState Previous { get; private set; }
    internal RigPresentationSample Current { get; private set; }
    internal void Reset() { Previous = null; Current = null; }
    internal void Publish(RigPresentationSample next)
    {
        Previous = Current?.State ?? next.State; Current = next;
    }
    internal VehicleKinematics Sample(float alpha) => Current == null ? null :
        VehicleKinematics.FromPresentation(Current.State).Interpolated(Previous, alpha, Current.Moving ? 2 : 1);
}
