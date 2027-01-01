using System;
using OpenTK.Mathematics;

namespace ForesTycoon;

partial class ForestryLogistics
{
    private readonly TimberObstacles contacts = new();
    private const float ToolScale = TimberHandlingPose.Scale;

    private bool Obstructed(ForestMachine m)
    {
        Status = $"{MachineName(m)} vár, mert egy gép vagy faanyag akadályozza a mozdulatot.";
        return false;
    }

    // Retry a blocked fall once a second. After ten seconds allow contact with timber
    // left in a dense stand, but still check the complete sweep against other machines.
    private const int StemRetry = 30, StemPatience = 300;

    private static bool DenseStand(ForestMachine m, ulong stem) =>
        m.StemWaitStem == stem && m.StemWait >= StemPatience;

    private bool WaitForStem(ForestMachine m, ulong stem)
    {
        if (m.StemWaitStem != stem) { m.StemWaitStem = stem; m.StemWait = 0; }
        m.StemWait++;
        return Obstructed(m);
    }

    private static TimberBody AtFall(ProcessorStem stem, (Vector3 Butt, Vector3 Tip, float Radius) log, double remaining)
    {
        var (butt, tip) = TimberHandlingPose.Falling(stem with { FallRemaining = remaining }, log.Butt, log.Tip, log.Radius);
        return new(butt, tip, log.Radius);
    }

    // Include neighbouring tiles: a stem can reach across a stand boundary.
    // ownBody false: the stem in the processor's own head. On a slope a thick standing stem already touches the
    // pitched chassis box, and no direction would ever be free; the half circle ahead keeps the fall off the machine.
    private void GatherTimber(ForestMachine actor, ulong exclude = 0, bool standing = false, bool lying = true, bool ownBody = true, int ownPile = -1, int around = -1)
    {
        contacts.Clear();
        if (around < 0) around = actor.Tile;
        if (exclude != 0 && DenseStand(actor, exclude)) {
            GatherMachines(actor, ownBody: false, otherMachinesOnly: true);
            return;
        }
        int n = terrain.TilesPerSide, x = around % n, y = around / n;
        for (int u = Math.Max(0, y - 3); u <= Math.Min(y + 3, n - 1); u++)
            for (int v = Math.Max(0, x - 3); v <= Math.Min(x + 3, n - 1); v++) {
                int id = u * n + v;
                if (!forest.IndividualTrees.TryGet(id, out var patch)) continue;
                var tile = terrain.Tiles[id];
                if (lying && patch.Logs != null) foreach (var log in patch.Logs) {
                    if (log.Tree.Id == exclude) continue;
                    var ground = terrain.GroundLogPlacement(tile, log);
                    var body = new TimberBody(ground.Butt, ground.Tip, ground.Radius);
                    foreach (var other in Machines)
                        if (other.ProcessorStem is { HeldAfterCut: true } falling && falling.Id == log.Tree.Id)
                            body = AtFall(falling, ground, falling.FallRemaining);
                    contacts.Add(body);
                }
                if (!standing) continue;
                for (int i = 0; i < patch.Count; i++) {
                    var tree = patch.Trees[i];
                    if (tree.Id == exclude) continue;
                    TerrainMap.SurfacePoint(tile, tree.U, tree.V, out var a, out var b, out var c);
                    var dimensions = tree.At(forest.ForestYear);
                    contacts.Add(new(new(a,b,c), new(a,b,c + dimensions.Height * WorldScale.MetresToWorld),
                        dimensions.Diameter * WorldScale.MetresToWorld * .5f));
                }
            }

        bool picking = actor.State == ForestMachineState.Loading && actor.LogTransferVolume == 0;
        foreach (var stack in Stacks) {
            if (stack.Tile == ownPile) continue;
            // Keep the landing clear even before the processor delivers its first load.
            float stock = standing ? Math.Max(stack.Volume, 6 * ForwarderLoading.LogVolume) : stack.Volume;
            if (stock > 0) AddPieces(TimberFrames.Stack(terrain, stack.Tile), stock, false, false, picking && actor.Source == stack,
                pieces: stack.Pieces, skipIndex: stack.TopIndex(actor.DestinationGrade));
        }
        foreach (var mill in Mills)
            if (mill.Stock > 0) AddPieces(TimberFrames.Yard(terrain, mill.Position), (float)mill.Stock, false, false, false, yard: true);
        GatherMachines(actor, ownBody);
    }

