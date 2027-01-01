using System;
using System.Collections.Generic;

namespace ForesTycoon;

sealed partial class VehicleSystem
{
    // Machines move before trucks. Resolve their competing entries from the same
    // positions, then let each driver's normal braking code approach its line.
    private readonly record struct Entry(object Driver, int[] Path, int First, int Last, int Sign,
        double Gap, bool Inside, double Wait, bool Loaded, int Kind, int Id, bool Wide, double Line)
    {
        internal int Tile => Path[First];
        internal bool Conflicts(Entry other)
        {
            for (int i = First; ; i += Sign) {
                for (int j = other.First; ; j += other.Sign) {
                    if (Path[i] == other.Path[j]) {
                        int from = i - Sign, to = i + Sign, a = j - other.Sign, b = j + other.Sign;
                        if ((uint)from < Path.Length && (uint)a < other.Path.Length && Path[from] == other.Path[a] ||
                            (!Wide || !other.Wide) && (uint)to < Path.Length && (uint)b < other.Path.Length && Path[to] == other.Path[b]) return false;
                        // Straight, opposing streams have independent lanes at a wide intersection.
                        if (First == Last && other.First == other.Last &&
                            (uint)from < Path.Length && (uint)to < Path.Length &&
                            (uint)a < other.Path.Length && (uint)b < other.Path.Length &&
                            Path[from] == other.Path[b] && Path[to] == other.Path[a] &&
                            Path[from] + Path[to] == 2 * Path[i] && Wide && other.Wide) return false;
                        return true;
                    }
                    if (j == other.Last) break;
                }
                if (i == Last) return false;
            }
        }
    }

    // Where a narrow road begins in the truck's own turn, or right behind it, the truck waits before the turn:
    // closer it would stand where the one coming out has to swing round.
    private double NarrowLine(Vehicle truck, int[] path, int i, int sign) =>
        truck.RoadRoute == null ? StopLine : MachineGuide.Corner(path, i) ? TurnLine(truck) :
        (uint)(i - sign) < path.Length && !Narrow(path[i - sign]) && MachineGuide.Corner(path, i - sign) ? 1 + TurnLine(truck) : StopLine;

    private const string ServiceCarWait = "Szolgálati autóra vár";

    private double EntryLine(object driver, bool bend) => driver switch {
        Forester when Terrain != null => CarLine(Terrain.TileWidth / WorldScale.MetresToWorld),
        Vehicle { RoadRoute: not null } v => bend ? TurnLine(v) : JunctionLine(v),
        _ => StopLine
    };

    private bool sharedPrepared;
    private ulong? sharedVersion;
    private readonly Dictionary<object, int[]> sharedPaths = new();
    private readonly HashSet<int> carJunctions = new();
    private readonly List<Entry> entries = new();
    private readonly List<Entry> admitted = new();
    private readonly Dictionary<object, (Entry Request, Entry Blocker, double Stop)> holds = new();
    internal Func<IEnumerable<(ServiceCar Car, float Phase)>> CarsOnRoad;

    // A one-tile island cannot hold an articulated truck.
    private int SectionEnd(int[] path, int first, int sign, double rear)
    {
        int tail = first;
        for (int i = first + sign; (uint)i < path.Length && Math.Abs(i - tail) < Math.Max(CrossingRear, rear + .5) + StopLine - 1e-6; i += sign)
            if (Narrow(path[i]) || IsJunction?.Invoke(path[i]) == true) tail = i;
        return tail;
    }

