using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>World-space contact shared by the grapple, the held piece and the two resting poses.</summary>
internal readonly record struct TimberHandlingPose(Vector3 Contact, Vector3 Axis, float Jaw)
{
    internal const float Scale = WorldScale.ModelMetre, CarryLift = .48f, Shoulder = 1.856f, SwingRadius = 4.5f;
    internal const float CarryCentre = Shoulder + SwingRadius;
    internal static Vector3 ProcessorSlot(int index)
    {
        int row = index % 5;
        return new(CarryCentre, (row < 3 ? row - 1 : row - 3.5f) * .4f,
            .2f + .2f * MathF.Sqrt(3) * (index / 5 * 2 + (row < 3 ? 0 : 1)));
    }

    // Shortwood is set down beside the processor during cutting. No additional vehicle parts.
    internal static Matrix4 ProcessorLoadFrame(Matrix4 front, ForestMachineState state)
    {
        if (state == ForestMachineState.Felling)
            // Behind the line on which the next pieces leave the head.
            return Matrix4.CreateTranslation((-1.2f - CarryCentre) * Scale, -2.9f * Scale, 0) * front;
        if (state == ForestMachineState.Driving) return Matrix4.CreateTranslation(0, 0, CarryLift * Scale) * front;
        return front;
    }

    internal static int StackIndex(WorkAnimationSample work)
    {
        bool released = work.Phase(work.Time) >= work.Release;
        float volume = work.StackVolume;
        if (work.State == ForestMachineState.Loading) volume += work.HeldVolume;
        else if (!released) return Math.Clamp(ForwarderLoading.Count(volume), 0, 125);
        return Math.Clamp(ForwarderLoading.Count(volume) - 1, 0, 125);
    }

    internal static TimberHandlingPose Transfer(WorkAnimationSample work, double time, Matrix4 front, Matrix4 trailer, Matrix4 pile, float? physicalPhase = null)
    {
        bool unloading = work.State == ForestMachineState.Unloading;
        bool released = work.Phase(work.Time) >= work.Release;
        float loaded = work.BunkVolume;
        if (unloading) loaded += work.HeldVolume;
        int index = Math.Max(0, ForwarderLoading.Count(loaded) - (unloading || released ? 1 : 0));
        Vector3 slot = work.ProcessorDrop ? ProcessorSlot(index) : ForwarderLoading.Slot(index, true);
        Matrix4 deck = work.ProcessorDrop ? front : trailer;
        var inverse = front.Inverted();
        Vector3 Local(Vector3 p, Matrix4 frame) => Vector3.TransformPosition(p * Scale, frame * inverse) / Scale;
        Vector3 ground = Local(ForwarderLoading.Slot(StackIndex(work), false, work.MillPosition != null), pile);
        Vector3 bunk = Local(slot, deck);
        float phase = physicalPhase ?? work.TransferPhase(time);
        // Capacity and custom loading rules can split the top piece. Grip the cut end,
        // beyond the remaining section, until the lifted piece clears its neighbour.
        if (work.Held && !unloading && ForwarderLoading.Count(work.StackVolume) > StackIndex(work)) {
            float remainder = ForwarderLoading.TopPiece(work.StackVolume);
            float halfLengths = Math.Max(.2f, 2.5f * work.HeldVolume / ForwarderLoading.LogVolume)
                + Math.Max(.2f, 2.5f * remainder / ForwarderLoading.LogVolume);
            var along = Vector3.TransformVector(pile.Row0.Xyz, inverse);
            ground += along * (halfLengths * (1 - Ease((phase - .38f) / .06f)));
        }
        var up = Vector3.TransformVector(pile.Row2.Xyz, inverse);
        var deckUp = Vector3.TransformVector(deck.Row2.Xyz, inverse);
        float jaw;
        Vector3 target = work.ProcessorDrop ? LowTransfer(bunk, ground, phase, StackIndex(work), out jaw) :
            ForwarderLoading.Target(unloading ? bunk : ground, unloading ? ground : bunk, phase, out jaw,
                unloading ? deckUp : up, unloading ? up : deckUp);
        // A log has no preferred end. Turn through the smaller angle, while clear of the stakes.
        Vector3 deckAxis = deck.Row0.Xyz;
        Vector3 from = unloading ? deckAxis : pile.Row0.Xyz;
        Vector3 to = unloading ? pile.Row0.Xyz : deckAxis;
        if (Vector3.Dot(from, to) < 0) to = -to;
        float turn = work.ProcessorDrop ? Swing(phase) : Ease((phase - .44f) / .14f);
        var axis = Vector3.Lerp(from, to, turn).Normalized();
        return new(Vector3.TransformPosition(target * Scale, front), axis, jaw);
    }

    private static float Swing(float phase) => phase < .85f ? Ease((phase - .41f) / .21f) : 1 - Ease((phase - .85f) / .15f);

    // Swing around the front corner at stack height, never over the cab.
    private static Vector3 LowTransfer(Vector3 pickup, Vector3 drop, float phase, int stackIndex, out float jaw)
    {
        float close = Ease((phase - .23f) / .09f);
        float release = Ease((phase - .71f) / .06f);
        jaw = .62f * (1 - close + release);
        float z = Math.Max(1.05f, Math.Max(pickup.Z, drop.Z) + .47f);
        // Only a second or later bay requires passing the crown of a completed six-row pile.
        if (stackIndex >= 21) z = Math.Max(z, ForwarderLoading.Slot(20, false).Z + .47f);
        var lifted = new Vector3(pickup.X, pickup.Y, z);
        var over = new Vector3(drop.X, drop.Y, z);
        if (phase < .32f) return Vector3.Lerp(lifted, pickup, Ease(phase / .22f));
        if (phase < .41f) return Vector3.Lerp(pickup, lifted, Ease((phase - .32f) / .09f));
        if (phase >= .62f && phase < .77f) return Vector3.Lerp(over, drop, Ease((phase - .62f) / .09f));
        if (phase >= .77f && phase < .85f) return Vector3.Lerp(drop, over, Ease((phase - .77f) / .08f));
        var pivot = new Vector2(Shoulder, 0);
        var a = lifted.Xy - pivot;
        var b = over.Xy - pivot;
        float turn = Swing(phase);
        var arm = Vector2.Lerp(a, b, turn);
        if (arm.LengthSquared > .00001f) arm = arm.Normalized() * (a.Length + (b.Length - a.Length) * turn);
        return new Vector3(pivot.X + arm.X, pivot.Y + arm.Y, z);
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
        // Lifted clear of the stump, carried upright to the working place, tipped over only there.
        float lift = Ease(progress / .12f) * (1 - Ease((progress - .78f) / .22f));
        Vector3 butt = Vector3.Lerp(origin, groundButt, Ease((progress - .12f) / .43f))
            + Vector3.UnitZ * (.28f * WorldScale.MetresToWorld * lift);
        Vector3 delta = groundTip - groundButt;
        float angle = MathF.Atan2(delta.Xy.Length, delta.Z) * Ease((progress - .55f) / .45f);
        Vector3 axis = new(stem.DirectionX * MathF.Sin(angle), stem.DirectionY * MathF.Sin(angle), MathF.Cos(angle));
        return (butt, butt + axis * delta.Length);
    }
}
