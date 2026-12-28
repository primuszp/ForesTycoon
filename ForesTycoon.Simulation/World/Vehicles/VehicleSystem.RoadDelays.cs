using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

// Learned travel times, after SUMO's rerouting device: the time lost on each directed segment is averaged
// over a period and smoothed, so a route avoids where queues keep forming, not only where one stands now.
sealed partial class VehicleSystem
{
    internal const double NominalPace = 1.5; // tiles/s
    private const double DelayPeriod = 60, DelayWeight = .2;

    internal readonly record struct RoadDelay(int From, int To, double Seconds, double Lost, int Passed);
    private readonly Dictionary<(int From, int To), RoadDelay> roadDelays = new();
    private double delayClock;

    internal double RoadDelaySeconds(int from, int to) => roadDelays.TryGetValue((from, to), out var d) ? d.Seconds : 0;

    private void ObserveRoadDelay(Vehicle v, double before, double seconds)
    {
        if (!v.Transit && v.TransportState is not (VehicleTransportState.Hauling or VehicleTransportState.Returning) ||
            v.Broken || v.RouteBlocked || v.Route.Length < 2) return;
        bool passed = Math.Floor(v.RoutePosition) != Math.Floor(before);
        if (!passed && v.TrafficWait <= 0) return;
        v.GetSegment(before + 1e-6, out int from, out int to, out _);
        var d = roadDelays.GetValueOrDefault((from, to), new(from, to, 0, 0, 0));
        // A free road is not worth remembering: no entry means no delay.
        if (passed && d == new RoadDelay(from, to, 0, 0, 0)) return;
        roadDelays[(from, to)] = passed ? d with { Passed = d.Passed + 1 } : d with { Lost = d.Lost + seconds };
    }

    private void SmoothRoadDelays(double seconds)
    {
        if ((delayClock += seconds) < DelayPeriod) return;
        delayClock = 0;
        foreach (var (key, d) in roadDelays.ToArray()) {
            double next = d.Seconds + DelayWeight * (d.Lost / Math.Max(1, d.Passed) - d.Seconds);
            if (next < .01) roadDelays.Remove(key); else roadDelays[key] = new(d.From, d.To, next, 0, 0);
        }
    }
}
