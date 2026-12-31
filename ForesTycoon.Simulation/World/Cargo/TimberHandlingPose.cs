using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

/// <summary>World-space contact shared by the grapple, the held piece and the two resting poses.</summary>
internal readonly record struct TimberHandlingPose(Vector3 Contact, Vector3 Axis, float Jaw)
{
    // Contact is the timber centre used by collision and inventory. The skidder grips near one end.
    internal float GripOffset { get; init; }
    internal Vector3 Grasp => Contact + Axis * (GripOffset * Scale);
    internal const float Scale = WorldScale.MetresToWorld, CarryLift = .48f, Shoulder = 1.856f, SwingRadius = 4.5f;
    internal const float CarryCentre = Shoulder + SwingRadius;
    // Short offcuts are gathered by the same end as full stems, not by their midpoint.
    internal static Vector3 DragSeat(Vector3 slot, float length) =>
        slot + Vector3.UnitX * ((CutLog.Metres - length) * .5f);

    // Grip the lifted ends of the same bundle that the load renderer and contacts use.
    internal static TimberHandlingPose DragGrip(Matrix4 trailer, float volume, ReadOnlySpan<CutLog> pieces)
    {
        float legacy = CutLog.Legacy(volume, pieces);
        var rack = new LogRack(true, false, legacy);
        float left = float.MaxValue, right = float.MinValue;
        Vector3 seat = default;
        void Include(Vector3 slot, float length, float diameter)
        {
            left = Math.Min(left, slot.Y - diameter * .5f);
            right = Math.Max(right, slot.Y + diameter * .5f);
            if (seat == default || slot.Z > seat.Z)
                seat = DragSeat(slot, length) + Vector3.UnitX * (.5f * length);
        }
        for (int i = 0; i < ForwarderLoading.Count(legacy); i++)
            Include(ForwarderLoading.Slot(i, true), CutLog.Metres * ForwarderLoading.LogFraction(legacy, i), .4f);
        foreach (var piece in pieces) Include(rack.Place(piece), piece.Length, piece.Diameter);
        seat.X -= .35f;
        seat.Y = (left + right) * .5f;
        return new(Vector3.TransformPosition(seat * Scale, trailer), trailer.Row0.Xyz, ForwarderLoading.ClosedJaw(right - left));
    }

    // At the last delivery to the bundle, close across all the ends before lifting.
    // On arrival, lower the bundle before opening the jaws to take the first log.
    internal TimberHandlingPose Gather(WorkAnimationSample work, double time, Matrix4 trailer, ReadOnlySpan<CutLog> pieces)
    {
        if (!work.CollectBundle && !work.LowerBundle) return this;
        float phase = work.TransferPhase(time);
        float close = work.LowerBundle ? 1 - Ease((phase - .08f) / .07f) : Ease((phase - .77f) / .11f);
        if (close <= 0) return this;
        var carry = DragGrip(trailer, work.BunkVolume, pieces);
        return new(Vector3.Lerp(Grasp, carry.Contact, close), carry.Axis, MathHelper.Lerp(Jaw, carry.Jaw, close));
    }

    internal static Vector3 ProcessorSlot(int index)
    {
        int row = index % 5;
        return new(CarryCentre, (row < 3 ? row - 1 : row - 3.5f) * .4f,
            .2f + .2f * MathF.Sqrt(3) * (index / 5 * 2 + (row < 3 ? 0 : 1)));
    }

    // Slots are measured from the carrying position. The ground transform is independent
    // of the chassis, even if the driver backs up or turns to reach the next tree.
    internal static Matrix4 ProcessorLoadFrame(Matrix4 front, WorkAnimationSample work)
    {
        if (work.Rest is not { } rest)
            return work.ProcessorDrop ? front : Matrix4.CreateTranslation(0, 0, CarryLift * Scale) * front;
        var offset = Matrix4.CreateTranslation(-CarryCentre * Scale, 0, 0);
        if (work.Lift <= .28f) return offset * rest;
        var carry = Matrix4.CreateTranslation(CarryCentre * Scale, 0, CarryLift * Scale) * front;
        float t = Ease((work.Lift - .28f) / .72f);
        var rotation = Quaternion.Slerp(rest.ExtractRotation(), carry.ExtractRotation(), t);
        var centre = Vector3.Lerp(rest.Row3.Xyz, carry.Row3.Xyz, t);
        // Lift vertically before pivoting clear of the cab.
        float distance = (rest.Row3.Xy - carry.Row3.Xy).Length;
        centre.Z += Math.Min(4.5f * Scale, distance) * MathF.Sin(MathF.PI * t);
        return offset * Matrix4.CreateFromQuaternion(rotation) * Matrix4.CreateTranslation(centre);
    }

    internal static int StackIndex(WorkAnimationSample work)
    {
        if (work.StackSeat.HasValue) return work.BayIndex;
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
        Matrix4 deck = work.ProcessorDrop ? ProcessorLoadFrame(front, work) : trailer;
        var inverse = front.Inverted();
        Vector3 Local(Vector3 p, Matrix4 frame) => Vector3.TransformPosition(p * Scale, frame * inverse) / Scale;
        Vector3 ground = Local(ForwarderLoading.Slot(StackIndex(work), false, work.MillPosition != null), pile);
        if (work.StackSeat is { } seat) ground = Local(seat, pile);
        float volume = work.Held ? work.HeldVolume : ForwarderLoading.TopPiece(unloading != released ? work.Cargo : work.StackVolume);
        float length = work.Piece?.Length ?? CutLog.Metres * ForwarderLoading.LogFraction(volume, 0);
        slot = work.BunkSeat ?? slot;
        Vector3 bunk = Local(work.Skidder ? DragSeat(slot, length) : slot, deck);
        float phase = physicalPhase ?? work.TransferPhase(time);
        // Capacity and custom loading rules can split the top piece. Grip the cut end,
        // beyond the remaining section, until the lifted piece clears its neighbour.
        if (work.Piece == null && work.Held && !unloading && ForwarderLoading.Count(work.StackVolume) > StackIndex(work)) {
            float remainder = ForwarderLoading.TopPiece(work.StackVolume);
            float halfLengths = Math.Max(.2f, 2.5f * work.HeldVolume / ForwarderLoading.LogVolume)
                + Math.Max(.2f, 2.5f * remainder / ForwarderLoading.LogVolume);
            var along = Vector3.TransformVector(pile.Row0.Xyz, inverse);
            ground += along * (halfLengths * (1 - Ease((phase - .38f) / .06f)));
        }
        var up = Vector3.TransformVector(pile.Row2.Xyz, inverse);
        var deckUp = Vector3.TransformVector(deck.Row2.Xyz, inverse);
        float jaw;
        Vector3 target = work.ProcessorDrop ? LowTransfer(bunk, ground, phase, StackIndex(work), work.Piece?.Diameter, out jaw) :
            ForwarderLoading.Target(unloading ? bunk : ground, unloading ? ground : bunk, phase, out jaw,
                unloading ? deckUp : up, unloading ? up : deckUp, work.Skidder, work.Piece?.Diameter ?? .4f,
                // From the second row of bays on, the stem comes over the full bays in front.
                StackIndex(work) >= 42 ? ForwarderLoading.Slot(20, false).Z : 0);
        // A log has no preferred end. Turn through the smaller angle, while clear of the stakes.
        Vector3 deckAxis = deck.Row0.Xyz;
        Vector3 from = unloading ? deckAxis : pile.Row0.Xyz;
        Vector3 to = unloading ? pile.Row0.Xyz : deckAxis;
        if (Vector3.Dot(from, to) < 0) {
            if (unloading) to = -to;
            else from = -from;
        }
        float turn = work.ProcessorDrop ? Swing(phase) : Ease((phase - .44f) / .14f);
        var axis = Vector3.Lerp(from, to, turn).Normalized();
        float offset = 0;
        if (work.Skidder) {
            offset = Math.Max(0, length * .5f - .35f);
            // Raise the gripped butt first. Keep the trailing end low while clearing adjacent stems.
            float lifted = Ease((phase - .32f) / .12f) - Ease((phase - .58f) / .13f);
            axis = (axis + Vector3.UnitZ * (.22f * lifted * length / CutLog.Metres)).Normalized();
        }
        return new(Vector3.TransformPosition(target * Scale, front), axis, jaw) { GripOffset = offset };
    }

    private static float Swing(float phase) => phase < .85f ? Ease((phase - .41f) / .21f) : 1 - Ease((phase - .85f) / .15f);

    // Swing around the front corner at stack height, never over the cab.
    private static Vector3 LowTransfer(Vector3 pickup, Vector3 drop, float phase, int stackIndex, float? diameter, out float jaw)
    {
        float close = Ease((phase - .23f) / .09f);
        float release = Ease((phase - .71f) / .06f);
        jaw = .62f * (1 - close + release);
        float clearance = diameter is { } d ? Math.Max(.85f, d + .25f) : .47f;
        float z = Math.Max(1.05f, Math.Max(pickup.Z, drop.Z) + clearance);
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

    // Keep the head housing and the output side of the saw off the soil during feeding.
    internal static float FeedLift(float radius) => Math.Max(0, 1.05f * Scale - radius);

    /// <summary>A tree felled by hand: it tips over its stump, faster and faster, and slides off it as it comes down.</summary>
    internal static (Vector3 Butt, Vector3 Tip) Toppling(Vector3 stump, Vector3 groundButt, Vector3 groundTip, float progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        var delta = groundTip - groundButt;
        float lying = MathF.Atan2(delta.Xy.Length, delta.Z), angle = lying * MathF.Pow(Math.Min(1, progress / .86f), 2.7f);
        // It touches down, rocks once and lies still.
        if (progress > .86f) angle -= .035f * MathF.Sin((progress - .86f) / .14f * MathF.PI) * (1 - progress) / .14f;
        var butt = Vector3.Lerp(stump, groundButt, Ease((progress - .62f) / .24f));
        var flat = delta.Xy.Normalized();
        return (butt, butt + new Vector3(flat.X * MathF.Sin(angle), flat.Y * MathF.Sin(angle), MathF.Cos(angle)) * delta.Length);
    }

    internal static (Vector3 Butt, Vector3 Tip) Falling(ProcessorStem stem, Vector3 groundButt, Vector3 groundTip, float radius)
    {
        float progress = (float)(1 - stem.FallRemaining / ProcessorStem.FallSeconds);
        Vector3 origin = stem.Point - Vector3.UnitZ * (ProcessorStem.GripHeight - WorldScale.SawHeight);
        // Lifted clear of the stump, carried upright to the working place, tipped over only there.
        float lift = Ease(progress / .12f) * (1 - Ease((progress - .78f) / .22f));
        Vector3 butt = Vector3.Lerp(origin, groundButt, Ease((progress - .12f) / .43f))
            + Vector3.UnitZ * (.28f * WorldScale.MetresToWorld * lift);
        butt.Z += FeedLift(radius) * Ease((progress - .55f) / .45f);
        Vector3 delta = groundTip - groundButt;
        float angle = MathF.Atan2(delta.Xy.Length, delta.Z) * Ease((progress - .55f) / .45f);
        Vector3 axis = new(stem.DirectionX * MathF.Sin(angle), stem.DirectionY * MathF.Sin(angle), MathF.Cos(angle));
        return (butt, butt + axis * delta.Length);
    }
}
