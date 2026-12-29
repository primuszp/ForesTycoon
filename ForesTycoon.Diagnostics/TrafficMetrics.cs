using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ForesTycoon;

// A stop is a continuous interval, even if the blocker changes. Key by stable ID
// because the estate test replaces the world objects at the checkpoint.
internal sealed class TrafficMetrics
{
    private sealed record Stop(int First, int Tile)
    {
        // The first tick of a stop often has no reason yet: report the one that held it longest.
        internal readonly Dictionary<(string Reason, int Blocker), double> Causes = new();
        internal double Seconds;
        internal int Last;
    }

    private readonly Dictionary<(bool Truck, int Id), Stop> stops = new();
    private readonly Dictionary<int, ForesterPhase> shuttles = new();
    private readonly List<double> durations = new();
    private readonly TextWriter log;
    private double truckSeconds, carSeconds, yardSeconds;
    private int arrivals;

    internal TrafficMetrics(TextWriter log)
    {
        this.log = log;
        log.WriteLine("Jármű\tElső lépés\tUtolsó lépés\tMásodperc\tKezdő csempe\tFő ok\tAkadály\tFolyamatban");
    }

    internal void Observe(SimulationWorld world, int tick, double dt)
    {
        double metres = world.Map.TileWidth / WorldScale.MetresToWorld;
        foreach (var truck in world.Vehicles) {
            if (truck.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning) ||
                truck.TransitArrived || truck.Kinematics is not { Turning: false } || truck.CurrentSpeed * metres > .1) continue;
            if (truck.DockQueued) yardSeconds += dt;
            else truckSeconds += dt;
            int tile = truck.TrafficTile;
            if (tile < 0 && truck.Route.Length > 1) truck.GetSegment(truck.RoutePosition, out tile, out _, out _);
            Wait((true, truck.Id), tile, truck.TrafficReason ?? "Áll", truck.BlockingVehicle);
        }
        foreach (var car in world.Logistics.Foresters) {
            if (car.ShuttleOffice != 0 && car.Job == null) {
                if (shuttles.TryGetValue(car.Id, out var old) &&
                    (old, car.Phase) is (ForesterPhase.Driving, ForesterPhase.Working) or
                        (ForesterPhase.Returning, ForesterPhase.Parked)) arrivals++;
                shuttles[car.Id] = car.Phase;
            } else shuttles.Remove(car.Id);
            if (car.Phase is not (ForesterPhase.Driving or ForesterPhase.Returning) ||
                car.Ride is not { Turning: false } || car.Motion.Speed * metres > .1) continue;
            carSeconds += dt;
            Wait((false, car.Id), car.Tile, car.Phase == ForesterPhase.Driving ? "Odaút" : "Visszaút", -1);
        }
        foreach (var pair in stops)
            if (pair.Value.Last != tick) Write(pair.Key, pair.Value, false);

        void Wait((bool, int) key, int tile, string reason, int blocker)
        {
            if (!stops.TryGetValue(key, out var stop)) stops[key] = stop = new(tick, tile);
            stop.Last = tick;
            stop.Seconds += dt;
            stop.Causes[(reason, blocker)] = stop.Causes.GetValueOrDefault((reason, blocker)) + dt;
        }
    }

    private void Write((bool Truck, int Id) key, Stop stop, bool open)
    {
        stops.Remove(key);
        if (stop.Seconds >= 1) durations.Add(stop.Seconds);
        var (reason, blocker) = stop.Causes.MaxBy(c => c.Value).Key;
        string name = key.Truck ? "truck" : "car";
        log.WriteLine(FormattableString.Invariant($"{name}-{key.Id}\t{stop.First}\t{stop.Last}\t{stop.Seconds:F3}\t{stop.Tile}\t{reason}\t{blocker}\t{open}"));
    }

    internal void Finish()
    {
        foreach (var pair in stops) Write(pair.Key, pair.Value, true);
        durations.Sort();
        double p95 = durations.Count == 0 ? 0 : durations[(int)(durations.Count * .95)];
        Console.WriteLine(FormattableString.Invariant($"waitSeconds cars={carSeconds:F1} trucks={truckSeconds:F1} yard={yardSeconds:F1} p95={p95:F1} max={durations.LastOrDefault():F1} over60={durations.Count(d => d >= 60 - 1e-8)} shuttleArrivals={arrivals}"));
    }
}