    private void GatherMachines(ForestMachine actor, bool ownBody, bool otherMachinesOnly = false)
    {
        foreach (var m in Machines) {
            if (m == actor && otherMachinesOnly) continue;
            if (m != actor && m.Kinematics == null && m.State == ForestMachineState.Parked) continue;
            var work = WorkAnimationSample.Capture(m, this);
            var frames = TimberFrames.For(terrain, m, work);
            if (m != actor || ownBody) contacts.Machine(m.Kind, frames.Front, frames.Trailer, m.Skidder);
            bool processor = m.Kind == ForestMachineKind.Harvester;
            bool taking = m == actor && work.State == ForestMachineState.Unloading && !work.Held;
            AddPieces(processor ? TimberHandlingPose.ProcessorLoadFrame(frames.Front, work) : frames.Trailer, work.BunkVolume, true, processor, taking, dragged: m.Skidder, pieces: m.Pieces.AsSpan(0,
                m.Pieces.Length - (work.ProcessorDrop && work.Held && work.Piece.HasValue ? 1 : 0)));
            if (m == actor || !work.Held) continue;
            var grip = TimberHandlingPose.Transfer(work, work.Time, frames.Front, frames.Trailer, frames.Pile);
            contacts.Add(TimberBody.Piece(grip.Contact, grip.Axis, work.Piece?.Fraction ?? ForwarderLoading.LogFraction(work.HeldVolume, 0), work.Piece?.Diameter ?? .4f));
        }
    }

    private void AddPieces(Matrix4 frame, float volume, bool deck, bool processor, bool skipTop, bool yard = false, bool dragged = false,
        ReadOnlySpan<CutLog> pieces = default, int skipIndex = -1)
    {
        if (!pieces.IsEmpty) {
            volume = CutLog.Legacy(volume, pieces);
            var rack = new LogRack(deck, processor, volume);
            if (deck) skipIndex = pieces.Length - 1;
            for (int i = 0; i < pieces.Length; i++) {
                var log = pieces[i];
                var slot = rack.Place(log);
                if (dragged) slot = TimberHandlingPose.DragSeat(slot, log.Length);
                if (skipTop && i == skipIndex) continue;
                contacts.Add(TimberBody.Piece(Vector3.TransformPosition(slot * ToolScale, frame), frame.Row0.Xyz, log.Fraction, log.Diameter));
            }
            if (skipIndex >= 0) skipTop = false;
        }
        int count = ForwarderLoading.Count(volume) - (skipTop ? 1 : 0);
        if (!deck) count = Math.Min(126, count);
        for (int i = 0; i < count; i++) {
            var slot = processor ? TimberHandlingPose.ProcessorSlot(i) : ForwarderLoading.Slot(i, deck, yard);
            if (dragged) slot = TimberHandlingPose.DragSeat(slot, CutLog.Metres * ForwarderLoading.LogFraction(volume, i));
            contacts.Add(TimberBody.Piece(Vector3.TransformPosition(slot * ToolScale, frame),
                frame.Row0.Xyz, ForwarderLoading.LogFraction(volume, i)));
        }
    }

    private bool ClearFall(ProcessorStem stem, (Vector3 Butt, Vector3 Tip, float Radius) log, double from, double to)
    {
        var last = AtFall(stem, log, from);
        int steps = Math.Max(1, (int)Math.Ceiling(64 * (from - to) / ProcessorStem.FallSeconds));
        for (int i = 1; i <= steps; i++) {
            var next = AtFall(stem, log, from + (to - from) * i / steps);
            if (contacts.BlocksSweep(last, next)) return false;
            last = next;
        }
        return true;
    }

