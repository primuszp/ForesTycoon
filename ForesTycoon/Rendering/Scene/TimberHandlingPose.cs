using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>World-space contact shared by the grapple, the held piece and the two resting poses.</summary>
internal readonly record struct TimberHandlingPose(Vector3 Contact, Vector3 Axis, float Jaw)
{
    const float Scale = ForestMachineRenderer.MetreScale;
    internal const float RackCentre = -3.55f, RackHeight = 2.56f;
    internal static Vector3 ProcessorSlot(int index) => new(RackCentre, (index % 3 - 1) * .4f, RackHeight + .2f + index / 3 * .4f);

    internal static int StackIndex(WorkAnimationSample work)
    {
        bool released = work.Phase(work.Time) >= work.Release;
        float volume = work.StackVolume;
        if (work.State == ForestMachineState.Loading) volume += work.HeldVolume;
        else if (!released) volume += work.Held ? work.HeldVolume : ForwarderLoading.TopPiece(work.Cargo);
        return Math.Clamp(ForwarderLoading.Count(volume) - 1, 0, 125);
    }

    internal static TimberHandlingPose Transfer(WorkAnimationSample work, double time, Matrix4 front, Matrix4 trailer, Matrix4 pile)
    {
        bool unloading = work.State == ForestMachineState.Unloading;
        bool released = work.Phase(work.Time) >= work.Release;
        float loaded = work.BunkVolume;
        if (unloading) loaded += work.HeldVolume;
        else if (!released) loaded += work.Held ? work.HeldVolume : ForwarderLoading.TopPiece(work.StackVolume);
        int index = Math.Max(0, ForwarderLoading.Count(loaded) - 1);
        Vector3 slot = work.ProcessorDrop ? ProcessorSlot(index) : ForwarderLoading.Slot(index, true);
        Matrix4 deck = work.ProcessorDrop ? front : trailer;
        var inverse = front.Inverted();
        Vector3 Local(Vector3 p, Matrix4 frame) => Vector3.TransformPosition(p * Scale, frame * inverse) / Scale;
        Vector3 ground = Local(ForwarderLoading.Slot(StackIndex(work), false), pile);
        Vector3 bunk = Local(slot, deck);
        float phase = work.TransferPhase(time);
        Vector3 target = ForwarderLoading.Target(unloading ? bunk : ground, unloading ? ground : bunk, phase, out float jaw);
        // A log has no preferred end. Turn through the smaller angle, while clear of the stakes.
        Vector3 from = unloading ? deck.Row0.Xyz : pile.Row0.Xyz;
        Vector3 to = unloading ? pile.Row0.Xyz : deck.Row0.Xyz;
        if (Vector3.Dot(from, to) < 0) to = -to;
        var axis = Vector3.Lerp(from, to, Ease((phase - .44f) / .14f)).Normalized();
        return new(Vector3.TransformPosition(target * Scale, front), axis, jaw);
    }

    internal static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    internal static (Vector3 Butt, Vector3 Tip) Falling(ProcessorStem stem, Vector3 groundButt, Vector3 groundTip, float radius)
    {
        float progress = (float)(1 - stem.FallRemaining / ProcessorStem.FallSeconds);
        Vector3 origin = stem.Point - Vector3.UnitZ * (ProcessorStem.GripHeight - radius);
        Vector3 butt = Vector3.Lerp(origin, groundButt, Ease(progress));
        Vector3 delta = groundTip - groundButt;
        float angle = MathF.Atan2(delta.Xy.Length, delta.Z) * progress * progress;
        Vector3 axis = new(stem.DirectionX * MathF.Sin(angle), stem.DirectionY * MathF.Sin(angle), MathF.Cos(angle));
        return (butt, butt + axis * delta.Length);
    }
}
