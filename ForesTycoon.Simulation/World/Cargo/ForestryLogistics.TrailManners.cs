using System;
using System.Collections.Generic;

namespace ForesTycoon;

// Off the road the moving machines settle their order in VehicleSystem.SharedRoad. What stands in the wheel track,
// the trees and the water beside it are looked after here.
internal sealed partial class ForestryLogistics
{
    /// <summary>Half of the lane cut through the trees for a trail, in metres.</summary>
    internal const double TrailHalfWidth = 2.6;
    private const double RigHalfWidth = 1.45, TrailStop = 5, StemPatienceSeconds = 10;
    private readonly List<(PlanPoint At, double Radius)> stems = new();
    private readonly List<PlanPoint> rigPoints = new();
    private bool throughYard;

    /// <summary>Open water or a stream where no road carries the machine over.</summary>
    private bool Wet(int tile) => !terrain.IsRoadTile(tile) && !terrain.IsBuildingTile(tile) && !terrain.IsDryForestFloor(tile);

    /// <summary>Metres free on a trail or in the stand before a rig that stands in the way, or a swing round it.</summary>
    private double ClearTrail(ForestMachine machine, double free, ref double aside)
    {
        if (machine.Passing != null || machine.Kinematics.Turning) return free;
        // The work place itself is shared by BayUnavailable.
        int last = machine.Path.Length - 1;
        double tile = TileMetres, at = machine.PathPosition;
        if (at >= last - 1) return free;
        var here = machine.Kinematics.Units[0].Axle;
        var forward = LanePoint(machine, Math.Min(last, at + .05), 0) - LanePoint(machine, Math.Max(0, at - .05), 0);
        if (forward.Length < 1e-9) return free;
        forward *= 1 / forward.Length;
        var points = new List<PlanPoint>();
        foreach (var other in Machines) {
            if (other == machine || other.Kinematics == null || other.InYard) continue;
            bool follows = PlanPoint.Forward(other.Kinematics.Units[0].Yaw).Dot(forward) > .5;
            bool driving = other.State == ForestMachineState.Driving;
            // Two that move towards each other have their turns on the narrow section already.
            if (driving && !other.Standing && !follows) continue;
            points.Clear(); points.AddRange(other.RoadContacts());
            Meet(-other.Id, !(driving && follows), ref aside);
        }
        if (Vehicles != null) foreach (var truck in Vehicles.Vehicles) {
            if (truck.RoadRoute == null || truck.AtDepotGate || truck.DockQueued || (truck.BodySample(.5) - here).Length > 5 * tile) continue;
            bool follows = (truck.BodySample(0) - truck.BodySample(1)).Dot(forward) > 0;
            bool stands = Stands(truck) || !follows && truck.CurrentSpeed < .001;
            if (!stands && !follows) continue;
            points.Clear();
            for (int i = 0; i <= 8; i++) points.Add(truck.BodySample(i / 8d));
            Meet(truck.Id, stands, ref aside);
        }
        return free;

        void Meet(int id, bool stands, ref double aside)
        {
            double hit = double.NaN;
            for (double ahead = 0; ahead <= 3 && at + ahead < last - 1 && double.IsNaN(hit); ahead += .1) {
                var way = LanePoint(machine, at + ahead, 0);
                foreach (var point in points)
                    if ((point - here).Dot(forward) > 0 && (point - way).Length < VehicleSystem.MachineWidth) { hit = ahead; break; }
            }
            if (double.IsNaN(hit)) return;
            if (stands) {
                var centre = default(PlanPoint);
                foreach (var point in points) centre += point * (1d / points.Count);
                var pass = new PassingMove(id, at + Math.Max(hit, (centre - here).Dot(forward) / tile));
                if (hit * tile >= 8 && pass.Centre + PassingMove.HalfLength < last - 1 && SwingClear(machine, pass)) {
                    machine.Passing = pass; machine.WorkTime = 0;
                    aside = pass.Offset(at);
                    return;
                }
            }
            free = Math.Min(free, hit * tile - TrailStop);
        }
    }

    // Brushing through thin wood after a while beats standing nose to nose for ever. Water, buildings and rigs stay closed.
    private bool SwingClear(ForestMachine machine, PassingMove pass)
    {
        GatherObstacles(machine, machine.WorkTime < StemPatienceSeconds);
        double end = Math.Min(machine.Path.Length - 1, pass.Centre + PassingMove.HalfLength);
        for (double p = machine.PathPosition + .15; p < end; p += .15) {
            var point = LanePoint(machine, p, pass.Offset(p));
            var way = point - LanePoint(machine, p - .05, pass.Offset(p - .05));
            if (SweepBlocked(point, Math.Atan2(way.Y, way.X))) return false;
        }
        return true;
    }