    private bool FindClearFall(ForestMachine m, ProcessorStem target, ref float angle, out float carryX, out float carryY)
    {
        // The head brings the stem straight in along the boom to the working place.
        var away = target.Metres - m.Kinematics.Units[0].Axle;
        double far = away.Length, pull = far > ProcessorWorkPlace ? (ProcessorWorkPlace - far) / far * WorldScale.MetresToWorld : 0;
        carryX = (float)(away.X * pull); carryY = (float)(away.Y * pull);
        if (!forest.IndividualTrees.TryGet(m.Tile, out var patch)) return false;
        int index = Array.FindIndex(patch.Trees, 0, patch.Count, t => t.Id == target.Id);
        if (index < 0) return false;
        var tree = patch.Trees[index].Settle(forest.ForestYear);
        // Nearest free direction to the preferred one, anywhere in the half circle ahead of the machine.
        // A stem lying across the road is the last resort. In a closed stand no direction is free of standing
        // crowns: the stem then brushes past them, clear of machines and lying timber.
        // Waiting, the search runs once a second: it walks every stem of the surrounding tiles.
        if (m.StemWaitStem == target.Id && m.StemWait % StemRetry != 0) return WaitForStem(m, target.Id);
        foreach (bool crowns in DenseStand(m, target.Id) ? new[] { false } : new[] { true, false })
        foreach (bool road in new[] { false, true })
        for (int i = 0; i < 31; i++) {
            if (i == 0 && !road) GatherTimber(m, target.Id, standing: crowns, ownBody: false);
            float turn = ((i + 1) / 2) * (i % 2 == 0 ? 1 : -1) * MathF.PI / 18;
            if (Math.Abs(ProcessorStem.SideFall + turn) > MathF.PI / 2) continue;
            float candidate = angle + turn;
            var log = new GroundTimber(tree, ForestTree.Volume(tree.Dimensions), candidate, carryX, carryY);
            var falling = target with { DirectionX = MathF.Cos(candidate), DirectionY = MathF.Sin(candidate) };
            var lying = terrain.GroundLogPlacement(terrain.Tiles[m.Tile], log);
            if (LiesOnRoad(lying.Butt, lying.Tip) != road || !ClearFall(falling, lying, ProcessorStem.FallSeconds, 0)) continue;
            angle = candidate;
            return true;
        }
        return WaitForStem(m, target.Id);
    }

    private bool LiesOnRoad(Vector3 butt, Vector3 tip) => LiesOn(butt, tip, (_, _, _) => false);

    // On a road, or where the caller says a stem must not lie either.
    private bool LiesOn(Vector3 butt, Vector3 tip, Func<int, float, float, bool> closed)
    {
        int steps = Math.Max(1, (int)Math.Ceiling((tip - butt).Length / terrain.TileWidth * 4));
        for (int i = 0; i <= steps; i++) {
            var at = Vector3.Lerp(butt, tip, (float)i / steps);
            if (terrain.TryGetTileCoordinates(at.X, at.Y, out int u, out int v, out double a, out double b) &&
                (terrain.IsRoadTile(u * terrain.TilesPerSide + v) || closed(u * terrain.TilesPerSide + v, (float)a, (float)b))) return true;
        }
        return false;
    }

    private bool CanLowerStem(ForestMachine m, ProcessorStem stem, double dt)
    {
        if (!forest.IndividualTrees.TryGet(m.Tile, out var patch) || patch.Logs == null) return true;
        foreach (var log in patch.Logs) {
            if (log.Tree.Id != stem.Id) continue;
            GatherTimber(m, stem.Id, ownBody: false);
            return ClearFall(stem, terrain.GroundLogPlacement(terrain.Tiles[m.Tile], log), stem.FallRemaining,
                Math.Max(0, stem.FallRemaining - dt)) || WaitForStem(m, stem.Id);
        }
        return true;
    }

