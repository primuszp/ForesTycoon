using System;
using System.Collections.Generic;

namespace ForesTycoon;

// The skidder's own round: to its stand, hook, winch in, to the landing, put down and back. The machine stands parked
// while people work round it; only its drives use the driving state of the other machines.
partial class ForestryLogistics
{
    private IEnumerable<int> UpdateSkidderWork(ForestMachine machine, double dt)
    {
        var crew = machine.Crew;
        switch (crew.Phase) {
            case SkidderPhase.ToStand:
                if (machine.Tile != crew.Stand) {
                    foreach (int unit in GoToStandWork(machine)) yield return unit;
                    yield break;
                }
                machine.State = ForestMachineState.Parked;
                crew.Backing = false;
                if (!FaceOut(machine, dt)) yield break;
                StepOut(machine, crew.Faller, 1, -.6); StepOut(machine, crew.Choker, -1, -2.6);
                crew.Phase = SkidderPhase.AwaitStems;
                break;
        }
    }

    /// <summary>Metres per second with the winch end first.</summary>
    private const double BackingSpeed = 2.5;

    // It passes the mouth of the trail by one tile and reverses in from there. Where the road goes no further it drives in nose first.
    private IEnumerable<int> GoToStandWork(ForestMachine machine)
    {
        var crew = machine.Crew; var path = new WorkResult<int[]>();
        foreach (int unit in FindPathWork(null, machine.Tile, t => t == crew.Stand, path, networkOnly: true, agent: machine)) yield return unit;
        if (path.Value is not { } way) { machine.State = ForestMachineState.Parked; machine.PathBlocked = true; yield break; }
        int mouth = Array.FindLastIndex(way, terrain.IsRoadTile);
        if (!crew.Backing && mouth >= 0 && Beyond(way, mouth) is >= 0 and var past) {
            crew.Backing = true;
            Drive(machine, [.. way.AsSpan(0, mouth + 1), past], ForestMachineState.Parked);
            yield break;
        }
        crew.Backing |= mouth < 0 && machine.Kinematics != null;
        Drive(machine, way, ForestMachineState.Parked);
    }

    private int Beyond(int[] way, int mouth)
    {
        Span<int> next = stackalloc int[4];
        int best = -1, from = mouth > 0 ? way[mouth - 1] : -1, trail = way[mouth + 1];
        foreach (int tile in next[..terrain.GetNetworkNeighbours(way[mouth], next)])
            // Straight on along the road before a side road.
            if (tile != from && tile != trail && terrain.IsRoadTile(tile) && (best < 0 || tile - way[mouth] == way[mouth] - from)) best = tile;
        return best;
    }

    private IEnumerable<int> DriveSkidderWork(ForestMachine machine, Func<int, bool> goal, ForestMachineState arrive)
    {
        var path = new WorkResult<int[]>();
        foreach (int unit in FindPathWork(null, machine.Tile, goal, path, networkOnly: true, agent: machine)) yield return unit;
        if (path.Value != null) { Drive(machine, path.Value, arrive); yield break; }
        machine.State = ForestMachineState.Parked; machine.PathBlocked = true;
    }

    // The winch pulls from behind: the machine turns its back on the wood where trees and water leave it room.
    private bool FaceOut(ForestMachine machine, double dt)
    {
        if (machine.Path.Length < 2 || machine.Kinematics is not { } rig) return true;
        var away = Middle(machine.Path[^2]) - Middle(machine.Tile);
        double outbound = Math.Atan2(away.Y, away.X);
        if (!rig.NeedsTurn(outbound)) return true;
        int side = 0;
        if (!rig.Turning && (side = TurnSide(machine, rig.Units[0].Axle, outbound)) == 0) return true;
        if (rig.TurnOut(Middle(machine.Tile), outbound, SettleSpeed * .5 * dt, dt, side: side)) return false;
        machine.SteeringDriver.NewLeg();
        return true;
    }

    /// <summary>Gets a man down beside the machine: on its left (1) or right (-1), <paramref name="ahead"/> metres from the front axle.</summary>
    private static void StepOut(ForestMachine machine, CrewMember man, int side, double ahead)
    {
        if (man.Task != CrewTask.Aboard) return;
        var front = machine.Kinematics.Units[0];
        man.At = front.Axle + PlanPoint.Left(front.Yaw) * (side * 2.1) + PlanPoint.Forward(front.Yaw) * ahead;
        man.Yaw = front.Yaw;
        man.Begin(CrewTask.Idle);
    }
}
