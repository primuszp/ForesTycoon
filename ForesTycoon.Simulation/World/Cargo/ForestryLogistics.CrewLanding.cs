using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

// At the landing: the bucker lets the stems go, the machine leaves, and he saws them into five-metre logs for the pile.
partial class ForestryLogistics
{
    internal const double UnhookSeconds = 3.2, BuckSeconds = 4.2;
    private const double BuckerStand = .72, LaidApart = .5;

    /// <summary>Lets go of one stem after the other; true once the machine is empty.</summary>
    private bool UnhookStep(ForestMachine machine, double dt, double hands)
    {
        var crew = machine.Crew; var man = crew.Bucker;
        if (machine.Pieces.Length == 0) {
            // Loose wood has no stem to saw.
            if (machine.Cargo > .0001f) { Receive(machine.Destination, machine.Cargo, machine.CargoValue, machine.Grades); BookCarry(machine, machine.Cargo); machine.LogContacts++; }
            machine.Cargo = 0; machine.CargoValue = 0; machine.Grades = default; machine.FollowedTreeInLoad = 0;
            crew.Roped.Clear(); crew.Winched = 0;
            if (man.Task != CrewTask.Idle) man.Begin(CrewTask.Idle);
            return true;
        }
        var stem = LaidDown(machine);
        if (man.Task == CrewTask.Unhook) {
            if ((man.Time += hands) < UnhookSeconds) return false;
            var volume = (float)stem.Pieces.Sum(p => p.Grades.Total.Volume); var value = stem.Pieces.Sum(p => p.Grades.Total.Value);
            machine.Pieces = machine.Pieces[stem.Pieces.Length..];
            machine.Cargo = Math.Max(0, machine.Cargo - volume); machine.CargoValue = Math.Max(0, machine.CargoValue - value);
            foreach (var piece in stem.Pieces) machine.Grades -= piece.Grades;
            BookCarry(machine, volume);
            crew.Landed.Add(stem);
            machine.LogContacts++;
            man.Begin(CrewTask.Idle);
            return false;
        }
        if (man.Task != CrewTask.Walk) man.Begin(CrewTask.Walk);
        if (man.Goal == null) {
            var (hooked, far) = TipFirst(crew, stem.Pieces[0].TreeId) ? (stem.Tip, stem.Butt) : (stem.Butt, stem.Tip);
            var along = far - hooked; double yaw = Math.Atan2(along.Y, along.X);
            var at = hooked + PlanPoint.Forward(yaw) * .35;
            double side = (man.At - at).Dot(PlanPoint.Left(yaw)) < 0 ? -1 : 1;
            man.Goal = at + PlanPoint.Left(yaw) * (side * (.41 + stem.Pieces[0].Diameter * .5));
            man.Angle = VehicleKinematics.Wrap(yaw - side * Math.PI / 2);
        }
        man.Time += dt;
        if (!Walk(machine, man, man.Goal.Value, dt)) return false;
        man.Begin(CrewTask.Unhook);
        man.Yaw = man.Angle;
        return false;
    }

    private static bool TipFirst(SkidderCrew crew, ulong tree) => crew.Roped.Find(r => r.Id == tree).TipFirst;

    /// <summary>Where the first stem still on the ropes comes to rest: behind the machine, beside the ones already let go.</summary>
    internal static LandedStem LaidDown(ForestMachine machine)
    {
        var crew = machine.Crew; var rear = machine.Kinematics.Units[^1];
        var stems = Stems(machine.Pieces).ToArray();
        return LaidDown(machine, stems[0], crew.Landed.Count, crew.Landed.Count + stems.Length);
    }

    internal static LandedStem LaidDown(ForestMachine machine, ArraySegment<CutLog> stem, int index, int count)
    {
        var rear = machine.Kinematics.Units[^1];
        var back = PlanPoint.Forward(rear.Yaw) * -1;
        var end = rear.Axle + back * 1.6 + PlanPoint.Left(rear.Yaw) * ((index - (count - 1) * .5) * LaidApart);
        var far = end + back * (double)stem.Sum(p => p.Length);
        return TipFirst(machine.Crew, stem[0].TreeId) ? new([.. stem], far, end) : new([.. stem], end, far);
    }