    private bool CanFeedStem(ForestMachine m, ProcessorStem stem)
    {
        if (stem.Id == 0) return true;
        GatherTimber(m, stem.Id);
        float radius = Math.Max(.04f, stem.Diameter * WorldScale.MetresToWorld * .5f);
        var centre = stem.Point + new Vector3(stem.DirectionX, stem.DirectionY, 0) * (ProcessorStem.GripHeight - WorldScale.SawHeight);
        if (stem.HeldAfterCut) centre.Z += TimberHandlingPose.FeedLift(radius);
        return !contacts.BlocksSweep(new(centre + Vector3.UnitZ * .4f, centre + Vector3.UnitZ * .4f, radius),
            new(centre, centre, radius)) || WaitForStem(m, stem.Id);
    }

    // A log held up for ten seconds goes past the wood in the way, and after as long as any other knot past a machine too:
    // a stem nobody fetches, or two that wait for each other, would hold the crane for good.
    internal bool CanMoveTimber(ForestMachine m, double dt)
    {
        if (m.WorkTime <= 0) m.Blocked = 0;
        if (m.Blocked > VehicleSystem.KnotSeconds || TimberMoves(m, dt)) return true;
        m.Blocked += dt;
        return false;
    }

    private bool TimberMoves(ForestMachine m, double dt)
    {
        var work = WorkAnimationSample.Capture(m, this);
        bool unloading = work.State == ForestMachineState.Unloading;
        float volume = work.Piece?.Volume ?? (work.Held ? work.HeldVolume : ForwarderLoading.TopPiece(unloading ? work.Cargo : work.StackVolume));
        if (volume <= .0001f || work.Time >= work.Release * work.CycleDuration) return true;
        float Phase(double t) => ForwarderLoading.AnimationPhase(work.Phase(t), work.Grip, work.Release);
        float from = Phase(work.Time), to = Math.Min((float)ForwarderLoading.Release, Phase(work.Time + dt));
        if (to < .15f) return true;
        // A shared pile has one active lifting zone. Claim it before either jaw closes.
        foreach (var other in Machines) {
            if (m == other || other.LogCycleDuration <= 0 ||
                other.State is not (ForestMachineState.Loading or ForestMachineState.Unloading)) continue;
            var move = WorkAnimationSample.Capture(other, this);
            float progress = move.TransferPhase(move.Time);
            if (move.StackTile == work.StackTile && progress >= .15f && progress < (float)ForwarderLoading.Release &&
                (from < .15f || other.Id < m.Id && !work.Held)) return Obstructed(m);
        }
        // Only the processor clears felled stems: one lying across its landing must not stop the delivery for good.
        // The pile a machine is adding to never stops its own next log: on a slope the tilted pile and the machine's
        // frame drift a few centimetres apart, and the second log then touched the first for good.
        // A winch drags its stem over the other wood: only another machine in the way stops it.
        if (m.Skidder || m.Blocked > StemPatienceSeconds) { contacts.Clear(); GatherMachines(m, ownBody: false, otherMachinesOnly: true); }
        else GatherTimber(m, lying: m.Kind != ForestMachineKind.Harvester, ownPile: unloading ? work.StackTile : -1);
        var frames = TimberFrames.For(terrain, m, work);
        TimberBody At(float phase) {
            var grip = TimberHandlingPose.Transfer(work, work.Time, frames.Front, frames.Trailer, frames.Pile, phase);
            return phase < (float)ForwarderLoading.Grip ? new(grip.Grasp, grip.Grasp, Math.Min(.178f, (work.Piece?.Diameter ?? .4f) / 2) * ToolScale) :
                TimberBody.Piece(grip.Contact, grip.Axis, work.Piece?.Fraction ?? ForwarderLoading.LogFraction(volume, 0), work.Piece?.Diameter ?? .4f);
        }
        float phase = Math.Max(.15f, from);
        while (phase < to) {
            float next = Math.Min(to, phase + .0125f);
            if (phase < (float)ForwarderLoading.Grip) next = Math.Min(next, (float)ForwarderLoading.Grip);
            if (contacts.BlocksSweep(At(phase), At(next))) return Obstructed(m);
            phase = next;
        }
        return true;
    }
}
