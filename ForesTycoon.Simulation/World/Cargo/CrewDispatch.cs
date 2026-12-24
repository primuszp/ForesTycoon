using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

/// <summary>One order for a marked felling: the game picks a free processor, a landing, a free truck and the nearest mill.</summary>
internal sealed record DispatchCrewCommand(int Tile) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.DispatchCrew, Tile, 0, 0, 0, false);
}

partial class ForestryLogistics
{
    /// <summary>A landing further than this from the felling is not reused: a new one goes beside the nearest road or trail.</summary>
    private const int CrewLandingReach = 8;

    private ForestMachine WorkingProcessor => Machines.Find(m => m.Kind == ForestMachineKind.Harvester && m.Working && !m.HomeRequested);
    private FleetTruck FreeTruck => Trucks.Find(t => t.Phase == TruckPhase.Parked && t.Source == null && !t.Upkeep.Broken);

    /// <summary>A marked felling no processor works for: the estate offers it a crew. Further crews are sent from the fleet list.</summary>
    internal bool AwaitsCrew(HarvestSite site) => WorkingProcessor == null && site.Tiles.Any(t => DesignatedTimber(t) > 0);

    /// <summary>The crew went out while every truck was busy, and one stands free now: the same order sends it.</summary>
    internal bool LandingAwaitsTruck => CrewLanding is { } landing && FreeTruck != null && !Carried(landing) && Mills.Exists(TakesTimber);
    private ForestMachine FreeForwarder => Machines.Find(m => m.Kind == ForestMachineKind.Forwarder && !m.Working && !m.HomeRequested && !m.Upkeep.Broken);
    /// <summary>The processor piles beside a trail, nothing clears the pile, and a forwarder stands free: the same order sends it.</summary>
    internal bool PileAwaitsForwarder => WorkingProcessor?.Target is { } pile && IsForestPile(pile) && !Carried(pile) && FreeForwarder != null;
    private bool IsForestPile(TimberStack stack) => terrain.HasNetworkDock(stack.Tile) && !IsRoadLanding(stack.Tile);
    /// <summary>The stack the crew's truck serves: the processor's own beside a road, else the one its forwarder carries to.</summary>
    private TimberStack CrewLanding => WorkingProcessor?.Target is not { } pile ? null : !IsForestPile(pile) ? pile
        : Machines.Find(m => m.Source == pile) is { } forwarder ? StackAt(forwarder.Destination) : null;
    private static bool TakesTimber(Sawmill mill) => mill.TakesWood && mill.Works is not { Operational: false };

    private bool Carried(TimberStack landing) => Trucks.Exists(t => t.Source == landing) ||
        Machines.Exists(m => m.Source == landing) || AllTracks.Any(line => line.From == landing.Tile);

    internal IEnumerable<int> DispatchCrewWork(int tile)
    {
        var carrier = new WorkResult<string>();
        if (PileAwaitsForwarder) {
            var pile = WorkingProcessor.Target;
            var upper = new WorkResult<TimberStack>();
            foreach (int unit in UpperLandingWork(pile, upper)) yield return unit;
            if (upper.Value == null) { Status = NoUpperLanding; yield break; }
            foreach (int unit in SendCrewForwarderWork(pile, upper.Value, carrier)) yield return unit;
            Status = $"{StackName(pile)} · {carrier.Value}.";
            yield break;
        }
        if (LandingAwaitsTruck) {
            var waitingLanding = CrewLanding;
            foreach (int unit in SendCrewTruckWork(waitingLanding, carrier)) yield return unit;
            Status = $"#{waitingLanding.Id} sarang · {carrier.Value}.";
            yield break;
        }
        var site = Sites.Find(s => Array.IndexOf(s.Tiles, tile) >= 0);
        if (site == null && CompartmentAt(tile) is { } parcel) site = Sites.Find(s => s.CompartmentNumber == parcel.Number);
        if (site == null) { Status = "Itt nincs kijelölt kitermelés."; yield break; }
        var processor = Machines.Find(m => m.Kind == ForestMachineKind.Harvester && !m.Working && !m.HomeRequested && !m.Upkeep.Broken);
        if (processor == null) { Status = "Nincs szabad processzor a gépudvaron: vegyél egyet a telephelyen, vagy várd meg, amíg a másik munka véget ér."; yield break; }
        int centre = site.Tiles[site.Tiles.Length / 2];
        double Distance(int other) => terrain.TryGetTileCenter(centre, out var a) && terrain.TryGetTileCenter(other, out var b) ? (b - a).Length : double.MaxValue;
        var stack = Stacks.Where(s => Distance(s.Tile) <= CrewLandingReach * terrain.TileWidth).MinBy(s => Distance(s.Tile));
        bool placed = stack == null;
        if (placed) {
            int best = -1;
            for (int t = 0; t < terrain.Tiles.Count; t++) {
                if (CanPlaceStack(t) && (best < 0 || Distance(t) < Distance(best))) best = t;
                if ((t & 63) == 0) yield return 1;
            }
            if (best < 0 || !PlaceStack(best)) { Status = "Nincs hely sarangnak út vagy közelítő nyom mellett. Építs utat a vágás közelébe."; yield break; }
            stack = StackAt(best);
        }
        // The processor drives on roads, trails and the felling itself: a felling that touches none of them is cut off.
        var reach = new WorkResult<int[]>();
        foreach (int unit in FindPathWork(null, stack.Tile, t => Array.IndexOf(site.Tiles, t) >= 0 && DesignatedTimber(t) > 0, reach, agent: processor)) yield return unit;
        // Beside a trail the pile is the forwarder's: the truck's landing goes where the trail meets the road.
        TimberStack landing = stack;
        int stacksBefore = Stacks.Count;
        if (reach.Value != null && IsForestPile(stack)) {
            var upper = new WorkResult<TimberStack>();
            foreach (int unit in UpperLandingWork(stack, upper)) yield return unit;
            if (upper.Value == null) { if (placed) RemoveStack(stack.Tile); Status = NoUpperLanding; yield break; }
            landing = upper.Value;
        }
        bool landingPlaced = landing != stack && Stacks.Count > stacksBefore;
        var sent = new WorkResult<bool>();
        if (reach.Value != null) foreach (int unit in AssignProcessorWork(processor, stack, sent)) yield return unit;
        if (!sent.Value) {
            if (landingPlaced) RemoveStack(landing.Tile);
            if (placed) RemoveStack(stack.Tile);
            if (reach.Value == null) Status = "A kijelölt vágás nem ér ki az úthoz. Húzz közelítőnyomot az úttól a vágásig (Épít · Közelítőnyom), aztán indítsd újra a brigádot.";
            yield break;   // otherwise the status says what keeps the processor from the landing
        }
        if (landing == stack) foreach (int unit in SendCrewTruckWork(stack, carrier)) yield return unit;
        else foreach (int unit in SendCrewForwarderWork(stack, landing, carrier)) yield return unit;
        int carry = reach.Value.Length - 1;
        string far = carry <= ProcessorCarryTiles ? "" :
            $" A processzor {carry * terrain.TileWidth / Engine.WorldScale.MetresToWorld:0} m-t hord a rakásig: közelebb húzott közelítőnyom vagy út rövidítené.";
        Status = $"Brigád kiküldve · #{processor.Id} processzor → {StackName(stack)} · {carrier.Value}.{far}";
    }

