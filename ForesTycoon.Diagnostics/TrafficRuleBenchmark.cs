using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;

namespace ForesTycoon;

internal static class TrafficRuleBenchmark
{
    internal static void RunHauls()
    {
        using var baseline = RoadTrafficTrack.Create();
        foreach (var stack in baseline.Logistics.Stacks) stack.Add(1000, 100000);
        using var snapshot = new MemoryStream();
        baseline.Save(snapshot);
        for (int i = 0; i < 400; i++) baseline.Update(1d / 30);
        foreach (bool expanded in new[] { false, true })
        foreach (int count in new[] { 3, 12, 40 }) {
            snapshot.Position = 0;
            using var world = RoadTrafficTrack.Create();
            world.Load(snapshot);
            var l = world.Logistics;
            if (expanded) RoadTrafficTrack.Expand(world);
            RoadTrafficTrack.AddTraffic(world, count);
            var delays = new Dictionary<string, double>();
            int parallel = 0;
            double waiting = 0;
            const int ticks = 1800;
            var elapsed = new double[ticks];
            double[] halfway = null;
            for (int i = 0; i < ticks; i++) {
                if (i == ticks / 2) halfway = l.Mills.Select(m => m.Received).ToArray();
                long start = Stopwatch.GetTimestamp();
                world.Update(1d / 30);
                elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                int loading = 0;
                foreach (var t in l.Trucks) {
                    if (t.Source == l.Stacks[0] && t.Vehicle is { Transit: false, TransportState: VehicleTransportState.Loading, CargoAmount: > 0 }) loading++;
                    if (t.Vehicle?.SteeringBlockedReason is {} reason) throw new InvalidOperationException(reason);
                    if (t.Vehicle?.TrafficWait > 0) {
                        var key = t.Vehicle.TrafficReason;
                        double step = l.Vehicles.TimeScale / 30;
                        waiting += step;
                        delays[key] = delays.GetValueOrDefault(key) + step;
                    }
                }
                parallel = Math.Max(parallel, loading);
            }
            Array.Sort(elapsed);
            int changes = l.Trucks.Sum(t => t.Vehicle?.RouteChanges ?? 0);
            Console.WriteLine(FormattableString.Invariant(
                $"expanded={expanded} trucks={count} max_loading={parallel} wait_per_truck_s={waiting/count:F1} ticks={ticks} p95_ms={elapsed[ticks * 95 / 100 - 1]:F3} total_wait_s={waiting:F1} route_changes={changes} delivered_m3={world.DeliveredTimber:F2}"));
            Console.WriteLine("mills_m3=" + string.Join("/", l.Mills.Select(m => m.Received.ToString("F2"))) +
                " wait_s=" + string.Join(", ", delays.Select(p => $"{p.Key} {p.Value:F1}")));
            if (l.Mills.Where((mill, i) => mill.Received <= halfway[i]).Any())
                throw new InvalidOperationException("A mill received no timber in the second half of the run.");
        }
    }

    internal static void Run()
    {
        foreach (int side in new[] { 64, 256 }) {
            using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(side + 1, 42), enableRendering: false);
            int tile = Enumerable.Range(0, world.Map.Tiles.Count).First(world.Map.CanCarrySkidTrail);
            world.QueueSkidTrailPath(tile, tile, false); world.ExecutePendingCommands();
            world.QueuePassage(new(tile, TrafficVehicleKind.Forwarder, 0, 20000, .5)); world.ExecutePendingCommands();
            world.Map.SetSkidTrailState(tile, 0, 0);
            const int events = 3000;
            for (int i = 0; i < events; i++) world.QueuePassage(new(tile, TrafficVehicleKind.Forwarder, i, 20000, .5));
            var frames = new List<double>(); int units = 0;
            while (world.ForegroundPending) {
                long start = Stopwatch.GetTimestamp();
                do { world.ContinueCommands(16); units++; }
                while (world.ForegroundPending && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 4);
                frames.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            if (world.PendingTrafficPassages != 0 || world.CommandPending || world.Map.GetSkidTrailWear(tile) < .99f)
                throw new InvalidOperationException("Traffic benchmark did not finish correctly.");
            frames.Sort();
            double Percentile(double p) => frames[Math.Clamp((int)Math.Ceiling(frames.Count * p) - 1, 0, frames.Count - 1)];
            Console.WriteLine($"{side}x{side}: {events} passages; {frames.Count} work frames; {units} bounded calls; CPU p95={Percentile(.95):F3} ms p99={Percentile(.99):F3} ms max={frames[^1]:F3} ms total={frames.Sum():F3} ms");
        }
        Console.WriteLine("Headless CPU work only after one warm-up passage; 4 ms host budget, 16 deterministic work units per call. Setup, enqueue and graphics excluded; no hard real-time guarantee.");
    }
}
