using System;
using System.Collections.Generic;

namespace ForesTycoon;

// People on foot: straight to their goal, round what stands or lies in the way. Metres and seconds.
partial class ForestryLogistics
{
    internal const double WalkSpeed = 1.4, SawWalkSpeed = 1.26, RopeWalkSpeed = .81;
    private const double Arrived = .01, WalkPatience = 10, ShoulderRoom = .35, MachineRoom = 1.8, PersonRoom = .5;
    private readonly List<(PlanPoint A, PlanPoint B, double Room)> wayside = [];

    /// <summary>One step towards <paramref name="goal"/>; true once there. The task (walking, pulling the rope) is the caller's.</summary>
    private bool Walk(ForestMachine machine, CrewMember man, PlanPoint goal, double dt)
    {
        man.Goal = goal;
        var way = goal - man.At;
        double left = way.Length;
        if (left <= Arrived) { man.Goal = null; man.Blocked = 0; man.Side = 0; return true; }
        double pace = man.Task == CrewTask.HaulRope ? RopeWalkSpeed : man.Role == CrewRole.Choker ? WalkSpeed : SawWalkSpeed;
        double step = Math.Min(pace * dt, left), straight = Math.Atan2(way.Y, way.X), heading = straight;
        // After a while in a thicket or between crossed stems he pushes through.
        if (man.Blocked < WalkPatience) {
            GatherWayside(machine, man, goal);
            double look = Math.Min(1, left);
            bool free = false;
            for (int i = 0; i < 24 && !free; i++) {
                int side = (i & 1) == 0 ? man.Side == 0 ? 1 : man.Side : -(man.Side == 0 ? 1 : man.Side);
                double turn = (i + 1) / 2 * Math.PI / 12 * side;
                if (Math.Abs(turn) > Math.PI) break;
                heading = straight + turn;
                free = true;
                for (double ahead = look; ahead > .01 && free; ahead -= .25) free = Clear(man.At, man.At + PlanPoint.Forward(heading) * ahead);
                if (free && Math.Abs(turn) > .1) man.Side = side;
                if (free && Math.Abs(turn) > 1) man.Blocked += dt;
            }
            if (!free) { man.Blocked += dt; return false; }
            if (heading == straight) man.Side = 0;
        }
        man.At += PlanPoint.Forward(heading) * step;
        double swing = VehicleKinematics.Wrap(heading - man.Yaw);
        man.Yaw = VehicleKinematics.Wrap(man.Yaw + Math.Clamp(swing, -5 * dt, 5 * dt));
        return false;
    }

    // A place closer than the room is still free when it leads away: he may start with his back to a trunk.
    private bool Clear(PlanPoint from, PlanPoint to)
    {
        foreach (var (a, b, room) in wayside) {
            double there = Distance(to, a, b);
            if (there < room && there <= Distance(from, a, b)) return false;
        }
        return true;
    }

    /// <summary>From a point to the segment between two others.</summary>
    private static double Distance(PlanPoint p, PlanPoint a, PlanPoint b)
    {
        var line = b - a;
        double length = line.Dot(line), t = length < 1e-9 ? 0 : Math.Clamp((p - a).Dot(line) / length, 0, 1);
        return (p - (a + line * t)).Length;
    }

    private void GatherWayside(ForestMachine machine, CrewMember man, PlanPoint goal)
    {
        const double near = 3;
        wayside.Clear();
        void Add(PlanPoint a, PlanPoint b, double room)
        {
            // What stands where he is going cannot be gone round.
            if (Distance(man.At, a, b) < near + room && Distance(goal, a, b) >= room - .02) wayside.Add((a, b, room));
        }
        var at = man.At * WorldScale.MetresToWorld;
        if (terrain.TryGetTileCoordinates((float)at.X, (float)at.Y, out int row, out int column, out _, out _)) {
            // A lying stem can reach over from two tiles away.
            int n = terrain.TilesPerSide;
            for (int u = Math.Max(0, row - 2); u <= Math.Min(row + 2, n - 1); u++)
                for (int v = Math.Max(0, column - 2); v <= Math.Min(column + 2, n - 1); v++) {
                    int id = u * n + v;
                    if (!forest.IndividualTrees.TryGet(id, out var patch)) continue;
                    if (Math.Abs(u - row) < 2 && Math.Abs(v - column) < 2) for (int i = 0; i < patch.Count; i++) {
                        var stem = TreeAt(id, patch.Trees[i]);
                        if ((stem - man.At).Length < near + 1) Add(stem, stem, patch.Trees[i].At(forest.ForestYear).Diameter * .5 + ShoulderRoom);
                    }
                    if (patch.Logs != null) foreach (var log in patch.Logs) {
                        if (log.Tree.Id == man.Stem) continue;
                        var (butt, tip, radius) = terrain.GroundLogPlacement(terrain.Tiles[id], log);
                        Add(Metres(butt), Metres(tip), radius / WorldScale.MetresToWorld + ShoulderRoom);
                    }
                }
        }
        foreach (var other in Machines) {
            if (other.Kinematics is { } rig && !other.InYard) {
                var front = rig.Units[0]; var rear = rig.Units[^1];
                Add(front.Axle + PlanPoint.Forward(front.Yaw), rear.Axle, MachineRoom);
            }
            if (other.Crew != null) foreach (var stem in other.Crew.Landed) Add(stem.Butt, stem.Tip, stem.Pieces[0].Diameter * .5 + ShoulderRoom);
            if (other.Crew != null) foreach (var person in other.Crew.Members)
                if (person != man && person.Task != CrewTask.Aboard) Add(person.At, person.At, PersonRoom);
        }
    }

    /// <summary>Whether nobody and no machine is under a tree that falls from <paramref name="stump"/>: the half circle on the
    /// falling side, five metres beyond the height.</summary>
    internal bool FallIsSafe(PlanPoint stump, double angle, double height)
    {
        var fall = PlanPoint.Forward(angle);
        bool Under(PlanPoint p) => (p - stump).Length < height + 5 && (p - stump).Dot(fall) > 0;
        foreach (var machine in Machines) {
            if (machine.Kinematics is { } rig && !machine.InYard)
                foreach (var unit in rig.Units) if (Under(unit.Axle)) return false;
            if (machine.Crew != null) foreach (var man in machine.Crew.Members)
                if (man.Task != CrewTask.Aboard && Under(man.At)) return false;
        }
        return true;
    }
}
