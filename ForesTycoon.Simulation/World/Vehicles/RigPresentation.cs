namespace ForesTycoon;

internal sealed record RigPresentationSample(RigState State, bool Moving);

internal readonly record struct WorkAnimationSample(double Time, ForestMachineState State)
{
    internal float Cargo { get; private init; }
    internal ProcessorStem? ProcessorStem { get; private init; }
    internal float HeldVolume { get; private init; }
    internal bool Held => HeldVolume > 0;
    internal int StackTile { get; private init; }
    internal float StackVolume { get; private init; }
    internal double CycleDuration { get; private init; }
    internal double Grip { get; private init; }
    internal double Release { get; private init; }

    internal static WorkAnimationSample Capture(ForestMachine machine, ForestryLogistics logistics)
    {
        var sample = new WorkAnimationSample(machine.WorkTime, machine.State) { Cargo = machine.Cargo, ProcessorStem = machine.ApproachingStem ? null : machine.ProcessorStem };
        if (machine.Kind != ForestMachineKind.Forwarder || machine.State is not (ForestMachineState.Loading or ForestMachineState.Unloading))
            return sample;
        bool unloading = machine.State == ForestMachineState.Unloading;
        return sample with {
            StackTile = unloading ? machine.Destination : machine.Source.Tile,
            StackVolume = unloading ? logistics.StackAt(machine.Destination)?.Volume ?? 0 : machine.Source.Volume,
            HeldVolume = machine.LogTransferVolume, CycleDuration = ForwarderLoading.Duration(machine),
            Grip = machine.LogGripPhase, Release = machine.LogReleasePhase
        };
    }

    internal double Phase(double time) => System.Math.Clamp(time / CycleDuration, 0, 1);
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