    internal void PrepareSharedRoad()
    {
        sharedPrepared = true;
        sharedVersion = Terrain?.NavigationVersion;
        sharedPaths.Clear();
        holds.Clear();
        entries.Clear();
        carJunctions.Clear();
        admitted.Clear();
        if (Machines != null)
            foreach (var m in Machines)
                if (m.State == ForestMachineState.Driving && !m.Arrived)
                    Add(m, m.Path, m.PathPosition, 1, 0, m.Cargo > 0, 1, m.Id);
        if (CarsOnRoad != null)
            foreach (var (c, _) in CarsOnRoad())
                if (!c.AtEnd) Add(c, c.Path, c.Motion.Position, 1, 0, false,
                    c is FireTruck ? 2 : 3, c is FireTruck fire ? fire.Id : ((Forester)c).Id);
        if (entries.Count == 0) return;
        foreach (var truck in vehicles) {
            if (truck.Route.Length < 2 || truck.TransitArrived || Transferring(truck)) continue;
            double at = VehicleRoadRoute.Directed(truck.RoutePosition, truck.Route.Length - 1, out int sign);
            Add(truck, truck.Route, at, sign, truck.TrafficWait, truck.CargoAmount > 0, 0, truck.Id);
        }
        // A truck held at the curb by a queue beyond its bend is not in the junction yet:
        // that queue may itself be waiting for the drivers it would hold up.
        for (int i = 0; i < entries.Count; i++)
            if (entries[i] is { Wide: true, Inside: true, Driver: Vehicle { RoadRoute: not null, CurrentSpeed: < .001 } held } entry &&
                entry.Gap >= JunctionLine(held) - .01 && QueueAcrossExit(entry))
                entries[i] = entry with { Inside = false, Wait = -1 };
        // A queue can outlast the first right-of-way decision. Protect the swing
        // of every approaching turn into that queue, even behind another winner.
        for (int i = 0; i < entries.Count; i++) {
            var car = entries[i];
            if (!car.Wide || car.Driver is not Forester || car.First == 0) continue;
            foreach (var turn in entries) {
                if (turn.Tile != car.Tile || turn.Driver is not Vehicle { RoadRoute: not null } truck ||
                    !MachineGuide.Corner(turn.Path, turn.First) || turn.Path[turn.First + turn.Sign] != car.Path[car.First - 1]) continue;
                double line = TurnLine(truck);
                car = car with { Line = Math.Max(car.Line, line) };
                // A car already beyond the safe line must clear the exit first.
                if (!turn.Inside && car.Gap < line - .01)
                    holds[truck] = (turn, car, turn.First - turn.Sign * turn.Line);
            }
            // The upstream queue must yield to a driver already at the line.
            if (car.Gap > car.Line + .1 && ((Forester)car.Driver).Motion.Speed <= .001)
                car = car with { Wait = -2 };
            entries[i] = car;
            if (!car.Inside && QueueAcrossExit(car))
                holds[car.Driver] = (car, car, car.First - car.Line);
        }
        entries.Sort(static (a, b) => (!a.Inside, -a.Wait, !a.Loaded, a.Gap, a.Kind, a.Id)
            .CompareTo((!b.Inside, -b.Wait, !b.Loaded, b.Gap, b.Kind, b.Id)));
        foreach (var a in entries) {
            if (!a.Inside && !holds.ContainsKey(a.Driver)) foreach (var b in admitted) {
                // Truck/truck pairs already use ClaimZones and ReserveRoadSpace.
                if (a.Kind == 0 && b.Kind == 0 || !a.Conflicts(b)) continue;
                holds[a.Driver] = (a, b, a.First - a.Sign * a.Line);
                break;
            }
            if (!holds.ContainsKey(a.Driver)) admitted.Add(a);
        }

        void Add(object driver, int[] path, double at, int sign, double wait, bool loaded, int kind, int id)
        {
            if (path.Length < 2) return;
            sharedPaths[driver] = path;
            int start = sign > 0 ? 0 : path.Length - 1;
            double rear = driver is Vehicle truck ? Tail(truck) : RearClearance;
            int first = Math.Clamp((int)Math.Ceiling(sign * at - Math.Max(rear, BendClearance)) * sign, 0, path.Length - 1);
            for (int i = first; (uint)i < path.Length && (i - at) * sign < 7; i += sign) {
                bool wide = !Narrow(path[i]);
                double gap = (i - at) * sign;
                double line = !wide && driver is Vehicle waiting ? NarrowLine(waiting, path, i, sign) : StopLine;
                if (wide ? gap >= 6 : gap >= 4 + line - StopLine || gap < -rear) continue;
                bool bend = wide && driver is Vehicle && MachineGuide.Corner(path, i);
                // Once the last body clears the crossing, a queue on the next
                // approach must not keep the previous junction locked.
                if (gap < -(bend ? Math.Max(CrossingRear, rear + .5) : rear)) continue;
                if (wide) {
                    line = EntryLine(driver, bend);
                    if (driver is ForestMachine || driver is Vehicle && !carJunctions.Contains(path[i]) ||
                        // On a two-link hairpin the tractor also swings across
                        // the opposing lane, even without a third road.
                        IsJunction?.Invoke(path[i]) != true && !MachineGuide.Corner(path, i)) continue;
                    // A truck waiting on an upstream claim must still respect a car
                    // already crossing when the claim is released on this tick.
                    if (driver is Vehicle v && gap >= line - .01 && v.CurrentSpeed < .001) wait = -1;
                    if (driver is ServiceCar) carJunctions.Add(path[i]);
                }
                entries.Add(new(driver, path, i, SectionEnd(path, i, sign, rear), sign, gap,
                    gap <= 0 || at != start && gap < line - .01, wait, loaded, kind, id, wide, line));
                break;
            }
        }
    }

