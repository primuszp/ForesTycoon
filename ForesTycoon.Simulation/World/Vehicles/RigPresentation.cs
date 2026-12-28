using System;

namespace ForesTycoon;

internal sealed record RigPresentationSample(RigState State, bool Moving);

internal readonly record struct WorkAnimationSample(double Time, ForestMachineState State)
{
    internal float Cargo { get; private init; }
    /// <summary>Mean trunk diameter of the wood carried and held, metres; 0 when unknown.</summary>
    internal float LogDiameter { get; private init; }
    internal ProcessorStem? ProcessorStem { get; private init; }
    internal OpenTK.Mathematics.Matrix4? Rest { get; private init; }
    internal float Lift { get; private init; }
    internal bool HandlingBundle => Rest.HasValue && Lift > 0 || !Rest.HasValue && Cargo > 0 && CycleDuration == 0;
    internal CutLog? Piece { get; private init; }
    internal OpenTK.Mathematics.Vector3? BunkSeat { get; private init; }
    internal OpenTK.Mathematics.Vector3? StackSeat { get; private init; }
    internal int BayIndex { get; private init; }
    internal float HeldVolume { get; private init; }
    internal bool Held => HeldVolume > 0;
    internal bool ProcessorDrop { get; private init; }
    internal bool Skidder { get; private init; }
    internal bool WorkingCrane { get; private init; }
    internal bool CollectBundle { get; private init; }
    internal bool LowerBundle { get; private init; }
    internal float DragLift => !WorkingCrane ? 1 :
        LowerBundle ? 1 - TimberHandlingPose.Ease(TransferPhase(Time) / .08f) :
        CollectBundle ? TimberHandlingPose.Ease((TransferPhase(Time) - .88f) / .12f) : 0;
    internal float BunkVolume => ProcessorDrop ? Cargo - HeldVolume : Cargo;
    internal int StackTile { get; private init; }
    internal float StackVolume { get; private init; }
    internal OpenTK.Mathematics.Vector3? MillPosition { get; private init; }
    internal double CycleDuration { get; private init; }
    internal double Grip { get; private init; }
    internal double Release { get; private init; }

    private WorkAnimationSample Locate(ForestMachine machine, TimberStack stack)
    {
        bool loading = State == ForestMachineState.Loading;
        bool released = Phase(Time) >= Release;
        int index = loading ? Held ? machine.PickIndex : stack.TopIndex(machine.DestinationGrade)
            : released && stack != null ? stack.Pieces.Length - 1 : -1;
        var piece = machine.GrapplePiece ?? (loading == released ? machine.LastPiece :
            loading ? stack.Top(machine.DestinationGrade) : stack?.LastPiece);
        if (piece is not { } log) return this;
        bool onDeck = loading ? released : !released && (ProcessorDrop || !Held);
        var rack = new LogRack(true, ProcessorDrop, CutLog.Legacy(Cargo, machine.Pieces));
        var ground = stack?.Seat(log, index);
        return this with {
            Piece = log, StackSeat = ground?.Slot, BayIndex = ground?.Index ?? 0,
            BunkSeat = rack.Seat(machine.Pieces.AsSpan(0, machine.Pieces.Length - (onDeck ? 1 : 0)), log)
        };
    }

    internal static WorkAnimationSample Capture(ForestMachine machine, ForestryLogistics logistics)
    {
        var sample = new WorkAnimationSample(machine.WorkTime, machine.State) {
            Skidder = machine.Skidder, Rest = logistics?.RestingBundle(machine), Lift = machine.Bundle?.Lift ?? 0, Cargo = machine.Cargo, LogDiameter = (machine.Grades.Total + machine.GrappleGrades.Total).MeanDiameter, ProcessorStem = machine.ApproachingStem ? null : machine.ProcessorStem };
        if (machine.Kind == ForestMachineKind.Harvester && machine.State == ForestMachineState.Unloading && machine.Target != null) {
            if (machine.Cargo > 0 && machine.WorkTime == 0 && machine.LogCycleDuration <= 0 && machine.Bundle is not { Lift: 0 }) return sample;
            double duration = machine.LogCycleDuration > 0 ? machine.LogCycleDuration : ForestryLogistics.ProcessorDropSeconds;
            bool held = machine.WorkTime >= duration * ForwarderLoading.Grip && machine.WorkTime < duration * ForwarderLoading.Release;
            return (sample with {
                ProcessorDrop = true, StackTile = machine.Target.Tile, StackVolume = machine.Target.Volume,
                HeldVolume = held ? machine.TopVolume : 0, CycleDuration = duration,
                Grip = ForwarderLoading.Grip, Release = ForwarderLoading.Release
            }).Locate(machine, machine.Target);
        }
        if (machine.Kind != ForestMachineKind.Forwarder || machine.State is not (ForestMachineState.Loading or ForestMachineState.Unloading))
            return sample;
        bool unloading = machine.State == ForestMachineState.Unloading;
        var mill = unloading ? logistics?.MillAt(machine.Destination) : null;
        return (sample with {
            WorkingCrane = machine.LogCycleDuration > 0 || machine.WorkTime > 0 || machine.LogTransferVolume > 0 ||
                machine.Skidder && (unloading ? machine.BundleOnGround : machine.Cargo > 0),
            LowerBundle = machine.Skidder && unloading && !machine.BundleOnGround && machine.Cargo > 0 && machine.LogTransferVolume == 0,
            CollectBundle = machine.Skidder && !unloading && machine.Cargo > 0 &&
                machine.LogCycleDuration > 0 && machine.WorkTime >= machine.LogCycleDuration * machine.LogReleasePhase &&
                (machine.Cargo >= machine.Capacity - .0001f || machine.Source.Available(machine.DestinationGrade) <= .0001f),
            StackTile = unloading ? machine.Destination : machine.Source.Tile,
            MillPosition = mill?.Position,
            StackVolume = !unloading ? machine.Source.Volume : mill != null ? (float)mill.Stock : logistics?.StackAt(machine.Destination)?.Volume ?? 0,
            HeldVolume = machine.LogTransferVolume, CycleDuration = ForwarderLoading.Duration(machine),
            Grip = machine.LogGripPhase, Release = machine.LogReleasePhase
        }).Locate(machine, unloading ? logistics?.StackAt(machine.Destination) : machine.Source);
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
    internal CutLog[] Pieces { get; private set; } = [];
    internal void Publish(WorkAnimationSample next, CutLog[] pieces = null) { Pieces = pieces ?? []; previous = current ?? next; current = next; }
    internal double Sample(double fallback, float alpha)
    {
        if (current is not { } now) return fallback;
        var before = previous.Value;
        double start = before.State == now.State && before.Time <= now.Time ? before.Time : 0;
        // A tick is finished frames after it is due. Work goes on meanwhile; TransferPhase holds it at an inventory boundary.
        return start + (now.Time - start) * System.Math.Clamp(alpha, 0, 2);
    }
}

/// <summary>Values of the last complete ticks, for everything that moves without a rig. Drawn one tick behind, like the road.</summary>
internal sealed class Presented<T>
{
    private T older, previous, current;
    internal bool Published { get; private set; }
    internal void Publish(T next)
    {
        older = Published ? previous : next;
        previous = Published ? current : next;
        current = next;
        Published = true;
    }
    internal (T From, T To, float Amount) At(float alpha)
    {
        alpha = RigPresentation.RoadAlpha(alpha);
        return alpha < 0 ? (older, previous, alpha + 1) : (previous, current, alpha);
    }
}

/// <summary>What the player is told about a truck in traffic. The planner clears and rebuilds the live fields inside every tick.</summary>
internal readonly record struct TrafficView(string Reason, int Tile, double Wait, bool DockQueued, bool YardBlocked, bool RoadDelay);

/// <summary>Only complete world ticks become visible. Cooperative, unfinished motion never leaks into interpolation.</summary>
internal sealed class RigPresentation
{
    internal RigState Previous { get; private set; }
    internal RigPresentationSample Current { get; private set; }
    private RigState older;
    internal void Reset() { older = Previous = null; Current = null; }
    internal void Publish(RigPresentationSample next)
    {
        older = Previous;
        Previous = Current?.State ?? next.State; Current = next;
    }
    // The interactive road view trails by one tick, including the follow camera.
    // Negative alpha is the preceding interval. A late stop can then never pull a
    // vehicle back from an extrapolated position beyond its stop line.
    internal static float RoadAlpha(float alpha) => Math.Clamp(alpha - 1, -1, 1);

    internal VehicleKinematics Sample(float alpha) => Current == null ? null :
        alpha < 0 ? VehicleKinematics.FromPresentation(Previous).Interpolated(older, alpha + 1) :
        VehicleKinematics.FromPresentation(Current.State).Interpolated(Previous, alpha, Current.Moving ? 2 : 1);
}