    /// <summary>The next log of the pile would not fit.</summary>
    private bool LandingFull(ForestMachine machine) => StackAt(machine.Destination) is { Capacity: > 0 } stack &&
        stack.FreeSpace < (machine.Crew.Landed.Count > 0 ? Math.Min(machine.Crew.Landed[0].Pieces[0].Volume, stack.Capacity) : .0001f);

    /// <summary>What there is to see of a skidder's crew now.</summary>
    internal SkidderView CaptureCrew(ForestMachine machine)
    {
        var crew = machine.Crew; bool there = machine.Kinematics != null;
        var from = there ? Fairlead(machine) : default;
        var hooked = new List<RopedStem>();
        for (int i = 0; i < crew.Hooked && i < crew.Choked.Count && there; i++)
            if (Find(crew.Choked[i]) is { Id: > 0 } stem) hooked.Add(new(stem.Id, stem.At, stem.Tip, (stem.Tip - from).Length < (stem.At - from).Length, Lying(stem.Tile, stem.Id)?.Tree.Dimensions.Diameter ?? .4f));
        LandedStem[] laying = [];
        if (crew.Phase == SkidderPhase.Unhook && machine.Pieces.Length > 0 && there) {
            var stems = Stems(machine.Pieces).ToArray();
            laying = [.. stems.Select((s, i) => LaidDown(machine, s, crew.Landed.Count + i, crew.Landed.Count + stems.Length))];
        }
        return new(crew.Phase, crew.Winched, Array.ConvertAll(crew.Members, m => new CrewPose(m.Task, m.At, m.Yaw, m.Time, m.Stem, m.Tile, m.Round)),
            [.. hooked], [.. crew.Roped], laying, [.. crew.Landed]);
    }

    // He goes on by himself while the machine fetches the next load.
    private void UpdateBucker(ForestMachine machine, double dt, double hands)
    {
        var crew = machine.Crew; var man = crew.Bucker;
        if (man.Task == CrewTask.Aboard || crew.Phase == SkidderPhase.Unhook) return;
        if (crew.Landed.Count == 0) {
            if (man.Task == CrewTask.Buck || man.Task == CrewTask.Walk && crew.Phase != SkidderPhase.Finished) man.Begin(CrewTask.Idle);
            if (man.Task == CrewTask.Idle) man.Time += dt;
            return;
        }
        var stem = crew.Landed[0]; var piece = stem.Pieces[0];
        if (LandingFull(machine)) { if (man.Task != CrewTask.Idle) man.Begin(CrewTask.Idle); man.Time += dt; return; }
        var along = stem.Tip - stem.Butt; double yaw = Math.Atan2(along.Y, along.X);
        if (man.Task == CrewTask.Buck) {
            if ((man.Time += hands) < BuckSeconds) return;
            Pile();
            // The other end of the last cut is a log as well.
            if (crew.Landed.Count > 0 && crew.Landed[0] is { Pieces.Length: 1 } rest && rest.Pieces[0].TreeId == piece.TreeId) { stem = rest; piece = rest.Pieces[0]; Pile(); }
            man.Begin(CrewTask.Idle);
            return;
        }
        if (stem.Pieces.Length == 1) { Pile(); return; }   // too short to saw
        if (man.Task != CrewTask.Walk) man.Begin(CrewTask.Walk);
        if (man.Goal == null) {
            var cut = stem.Butt + PlanPoint.Forward(yaw) * piece.Length;
            var pile = Middle(machine.Destination) - cut;
            // On the side the logs do not roll to.
            double side = pile.Dot(PlanPoint.Left(yaw)) < 0 ? 1 : -1;
            man.Goal = cut + PlanPoint.Left(yaw) * (side * BuckerStand);
            man.Angle = VehicleKinematics.Wrap(yaw - side * Math.PI / 2);
        }
        man.Time += dt;
        if (!Walk(machine, man, man.Goal.Value, dt)) return;
        man.Begin(CrewTask.Buck);
        man.Yaw = man.Angle;

        void Pile()
        {
            Receive(machine.Destination, piece.Volume, piece.Grades.Total.Value, piece.Grades, piece);
            machine.LogContacts++;
            if (stem.Pieces.Length == 1) crew.Landed.RemoveAt(0);
            else crew.Landed[0] = stem with { Pieces = stem.Pieces[1..], Butt = stem.Butt + PlanPoint.Forward(yaw) * piece.Length };
        }
    }
}
