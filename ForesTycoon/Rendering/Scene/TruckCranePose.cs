using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

// All crane and log coordinates are metres from the turntable on the load deck.
// The same pose drives the grapple, the carried bundle and both rendering passes.
internal readonly record struct TruckCranePose
{
    internal Matrix4 Frame { get; init; }
    internal Matrix4 Grip { get; init; }
    internal float Jaw { get; init; }
    internal int Resting { get; init; }
    internal int Held { get; init; }
    internal int Visible { get; init; }
    private Vector3 Apron { get; init; }
    private Vector3 GripOffset { get; init; }
    private float GripWidth { get; init; }
    private int Last { get; init; }
    internal int PerLift { get; init; }
    internal float Diameter { get; init; }
    internal float Length { get; init; }
    private float Width { get; init; }
    private float Bay { get; init; }
    private float Centre { get; init; }
    private float Height { get; init; }
    internal const float LoaderScale = 1.28f;
    private const float Scale = WorldScale.MetresToWorld;

    internal Vector3 Seat(int lift) => new(Centre + (lift < 2 ? -Bay : Bay),
        (lift % 2 == 0 ? -.25f : .25f) * Width, Height);

    // Put each successive bundle alongside the previous one at the mill intake.
    private Vector3 ReceivingSlot(int lift)
    {
        int n = Last - lift;
        return Apron + new Vector3(0, (n % 2 == 0 ? -.25f : .25f) * Width, (n / 2) * Height * 2);
    }

    internal Matrix4 Log(int index)
    {
        int lift = index / PerLift;
        var slot = LogBundle.Packed(Width / 2, Diameter / 2, index % PerLift);
        var support = index < Resting ? Matrix4.CreateTranslation(Seat(lift)) :
            index < Resting + Held ? Grip : Matrix4.CreateTranslation(ReceivingSlot(lift));
        var local = new Vector3(0, slot.X, slot.Y - Height);
        if (lift == Last && index >= Resting && index < Resting + Held) local -= GripOffset;
        return Matrix4.CreateTranslation(local) * support * Frame;
    }

    internal static TruckCranePose Sample(BodyBounds cargo, Matrix4 bed, TerrainMap map, TruckLoad load)
    {
        float metres = bed.Row0.Xyz.Length / Scale;
        Vector3 size = (cargo.Max - cargo.Min) * metres;
        bool tandem = size.X > 8;
        var origin = (cargo.Min + cargo.Max) / 2;
        origin.Z = cargo.Min.Z;
        if (!tandem) origin.X = cargo.Max.X;
        var frame = bed.ClearScale();
        frame.Row3 = new(Vector3.TransformPosition(origin, bed), 1);
        frame = Matrix4.CreateScale(Scale) * frame;

        float width = Math.Clamp(size.Y, 1.08f, 2.1f);
        float diameter = Math.Clamp(load.Diameter > 0 ? load.Diameter : .36f, .18f, width / 6);
        int columns = (int)(width / (2 * diameter) + .001f);
        int rows = Math.Max(2, (int)MathF.Round(width / (2 * diameter)));
        int count = columns * rows - (width / 2 < (columns + .5f) * diameter ? rows / 2 : 0);
        float height = diameter * (.5f + (rows - 1) * MathF.Sqrt(3) / 4);
        var deck = new TruckCranePose {
            Frame = frame, PerLift = count, Diameter = diameter, Height = height, Width = width,
            Bay = tandem ? size.X / 4 : 0, Centre = tandem ? 0 : -size.X / 2,
            Length = Math.Min(5, tandem ? size.X / 2 - .7f : size.X - .5f)
        };
        int lifts = tandem ? 4 : 2;
        float fill = Math.Clamp(load.Fill, 0, 1) * lifts;
        var home = deck.Seat(0) with { Y = 0, Z = 1.86f };
        if (load.State is not (VehicleTransportState.Loading or VehicleTransportState.Unloading) || load.BatchFill <= 0)
            return deck with { Grip = Matrix4.CreateTranslation(home), Resting = (int)MathF.Ceiling(fill * count),
                Visible = (int)MathF.Ceiling(fill * count) };

        bool loading = load.State == VehicleTransportState.Loading;
        float total = Math.Clamp(load.BatchFill * lifts, fill, lifts);
        int last = Math.Max(0, (int)MathF.Ceiling(total) - 1);
        // Divide the available time equally. A lone final log needs the same swing
        // as a full grapple and must not flick across the screen in a single tick.
        float clock = fill / total * (last + 1);
        int lift = Math.Clamp(loading ? (int)clock : (int)MathF.Ceiling(clock) - 1, 0, last);
        int finalCount = (int)MathF.Ceiling((total - last) * count);
        float phase = Math.Clamp(clock - lift, 0, 1);
        if (!loading) phase = 1 - phase;
        int pieces = lift == last ? finalCount : count;
        // Centre the claws over the actual occupied seats of an incomplete grab.
        float gripWidth = width * .46f;
        Vector3 offset = default;
        if (finalCount < count) {
            var low = Vector2.PositiveInfinity;
            var high = Vector2.NegativeInfinity;
            for (int i = 0; i < finalCount; i++) {
                var slot = LogBundle.Packed(width / 2, diameter / 2, i);
                low = Vector2.ComponentMin(low, slot);
                high = Vector2.ComponentMax(high, slot);
            }
            var centre = (low + high) / 2;
            offset = new(0, centre.X, centre.Y - height);
            if (lift == last) gripWidth = high.X - low.X + diameter;
        }
        int resting = lift * count;
        if (loading ? phase >= ForwarderLoading.Release : phase < ForwarderLoading.Grip) resting += pieces;
        bool held = phase >= ForwarderLoading.Grip && phase < ForwarderLoading.Release;

        // Reconstruct the amount at the start of this grab. The inventory moves
        // continuously, but its contact must not slide as the claws close.
        float before = (lift + (loading ? 0 : 1)) * load.BatchFill * load.Capacity / (last + 1);
        float volume = load.SiteVolume + load.Amount - before;
        var pile = Landing(map, load, frame, height, volume, out float yaw);
        deck = deck with { Apron = pile, Last = last, GripOffset = offset, GripWidth = gripWidth };
        var pose = deck.Transfer(lift, loading, phase, pile, yaw, home, load.Yard);
        int moving = held ? pieces : 0;
        return pose with { Resting = resting, Held = moving,
            Visible = load.Yard ? (int)MathF.Ceiling(total * count) : resting + moving };
    }

    private static Vector3 Landing(TerrainMap map, TruckLoad load, Matrix4 frame, float height, float volume, out float yaw)
    {
        var inverse = frame.Inverted();
        yaw = 0;
        if (!map.TryGetTileCenter(load.Site, out var centre)) return new(0, 6, height - 1.6f);
        var pile = load.Yard ? TimberFrames.Yard(map, centre) : TimberFrames.Stack(map, load.Site);
        var p = Vector3.TransformPosition(pile.Row3.Xyz, inverse);
        // Mill tile centres can lie inside the building. Lower onto its roadside apron.
        if (load.Yard || p.Xy.Length > 16) {
            var side = new Vector3(0, p.Y < 0 ? -6 : 6, 0);
            var ground = Vector3.TransformPosition(side, frame);
            if (map.TryGetSurfaceZ(ground.X, ground.Y, out float z)) ground.Z = z;
            return Vector3.TransformPosition(ground, inverse) + Vector3.UnitZ * height;
        }
        var axis = Vector3.TransformVector(pile.Row0.Xyz, inverse);
        yaw = MathF.Atan2(axis.Y, axis.X);
        if (Math.Abs(yaw) > MathF.PI / 2) yaw -= MathF.CopySign(MathF.PI, yaw);
        var across = Vector3.TransformVector(pile.Row1.Xyz, inverse).Normalized();
        p -= across * MathF.CopySign(.45f, Vector3.Dot(across, p));
        float top = ForwarderLoading.Slot(Math.Min(20, ForwarderLoading.Count(volume) - 1), false).Z + .2f;
        return p + Vector3.UnitZ * Math.Max(height, top - height);
    }

    private TruckCranePose Transfer(int lift, bool loading, float phase, Vector3 pile, float yaw, Vector3 home, bool yard)
    {
        var deck = this;
        Vector3 Pick(int i) => loading ? pile : deck.Seat(i) + (i == deck.Last ? deck.GripOffset : default);
        Vector3 Drop(int i) => (loading ? deck.Seat(i) : yard ? deck.ReceivingSlot(i) : pile) +
            (i == deck.Last && (loading || yard) ? deck.GripOffset : default);
        int step = loading ? 1 : -1;
        bool first = loading ? lift == 0 : lift == Last;
        bool final = loading ? lift == Last : lift == 0;
        float pickYaw = loading ? yaw : 0, dropYaw = loading ? 0 : yaw;
        float Ease(float a, float b) => TimberHandlingPose.Ease((phase - a) / (b - a));
        float close = Ease(.24f, .32f) - Ease(.71f, .77f);
        float jaw = .69f + (ForwarderLoading.ClosedJaw(GripWidth / LoaderScale) - .69f) * close;
        if (first) jaw *= Ease(0, .13f);
        if (final) jaw *= 1 - Ease(.87f, 1);
        // A single smooth empty return joins consecutive grabs. Stow only once at departure.
        Vector3 Carry(float t) => Swing(Pick(lift), Drop(lift), t, .32f, .71f, out _);
        Vector3 at;
        float angle;
        if (phase < .24f) {
            at = Swing(first ? home : Drop(lift - step), Pick(lift), phase, first ? 0 : -.23f, .24f, out float turn);
            angle = MathHelper.Lerp(first ? 0 : dropYaw, pickYaw, turn);
        } else if (phase > .77f) {
            at = Swing(Drop(lift), final ? home : Pick(lift + step), phase, .77f, final ? 1 : 1.24f, out float turn);
            angle = MathHelper.Lerp(dropYaw, final ? 0 : pickYaw, turn);
        } else {
            at = Swing(Pick(lift), Drop(lift), phase, .32f, .71f, out float turn);
            angle = MathHelper.Lerp(pickYaw, dropYaw, turn);
        }
        var sway = TimberSway.Turn(TimberSway.Lean(Carry, phase, .32f, 1.8f));
        at += (Vector3.UnitZ - sway.Row2.Xyz) * (TimberSway.Hanger * LoaderScale);
        return this with { Grip = Matrix4.CreateRotationZ(angle) * sway * Matrix4.CreateTranslation(at), Jaw = jaw };
    }

    // Slew about the column, lifting clear of the stakes before crossing them.
    private static Vector3 Swing(Vector3 a, Vector3 b, float phase, float start, float end, out float turn)
    {
        float t = (phase - start) / (end - start);
        turn = TimberHandlingPose.Ease((t - .17f) / .66f);
        float high = Math.Max(3.35f, Math.Max(a.Z, b.Z) + .65f);
        float z = MathHelper.Lerp(a.Z, high, TimberHandlingPose.Ease(t / .28f));
        z = MathHelper.Lerp(z, b.Z, TimberHandlingPose.Ease((t - .72f) / .28f));
        float yaw = MathF.Atan2(a.Y, a.X);
        float delta = MathF.IEEERemainder(MathF.Atan2(b.Y, b.X) - yaw, MathF.Tau);
        // Retract on the way in, extend on the way out. Sweeping at full
        // radius would send the load over the cab and across the road.
        float angle = yaw + delta * turn;
        float near = Math.Min(a.Xy.Length, b.Xy.Length);
        float inward = TimberHandlingPose.Ease((t - .08f) / .65f);
        float outward = TimberHandlingPose.Ease((t - .27f) / .65f);
        float radius = near + (a.Xy.Length - near) * (1 - inward) + (b.Xy.Length - near) * outward;
        return new(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, z);
    }
}
