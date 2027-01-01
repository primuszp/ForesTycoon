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
    /// <summary>What the crane slews about: the turntable on the deck, or the loader standing beside the truck (its ground point).</summary>
    internal Vector3 Post { get; private init; }
    /// <summary>0 with the claws round the wood, 1 wide open.</summary>
    internal float Opening { get; private init; }
    internal const float LoaderScale = 1.28f;
    /// <summary>Where a loader keeps its closed grapple between two trucks, metres ahead of its column.</summary>
    internal const float LoaderRest = 4;
    private const float Reach = 16;
    /// <summary>A crane at the tail stands this far behind the logs, metres.</summary>
    private const float RearPost = 1.15f;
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
        bool rear = load.Kind == TruckKind.CraneRear;
        if (!tandem) origin.X = rear ? cargo.Min.X - RearPost / metres : cargo.Max.X;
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
            Bay = tandem ? size.X / 4 : 0, Centre = tandem ? 0 : rear ? size.X / 2 + RearPost : -size.X / 2,
            Length = Math.Min(5, tandem ? size.X / 2 - .7f : size.X - .5f)
        };
        int lifts = tandem ? 4 : 2;
        float fill = Math.Clamp(load.Fill, 0, 1) * lifts;
        var home = deck.Seat(0) with { Y = 0, Z = 1.86f };
        if (load.State is not (VehicleTransportState.Loading or VehicleTransportState.Unloading) || load.BatchFill <= 0 || !load.Crane && !load.Loader)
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
        var pile = Landing(map, load, frame, height, volume, out float yaw, out var post);
        if (load.Loader) home = post + new Vector3(LoaderRest, 0, 1.4f);
        deck = deck with { Post = post, Apron = pile, Last = last, GripOffset = offset, GripWidth = gripWidth };
        var pose = deck.Transfer(lift, loading, phase, pile, yaw, home, load.Yard);
        int moving = held ? pieces : 0;
        return pose with { Resting = resting, Held = moving,
            Visible = load.Yard ? (int)MathF.Ceiling(total * count) : resting + moving };
    }

    private static Vector3 Landing(TerrainMap map, TruckLoad load, Matrix4 frame, float height, float volume, out float yaw, out Vector3 post)
    {
        var inverse = frame.Inverted();
        yaw = 0; post = default;
        if (!map.TryGetPlotMiddle(load.Site, out var centre)) return new(0, 6, height - 1.6f);
        var pile = load.Yard || load.Intake ? TimberFrames.Yard(map, centre) : TimberFrames.Stack(map, load.Site);
        // The wood goes from the last bay; a crane that cannot reach that takes the nearest one.
        int bays = load.Yard ? 1 : (Math.Clamp(ForwarderLoading.Count(volume), 1, load.Intake ? ForwarderLoading.YardLogs : 126) + 20) / 21;
        Vector3 Bay(int bay) => Vector3.TransformPosition((ForwarderLoading.Slot(bay * 21, false, load.Intake) with { Y = load.Intake ? 0 : bay / 2 * ForwarderLoading.RowPitch, Z = 0 }) * Scale, pile * inverse);
        var p = Bay(bays - 1);
        for (int bay = 0; bay < bays - 1 && p.Xy.Length > Reach; bay++) if (Bay(bay).Xy.Length < p.Xy.Length) p = Bay(bay);
        // Mill tile centres can lie inside the building. Lower onto its roadside apron.
        if (load.Yard || p.Xy.Length > Reach) {
            float side = p.Y < 0 ? -1 : 1;
            post = load.Loader ? Beside(new(0, side * 6.9f, 0)) : default;
            return Ground(new(0, side * (load.Loader ? 4 : 6), 0)) + Vector3.UnitZ * height;
        }
        if (load.Loader) post = Beside(new(p.X / 2, p.Y / 2, 0));
        Vector3 Beside(Vector3 at) => Ground(load.Pedestal is { } column ? Vector3.TransformPosition(new(column.X, column.Y, frame.Row3.Z), inverse) : at);
        Vector3 Ground(Vector3 at)
        {
            var ground = Vector3.TransformPosition(at, frame);
            if (map.TryGetSurfaceZ(ground.X, ground.Y, out float z)) ground.Z = z;
            return Vector3.TransformPosition(ground, inverse);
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
        float shut = ForwarderLoading.ClosedJaw(GripWidth / LoaderScale), jaw = .69f + (shut - .69f) * close;
        if (first) jaw *= Ease(0, .13f);
        if (final) jaw *= 1 - Ease(.87f, 1);
        // A single smooth empty return joins consecutive grabs. Stow only once at departure.
        Vector3 Carry(float t) => deck.Swing(Pick(lift), Drop(lift), t, .32f, .71f, out _);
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
        return this with { Grip = Matrix4.CreateRotationZ(angle) * sway * Matrix4.CreateTranslation(at), Jaw = jaw,
            Opening = Math.Clamp((jaw - shut) / (.69f - shut), 0, 1) };
    }

    // Slew about the column, lifting clear of the stakes before crossing them.
    private Vector3 Swing(Vector3 a, Vector3 b, float phase, float start, float end, out float turn)
    {
        a.Xy -= Post.Xy; b.Xy -= Post.Xy;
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
        return new(Post.X + MathF.Cos(angle) * radius, Post.Y + MathF.Sin(angle) * radius, z);
    }
}