    /// <summary>The side on which the machine can swing round on the spot (1 or -1), or 0: it has to back out.</summary>
    private int TurnSide(ForestMachine machine, PlanPoint start, double yaw, bool withStems = true)
    {
        GatherObstacles(machine, withStems);
        // On a road the traffic settles who waits; there only what never moves decides.
        if (terrain.IsRoadTile(machine.Tile)) rigPoints.Clear();
        int natural = VehicleKinematics.Wrap(yaw - machine.Kinematics.Units[0].Yaw) < 0 ? -1 : 1;
        for (int side = natural, tries = 0; tries < 2; side = -side, tries++) {
            var probe = VehicleKinematics.FromPresentation(machine.Kinematics.CapturePresentation());
            bool blocked = false, done = false;
            for (int i = 0; i < 300 && !blocked && !done; i++) {
                done = !probe.TurnOut(start, yaw, .4, .2, side: side);
                foreach (var unit in probe.Units) blocked |= SweepBlocked(unit.Axle, unit.Yaw);
            }
            if (done && !blocked) return side;
        }
        // A bundle on the ground cannot be pushed backwards; it is dragged round between the trees.
        return withStems && machine.Skidder && machine.Cargo > 0 ? TurnSide(machine, start, yaw, false) : 0;
    }

    private void GatherObstacles(ForestMachine machine, bool withStems)
    {
        stems.Clear(); rigPoints.Clear();
        // A yard is open to those who come from it or go home; for others its fence stands in the way.
        throughYard = IsDepotTile(machine.Tile) || machine.Path is { Length: > 0 } way && IsDepotTile(way[^1]);
        foreach (var other in Machines)
            if (other != machine && other.Kinematics != null && !other.InYard) rigPoints.AddRange(other.RoadContacts());
        var here = machine.Kinematics.Units[0].Axle;
        if (Vehicles != null) foreach (var truck in Vehicles.Vehicles) {
            if (truck.RoadRoute == null || truck.AtDepotGate || truck.DockQueued || (truck.BodySample(.5) - here).Length > 6 * TileMetres) continue;
            for (int i = 0; i <= 8; i++) rigPoints.Add(truck.BodySample(i / 8d));
        }
        if (!withStems) return;
        int n = terrain.TilesPerSide, x = machine.Tile / n, y = machine.Tile % n;
        for (int u = Math.Max(0, x - 5); u <= Math.Min(x + 5, n - 1); u++)
            for (int v = Math.Max(0, y - 5); v <= Math.Min(y + 5, n - 1); v++) {
                int id = u * n + v;
                if (!forest.IndividualTrees.TryGet(id, out var patch)) continue;
                for (int i = 0; i < patch.Count; i++) {
                    var tree = patch.Trees[i];
                    TerrainMap.SurfacePoint(terrain.Tiles[id], tree.U, tree.V, out float tx, out float ty, out _);
                    stems.Add((new PlanPoint(tx, ty) * (1 / WorldScale.MetresToWorld), tree.At(forest.ForestYear).Diameter * .5));
                }
            }
    }

    // Five circles along one frame of the rig, from the bumper to the end of the bunk.
    private bool SweepBlocked(PlanPoint axle, double yaw)
    {
        PlanPoint along = PlanPoint.Forward(yaw), left = PlanPoint.Left(yaw);
        for (int i = -2; i <= 2; i++) {
            var at = axle + along * i;
            for (int side = -1; side <= 1; side++) {
                var p = (at + left * (side * RigHalfWidth)) * WorldScale.MetresToWorld;
                if (!terrain.TryGetTileCoordinates(p.X, p.Y, out int u, out int v, out _, out _)) return true;
                int tile = u * terrain.TilesPerSide + v;
                if (Wet(tile) || terrain.IsBuildingTile(tile) && !(throughYard && IsDepotTile(tile))) return true;
            }
            foreach (var point in rigPoints)
                if ((point - at).Length < VehicleSystem.MachineWidth) return true;
            foreach (var (stem, radius) in stems)
                if ((stem - at).Length < RigHalfWidth + radius + .1) return true;
        }
        return false;
    }

    /// <summary>Whether a tree of a trail tile stands in the lane the machines drive, bends cut inside included.</summary>
    internal bool InTrailLane(int tile, float u, float v)
    {
        var centre = MachineGuide.Tile(terrain, tile);
        TerrainMap.SurfacePoint(terrain.Tiles[tile], u, v, out float x, out float y, out _);
        var stem = new PlanPoint(x, y) * (1 / WorldScale.MetresToWorld);
        Span<int> next = stackalloc int[4];
        Span<PlanPoint> ends = stackalloc PlanPoint[4];
        int count = terrain.GetTileNeighbours(tile, next), arms = 0;
        double half = TrailHalfWidth;
        for (int i = 0; i < count; i++) {
            if (!terrain.AreNetworkNeighbours(tile, next[i])) continue;
            ends[arms++] = (centre + MachineGuide.Tile(terrain, next[i])) * .5;
            if (terrain.IsRoadTile(next[i])) half = TrailHalfWidth + .8; // the machines still keep right here
        }
        if ((stem - centre).Length < half) return true;
        for (int i = 0; i < arms; i++) {
            if (Distance(stem, centre, ends[i]) < half) return true;
            for (int j = 0; j < i; j++)
                if (Distance(stem, ends[i], ends[j]) < half) return true;
        }
        return false;

        static double Distance(PlanPoint p, PlanPoint a, PlanPoint b)
        {
            var way = b - a;
            double t = Math.Clamp((p - a).Dot(way) / way.Dot(way), 0, 1);
            return (p - (a + way * t)).Length;
        }
    }
}
