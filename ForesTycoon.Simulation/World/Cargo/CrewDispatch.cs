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
    internal bool LandingAwaitsTruck => WorkingProcessor?.Target is { } landing && FreeTruck != null && !Carried(landing) && Mills.Exists(TakesTimber);
    private static bool TakesTimber(Sawmill mill) => mill.TakesWood && mill.Works is not { Operational: false };

    private bool Carried(TimberStack landing) => Trucks.Exists(t => t.Source == landing) ||
        Machines.Exists(m => m.Source == landing) || AllTracks.Any(line => line.From == landing.Tile);

    internal IEnumerable<int> DispatchCrewWork(int tile)
    {
        var carrier = new WorkResult<string>();
        if (LandingAwaitsTruck) {
            var landing = WorkingProcessor.Target;
            foreach (int unit in SendCrewTruckWork(landing, carrier)) yield return unit;
            Status = $"#{landing.Id} sarang · {carrier.Value}.";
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
        var sent = new WorkResult<bool>();
        if (reach.Value != null) foreach (int unit in AssignProcessorWork(processor, stack, sent)) yield return unit;
        if (!sent.Value) {
            if (placed) RemoveStack(stack.Tile);
            if (reach.Value == null) Status = "A kijelölt vágás nem ér ki az úthoz. Húzz közelítőnyomot az úttól a vágásig (Épít · Közelítőnyom), aztán indítsd újra a brigádot.";
            yield break;   // otherwise the status says what keeps the processor from the landing
        }
        foreach (int unit in SendCrewTruckWork(stack, carrier)) yield return unit;
        Status = $"Brigád kiküldve · #{processor.Id} processzor → #{stack.Id} sarang · {carrier.Value}.";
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