    /// <summary>Further than this the processor's small bunk makes the carry dear; the crew says so, and goes.</summary>
    private const int ProcessorCarryTiles = 5;
    private const string NoUpperLanding = "A közelítőnyom torkolatánál nincs hely felső rakodónak az út mellett. Tisztíts helyet az út mellett, aztán indítsd újra a brigádot.";

    // Where the pile's trail runs into a road, the nearest landing a truck reaches: one that stands there, or a new one.
    private IEnumerable<int> UpperLandingWork(TimberStack pile, WorkResult<TimberStack> result)
    {
        var path = new WorkResult<int[]>();
        foreach (int dock in DestinationDocks(pile.Tile)) {
            foreach (int unit in FindPathWork(null, dock, terrain.IsRoadTile, path, networkOnly: true)) yield return unit;
            if (path.Value != null) break;
        }
        if (path.Value == null || !terrain.TryGetTileCenter(path.Value[^1], out var junction)) yield break;
        double reach = CrewLandingReach * terrain.TileWidth;
        double Distance(int tile) => terrain.TryGetTileCenter(tile, out var at) ? (at - junction).Length : double.MaxValue;
        result.Value = Stacks.Where(s => s != pile && Distance(s.Tile) <= reach && IsRoadLanding(s.Tile)).MinBy(s => Distance(s.Tile));
        if (result.Value != null) yield break;
        int best = -1;
        for (int t = 0; t < terrain.Tiles.Count; t++) {
            if (Distance(t) <= reach && (best < 0 || Distance(t) < Distance(best)) && CanPlaceStack(t) && IsRoadLanding(t)) best = t;
            if ((t & 63) == 0) yield return 1;
        }
        if (best >= 0 && PlaceStack(best)) result.Value = StackAt(best);
    }

    private IEnumerable<int> SendCrewForwarderWork(TimberStack pile, TimberStack landing, WorkResult<string> result)
    {
        var forwarder = FreeForwarder;
        if (forwarder == null) {
            result.Value = "nincs szabad forwarder: a fa az erdei rakáson marad, amíg egy felszabadul (a Brigád indítása gomb kiküldi)";
            yield break;
        }
        var sent = new WorkResult<bool>();
        foreach (int unit in AssignForwarderWork(forwarder, pile, landing.Tile, sent)) yield return unit;
        if (!sent.Value) { result.Value = "a forwarder nem indult: " + Status; yield break; }
        var truck = new WorkResult<string>();
        foreach (int unit in SendCrewTruckWork(landing, truck)) yield return unit;
        result.Value = $"#{forwarder.Id} forwarder → {StackName(landing)} · {truck.Value}";
    }

    private IEnumerable<int> SendCrewTruckWork(TimberStack landing, WorkResult<string> result)
    {
        double Distance(Sawmill mill) => terrain.TryGetTileCenter(landing.Tile, out var a) && terrain.TryGetTileCenter(mill.TileId, out var b) ? (b - a).Length : double.MaxValue;
        var mill = Mills.Where(TakesTimber).MinBy(Distance);
        var truck = FreeTruck;
        result.Value = mill == null ? "nincs fát fogadó üzem, a fa a sarangon marad"
            : Carried(landing) ? "a sarangot már hordják"
            : truck == null ? "nincs szabad teherautó: amint egy hazaér, a Brigád indítása gomb kiküldi" : null;
        if (result.Value != null) yield break;
        foreach (int unit in AssignTimberHaulWork(new(0, landing.Id, mill.TileId, -1, FleetVehicleType.Truck, truck.Id))) yield return unit;
        result.Value = LastTimberHaul.Accepted ? $"a #{truck.Id} teherautó a {mill.Kind.Label()} felé hordja" : "a teherautó nem indult: " + Status;
    }
}

partial class SimulationWorld
{
    internal void QueueDispatchCrew(int tile) => Enqueue(new DispatchCrewCommand(tile));
}