    private bool CarComing(int tile)
    {
        foreach (var (driver, path) in sharedPaths)
            if (driver is Forester car && Array.IndexOf(path, tile, car.PathIndex) >= 0) return true;
        return false;
    }

    // A stopped queue on the outgoing lane must not win the junction on
    // behalf of a driver who cannot enter it. Keep the other approaches open.
    private bool QueueAcrossExit(Entry entry)
    {
        foreach (var (driver, path) in sharedPaths) {
            if (driver == entry.Driver) continue;
            int from, to;
            double length, progress;
            if (driver is Forester car && !car.AtEnd && car.Motion.Speed <= .001) {
                from = path[car.PathIndex];
                to = path[car.PathIndex + 1];
                progress = car.Progress;
                length = ServiceCar.CarLength;
            } else if (driver is Vehicle truck && !truck.DockQueued && !truck.AtDepotGate && truck.CurrentSpeed <= .001) {
                truck.GetSegment(truck.RoutePosition, out from, out to, out float fraction);
                progress = fraction;
                length = ServiceCar.TruckLength;
            } else continue;
            double room = (entry.Driver is Vehicle rig ? ExitLine(rig) : ServiceCar.ExitRoom) + (Terrain == null ? length + ServiceCar.FollowingGap :
                CarSpacing(Terrain.TileWidth / WorldScale.MetresToWorld, driver as Vehicle, 0));
            for (int i = entry.First; (uint)(i + entry.Sign) < entry.Path.Length && Math.Abs(i - entry.First) + progress < room; i += entry.Sign)
                if (from == entry.Path[i] && to == entry.Path[i + entry.Sign]) return true;
        }
        return false;
    }

    internal double SharedRoadSpace(object driver, int[] path, double at)
    {
        if (sharedVersion.HasValue && sharedVersion != Terrain?.NavigationVersion ||
            sharedPaths.TryGetValue(driver, out var preparedPath) && path != preparedPath) return 0;
        if (holds.TryGetValue(driver, out var h)) return Math.Max(0, h.Stop - at);
        // Dispatch can assign a route after arbitration. Wait at its first
        // narrow section until the next snapshot includes this participant.
        // A vehicle already on a narrow tile must be able to leave it.
        if (preparedPath == null && (sharedPrepared || sharedVersion.HasValue) &&
            (uint)at < path.Length && !Narrow(path[(int)at]))
            for (int i = (int)at + 1; i < path.Length && i - at < 4; i++)
                if (Narrow(path[i])) return Math.Max(0, i - at - StopLine);
        return double.PositiveInfinity;
    }

    private IEnumerable<int> ProtectSharedRoad()
    {
        foreach (var truck in vehicles) {
            if (truck.Route.Length < 2 || truck.TransitArrived || Transferring(truck)) continue;
            if (sharedPaths.TryGetValue(truck, out var route) && route == truck.Route) continue;
            double at = VehicleRoadRoute.Directed(truck.RoutePosition, truck.Route.Length - 1, out int sign);
            for (int i = (int)(sign * Math.Floor(sign * at)) + sign; (uint)i < truck.Route.Length && (i - at) * sign < 4; i += sign)
                if (Narrow(truck.Route[i])) {
                    Limit(truck, (i - at) * sign - NarrowLine(truck, truck.Route, i, sign), "Szűkület előtti egyeztetés", truck.Route[i]);
                    break;
                }
            yield return 1;
        }
        foreach (var (driver, h) in holds) {
            if (driver is Vehicle v && v.Route == h.Request.Path)
                Limit(v, h.Request.Gap - Math.Abs(h.Request.First - h.Stop), h.Blocker.Driver is ServiceCar ?
                    ServiceCarWait : "Munkagépre vár", h.Request.Tile);
            yield return 1;
        }
    }
}
