using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

partial class ForestryLogistics
{
    internal readonly HaulTraffic Traffic = new();
    internal IEnumerable<IGrouping<(int Source, int Target), FleetTruck>> Hauls =>
        OwnTrucks.Where(t => t.Source != null && t.OnHaul).GroupBy(t => (t.Source.Id, TruckDestination(t)));
}

// Presentation only. Sampling on tick publication keeps the comparison independent of frame rate.
internal sealed class HaulTraffic
{
    internal readonly record struct Result(double Volume, double MeanQueue);
    internal const int Window = 1800;
    internal TimberStack Source { get; private set; }
    internal int Target { get; private set; } = -1;
    internal bool Network;
    internal bool Visible;
    internal Result? Before, After;
    internal int Samples { get; private set; }
    internal double Volume { get; private set; }
    internal int Waiting { get; private set; }

    private readonly List<int> members = new();
    private (double Wood, int Queue)[] history;
    private double last;
    private int index, totalQueue;
    private ulong revision;
    private ulong? upgradeRevision;

    internal bool Includes(FleetTruck t) => Source != null && t?.Source == Source && t.OnHaul && t.Destination == Target;
    internal static bool Queued(Vehicle v) => v is { Traffic: { Wait: > 0, Reason: not null }, Broken: false, RouteBlocked: false };

    internal void Select(ForestryLogistics logistics, FleetTruck truck)
    {
        if (Includes(truck)) return;
        Source = truck.Source;
        Target = logistics.TruckDestination(truck);
        history ??= new (double, int)[Window];
        Restart(logistics);
    }

    private void Restart(ForestryLogistics logistics)
    {
        members.Clear();
        last = 0;
        foreach (var t in logistics.Trucks) {
            if (!Includes(t)) continue;
            members.Add(t.Id);
            last += t.DeliveredOnOrder;
        }
        if (members.Count == 0) Source = null;
        Before = After = null;
        upgradeRevision = null;
        Volume = Waiting = totalQueue = Samples = index = 0;
    }

    internal void RoadBuilt(ulong version) => upgradeRevision = version;

    internal void Sample(ForestryLogistics logistics, ulong version)
    {
        if (Source == null) return;
        double delivered = 0;
        int n = 0, queue = 0;
        foreach (var t in logistics.Trucks) {
            if (!Includes(t)) continue;
            if (n >= members.Count || members[n++] != t.Id) { Restart(logistics); return; }
            delivered += t.DeliveredOnOrder;
            if (Queued(t.Vehicle)) queue++;
        }
        if (n != members.Count || delivered < last) { Restart(logistics); return; }
        if (version != revision) {
            revision = version;
            Before = upgradeRevision == version && Samples == Window ? new(Volume, (double)totalQueue / Window) : null;
            After = null;
            upgradeRevision = null;
            Volume = totalQueue = Samples = index = 0;
        }
        if (Samples == Window) {
            Volume -= history[index].Wood;
            totalQueue -= history[index].Queue;
        } else Samples++;
        history[index] = (delivered - last, queue);
        index = (index + 1) % Window;
        Volume += delivered - last;
        last = delivered;
        Waiting = queue;
        totalQueue += queue;
        if (Before.HasValue && Samples == Window) After ??= new(Volume, (double)totalQueue / Window);
    }
}
