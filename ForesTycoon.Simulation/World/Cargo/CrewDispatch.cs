using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

/// <summary>One order for a marked felling: the game picks a free processor or skidder, a landing, a free truck and the plant for the wood (<c>WoodTaker</c>).</summary>
internal sealed record DispatchCrewCommand(int Tile) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.DispatchCrew, Tile, 0, 0, 0, false);
}

partial class ForestryLogistics
{
    /// <summary>A landing further than this from the felling is not reused: a new one goes beside the nearest road or trail.</summary>
    private const int CrewLandingReach = 8;

    // A processor carrying straight to a mill has no stack and needs no crew behind it.
    private ForestMachine WorkingProcessor => Machines.Find(m => Mine(m.Estate) && m.Kind == ForestMachineKind.Harvester && m.Target != null && !m.HomeRequested);
    private ForestMachine FreeMachine(ForestMachineKind kind) => Machines.Find(m => Mine(m.Estate) && m.Kind == kind && !m.Skidder && !m.Working && !m.HomeRequested && !m.Upkeep.Broken);
    private FleetTruck FreeTruck(TimberStack landing) => Trucks.Find(t => Mine(t.Estate) && t.Phase == TruckPhase.Parked && t.Source == null && !t.Upkeep.Broken && (!t.Craneless || landing.Loader));

    /// <summary>A marked felling no machine works for: the estate offers it a crew. Beside a working processor only a skidder that stands free,
    /// for a felling out of that one's reach; further processors are sent from the fleet list.</summary>
    internal bool AwaitsCrew(HarvestSite site) => InSeason(site) && (WorkingProcessor is not { } busy || FreeSkidder != null && !site.Tiles.Any(t => TilesApart(busy.Target.Tile, t) <= CrewLandingReach)) && !Machines.Exists(m => m.Skidder && m.Site == site) && site.Tiles.Any(t => forest.AvailableTimber(t, site.MarkedTrees) > 0);

    /// <summary>The crew went out while every truck was busy, and one stands free now: the same order sends it.</summary>
    internal bool LandingAwaitsTruck => AwaitsTruck(!OwnSites.Any(AwaitsCrew));
    private bool AwaitsTruck(bool left) => WaitingLanding(left) != null && Mills.Exists(TakesTimber);
    private const float WaitingLoad = 6;
    // Wood left behind at a landing waits its turn: a marked felling that has no crew yet comes first, unless the order asks for that wood.
    private TimberStack WaitingLanding(bool left) => Machines.Where(m => Mine(m.Estate) && m.Skidder && m.Site != null).Select(m => StackAt(m.Destination)).Prepend(CrewLanding)
        .Concat(Stacks.Where(s => Mine(s.Estate) && s.Volume >= WaitingLoad && left && IsRoadLanding(s.Tile)))
        .Where(landing => landing != null).OrderByDescending(landing => landing.Volume)   // where most wood lies; a crew's landing that is still empty last
        .FirstOrDefault(landing => FreeTruck(landing) != null && NeedsTruck(landing));
    // A crew whose felling is out of season stands idle in it: it goes to a job whose season is on, and that felling waits for its own.
    private ForestMachine FreeSkidder => Machines.Find(m => Mine(m.Estate) && m.Skidder && !m.Working && !m.HomeRequested && !m.Upkeep.Broken) ??
        Machines.Find(m => Mine(m.Estate) && m.Skidder && !m.HomeRequested && !m.Upkeep.Broken && WaitsForSeason(m));
    internal bool WaitsForSeason(ForestMachine machine) => Tuning[Tune.SeasonalForestry] >= .5 && machine.Site is { } site && !InSeason(site) &&
        machine.Crew is { Phase: SkidderPhase.AwaitStems, NoTree: true, Next: < 0 };
    private bool InSeason(HarvestSite site) => Tuning[Tune.SeasonalForestry] < .5 || new ForestWorkCalendar(forest.ForestYear).Allows(Gameplay, FellingSeason(site.Thinning));
    private ForestMachine FreeForwarder => FreeMachine(ForestMachineKind.Forwarder);
    /// <summary>The processor piles beside a trail, nothing clears the pile, and a forwarder stands free: the same order sends it.</summary>
    internal bool PileAwaitsForwarder => AwaitsForwarder(!OwnSites.Any(AwaitsCrew));
    internal bool AwaitsForwarder(bool left) => WaitingPile(left) != null && FreeForwarder != null;
    /// <summary>Wood lies somewhere and a vehicle for it stands free, whatever felling waits for a crew: an order without a tile sends it.</summary>
    internal bool WoodLeftBehind => AwaitsTruck(true) || AwaitsForwarder(true);
    private TimberStack WaitingPile(bool left) => Stacks.Where(s => left && Mine(s.Estate) && s.Volume >= WaitingLoad).OrderByDescending(s => s.Volume).Prepend(WorkingProcessor?.Target)
        .FirstOrDefault(pile => pile != null && IsForestPile(pile) && !Carried(pile));
    /// <summary>The stack the crew's truck serves: the processor's own beside a road, else the one its forwarder carries to.</summary>
    private TimberStack CrewLanding => WorkingProcessor?.Target is not { } pile ? null : !IsForestPile(pile) ? pile
        : Machines.Find(m => m.Source == pile) is { } forwarder ? StackAt(forwarder.Destination) : null;
    // A plant that somebody built works for its owner only; a mill that buys takes everybody's wood.
    private bool TakesTimber(Sawmill mill) => mill.TakesWood && mill.Works is not { Operational: false } && (mill.Works == null || Mine(mill.Estate));

    // Nobody carries from it, or the trucks there have more than three rounds waiting.
    private bool NeedsTruck(TimberStack landing) => !Carried(landing) ||
        Trucks.Where(t => t.Source == landing).Sum(t => t.Capacity) is > 0 and var load && landing.Volume > 3 * load;
    private bool Carried(TimberStack landing) => Trucks.Exists(t => t.Source == landing) ||
        Machines.Exists(m => m.Source == landing) || AllTracks.Any(line => line.From == landing.Tile);

    internal IEnumerable<int> DispatchCrewWork(int tile)
    {
        var carrier = new WorkResult<string>();
        bool left = tile < 0 || !OwnSites.Any(AwaitsCrew);
        if (AwaitsForwarder(left)) {
            var pile = WaitingPile(left);
            var upper = new WorkResult<(TimberStack Landing, bool Placed)>();
            foreach (int unit in UpperLandingWork(pile, upper)) yield return unit;
            if (upper.Value.Landing != null) {
                foreach (int unit in SendCrewForwarderWork(pile, upper.Value.Landing, upper.Value.Placed, carrier)) yield return unit;
                Status = $"{StackName(pile)} · {carrier.Value}.";
            }
            // A pile that no forwarder gets to does not keep the trucks at home.
            if (Carried(pile) || !AwaitsTruck(left)) yield break;
        }
        if (AwaitsTruck(left)) {
            var waitingLanding = WaitingLanding(left);
            foreach (int unit in SendCrewTruckWork(waitingLanding, carrier)) yield return unit;
            Status = $"#{waitingLanding.Id} sarang · {carrier.Value}.";
            yield break;
        }
        var site = OwnFellingFor(tile);
        if (site == null) { Status = "Itt nincs kijelölt kitermelés."; yield break; }
        var crew = FreeMachine(ForestMachineKind.Harvester) is { } processor ? SendProcessorCrewWork(processor, site)
            : FreeSkidder is { } skidder ? SendSkidderCrewWork(skidder, site) : null;
        if (crew == null) { Status = "Nincs szabad processzor vagy vonszoló a gépudvaron: vegyél egyet a telephelyen, vagy várd meg, amíg a másik munka véget ér."; yield break; }
        foreach (int unit in crew) yield return unit;
    }

    private IEnumerable<int> SendSkidderCrewWork(ForestMachine skidder, HarvestSite site)
    {
        var carrier = new WorkResult<string>();
        var away = new WorkResult<bool>();
        foreach (int unit in AssignSkidderWork(skidder, site.Tiles[0], away)) yield return unit;
        if (!away.Value) yield break;
        var upper = StackAt(skidder.Destination);
        foreach (int unit in SendCrewTruckWork(upper, carrier)) yield return unit;
        Status = $"Brigád kiküldve · #{skidder.Id} vonszoló → {StackName(upper)} · {carrier.Value}.";
    }

    private IEnumerable<int> SendProcessorCrewWork(ForestMachine processor, HarvestSite site)
    {
        var carrier = new WorkResult<string>();
        int centre = site.Tiles[site.Tiles.Length / 2];
        double Distance(int other) => terrain.TryGetTileCenter(centre, out var a) && terrain.TryGetTileCenter(other, out var b) ? (b - a).Length : double.MaxValue;
        var stack = Stacks.Where(s => Mine(s.Estate) && Distance(s.Tile) <= CrewLandingReach * terrain.TileWidth).MinBy(s => Distance(s.Tile));
        bool placed = stack == null;
        if (placed) {
            var nearest = new WorkResult<int>();
            foreach (int unit in NearestStackTileWork(Distance, CanPlaceStack, nearest)) yield return unit;
            int best = nearest.Value;
            if (best < 0 || !PlaceStack(best)) { Status = "Nincs hely sarangnak út vagy közelítő nyom mellett. Építs utat a vágás közelébe."; yield break; }
            stack = StackAt(best);
        }
        // The processor drives on roads, trails and the felling itself: a felling that touches none of them is cut off.
        var reach = new WorkResult<int[]>();
        foreach (int unit in FindPathWork(null, stack.Tile, t => Array.IndexOf(site.Tiles, t) >= 0 && DesignatedTimber(t) > 0, reach, agent: processor)) yield return unit;
        // Beside a trail the pile is the forwarder's: the truck's landing goes where the trail meets the road.
        TimberStack landing = stack;
        bool landingPlaced = false;
        if (reach.Value != null && IsForestPile(stack)) {
            var upper = new WorkResult<(TimberStack Landing, bool Placed)>();
            foreach (int unit in UpperLandingWork(stack, upper)) yield return unit;
            if (upper.Value.Landing == null) { if (placed) RemoveStack(stack.Tile); yield break; }
            (landing, landingPlaced) = upper.Value;
        }
        var sent = new WorkResult<bool>();
        if (reach.Value != null) foreach (int unit in AssignProcessorWork(processor, stack, sent)) yield return unit;
        if (!sent.Value) {
            if (landingPlaced) RemoveStack(landing.Tile);
            if (placed) RemoveStack(stack.Tile);
            if (reach.Value == null) Status = "A kijelölt vágás nem ér ki az úthoz. Húzz közelítőnyomot az úttól a vágásig (Termel · Közelítő nyom, 0), aztán indítsd újra a brigádot.";
            yield break;   // otherwise the status says what keeps the processor from the landing
        }
        if (landing == stack) foreach (int unit in SendCrewTruckWork(stack, carrier)) yield return unit;
        else foreach (int unit in SendCrewForwarderWork(stack, landing, landingPlaced, carrier)) yield return unit;
        // The processor's small bunk makes every tile to the pile dear: the pile belongs inside the stand, on a trail drawn into it.
        double carry = site.Tiles.Where(t => DesignatedTimber(t) > 0).Select(t => (double)TilesApart(stack.Tile, t)).DefaultIfEmpty(0).Average();
        string far = carry <= ProcessorCarryTiles ? "" :
            $" A processzor átlag {carry * TileMetres:0} m-t hord a rakásig, ez lassú és drága: húzd a közelítőnyomot az állomány közepéig, és a rakás oda kerül.";
        Status = $"Brigád kiküldve · #{processor.Id} processzor → {StackName(stack)} · {carrier.Value}.{far} {CrewEstimate(carry, stack, landing)}";
    }

    // What the chain should cost before it starts: machine time and fuel on flat, sound ground (HaulEconomics).
    // shortcut: legs are measured as the crow flies, so a winding trail or road costs more than this says; use the planned routes if the estimate has to be closer
    private string CrewEstimate(double carry, TimberStack pile, TimberStack landing)
    {
        double processor = HaulEconomics.Processor(Tuning, carry), total = processor;
        string text = $"Várható költség: processzor {carry * TileMetres:0} m · {processor:0.#}";
        if (landing != pile) {
            int leg = TilesApart(pile.Tile, landing.Tile);
            double forwarder = HaulEconomics.Forwarder(Tuning, leg);
            total += forwarder; text += $" + forwarder {leg * TileMetres:0} m · {forwarder:0.#}";
        }
        if (WoodTaker(landing) is { } mill) {
            int leg = TilesApart(landing.Tile, mill.TileId);
            double truck = HaulEconomics.Truck(Tuning, leg, RoadSurface.Gravel);
            total += truck; text += $" + teherautó {leg * TileMetres:0} m · {truck:0.#}";
        }
        return $"{text} = {total:0.#} eFt/m³, a fa árának {100 * total / TimberPrice(ForestSpecies.None):0}%-a (javítás, lejtő és keréknyom nélkül).";
    }

    /// <summary>A mean carry longer than this, in tiles, and the crew says so, and goes.</summary>
    private const int ProcessorCarryTiles = 4;

    // The free tile nearest by the caller's measure where a stack may stand; -1 when there is none.
    private IEnumerable<int> NearestStackTileWork(Func<int, double> distance, Func<int, bool> fits, WorkResult<int> result)
    {
        result.Value = -1;
        for (int t = 0; t < terrain.Tiles.Count; t++) {
            if (distance(t) < (result.Value < 0 ? double.MaxValue : distance(result.Value)) && fits(t)) result.Value = t;
            if ((t & 63) == 0) yield return 1;
        }
    }

    // Where the pile's trail runs into a road, the nearest landing a truck reaches: one that stands there, or a new one.
    private IEnumerable<int> UpperLandingWork(TimberStack pile, WorkResult<(TimberStack Landing, bool Placed)> result)
    {
        var path = new WorkResult<int[]>();
        foreach (int dock in DestinationDocks(pile.Tile)) {
            foreach (int unit in FindPathWork(null, dock, terrain.IsRoadTile, path, networkOnly: true)) yield return unit;
            if (path.Value != null) break;
        }
        if (path.Value == null || !terrain.TryGetTileCenter(path.Value[^1], out var junction)) {
            Status = "Az erdei rakás nyoma nem ér ki útra. Kösd a közelítőnyomot úthoz, aztán indítsd újra a brigádot.";
            yield break;
        }
        double reach = CrewLandingReach * terrain.TileWidth;
        double Distance(int tile) => terrain.TryGetTileCenter(tile, out var at) ? (at - junction).Length : double.MaxValue;
        result.Value = (Stacks.Where(s => Mine(s.Estate) && s != pile && Distance(s.Tile) <= reach && IsRoadLanding(s.Tile)).MinBy(s => Distance(s.Tile)), false);
        if (result.Value.Landing != null) yield break;
        var nearest = new WorkResult<int>();
        foreach (int unit in NearestStackTileWork(t => Distance(t) + (Distance(t) <= reach && AtGate(t) ? reach : 0), t => Distance(t) <= reach && CanPlaceStack(t) && IsRoadLanding(t), nearest)) yield return unit;
        if (nearest.Value >= 0 && PlaceStack(nearest.Value)) result.Value = (StackAt(nearest.Value), true);
        else Status = "A közelítőnyom torkolatánál nincs hely felső rakodónak az út mellett. Tisztíts helyet az út mellett, aztán indítsd újra a brigádot.";
    }

    private IEnumerable<int> SendCrewForwarderWork(TimberStack pile, TimberStack landing, bool landingPlaced, WorkResult<string> result)
    {
        var forwarder = FreeForwarder;
        if (forwarder == null) {
            result.Value = "nincs szabad forwarder: a fa az erdei rakáson marad, amíg egy felszabadul (Termel · Kitermelés · Kihordó küldése)";
            yield break;
        }
        var sent = new WorkResult<bool>();
        foreach (int unit in AssignForwarderWork(forwarder, pile, landing.Tile, sent)) yield return unit;
        if (!sent.Value) {
            if (landingPlaced) RemoveStack(landing.Tile);   // no orphan landing a forwarder cannot reach
            result.Value = "a forwarder nem indult: " + Status;
            yield break;
        }
        var truck = new WorkResult<string>();
        foreach (int unit in SendCrewTruckWork(landing, truck)) yield return unit;
        result.Value = $"#{forwarder.Id} forwarder → {StackName(landing)} · {truck.Value}";
    }

    /// <summary>The plant a landing's wood goes to. First one that takes most of what lies here, before the crew's first logs one that saws;
    /// of those the estate's own while it wants wood, then a buyer; of those the nearest.</summary>
    private Sawmill WoodTaker(TimberStack landing, List<Sawmill> except = null)
    {
        bool Takes(Sawmill mill) => landing.Volume < 1 ? mill.Kind is ForestIndustry.EstateSawmill or ForestIndustry.Sawmill : landing.Available(DestinationGrade(mill.TileId)) >= landing.Volume / 2;
        Sawmill best = null;
        (int Rank, int Away) key = default;
        foreach (var mill in Mills) {
            if (!TakesTimber(mill) || except?.Contains(mill) == true) continue;
            var at = ((Takes(mill) ? 0 : 3) + (mill.WantsWood ? 0 : mill.Works == null ? 1 : 2), TilesApart(landing.Tile, mill.TileId));
            if (best == null || at.CompareTo(key) < 0) (best, key) = (mill, at);
        }
        return best;
    }

    /// <summary>What lies at the landing changes while a crew works: an empty truck that the crew order sent goes with the next load where that one belongs.</summary>
    private IEnumerable<int> RedirectTruckWork(FleetTruck truck)
    {
        var v = truck.Vehicle;
        if (!truck.Dispatched || !truck.OnHaul || truck.HomeRequested || v.CargoAmount > .0001f || v.DetourCooldown > 0 || truck.Source.Volume < 1 ||
            !v.Transit && v.TransportState is not (VehicleTransportState.Waiting or VehicleTransportState.Loading or VehicleTransportState.Returning) ||
            WoodTaker(truck.Source) is not { } mill || mill.TileId == truck.Destination) yield break;
        v.DetourCooldown = 10;
        var plan = new WorkResult<TruckJourney>();
        foreach (int unit in TruckJourneyWork(truck, truck.Source.Tile, mill.TileId, plan, v.Transit ? -1 : v.Route[0])) yield return unit;
        if (plan.Value.Route == null) yield break;
        truck.Destination = mill.TileId;
        if (!v.Transit) v.SawmillTileId = mill.TileId;
    }

    internal IEnumerable<int> SendCrewTruckWork(TimberStack landing, WorkResult<string> result)
    {
        var mill = WoodTaker(landing);
        var truck = FreeTruck(landing);
        result.Value = mill == null ? "nincs fát fogadó üzem, a fa a sarangon marad"
            : !NeedsTruck(landing) ? "a sarangot már hordják"
            : truck == null && Trucks.Exists(t => Mine(t.Estate) && t.Phase == TruckPhase.Parked && t.Source == null && t.Craneless)
                ? $"a teherautódon nincs daru: ide rakodógép kell ({LoaderPrice:N0} eFt, Gépek · Rakodók)"
            : truck == null ? "nincs szabad teherautó: amint egy hazaér, küldd ki (Termel · Kitermelés · Teherautó küldése)" : null;
        if (result.Value != null) yield break;
        // One no road leads to is left out, and the next best gets the wood.
        for (var cutOff = new List<Sawmill>(); ; mill = WoodTaker(landing, cutOff)) {
            foreach (int unit in AssignTimberHaulWork(new(0, landing.Id, mill.TileId, -1, FleetVehicleType.Truck, truck.Id))) yield return unit;
            cutOff.Add(mill);
            if (LastTimberHaul.Accepted || WoodTaker(landing, cutOff) == null) break;
        }
        truck.Dispatched = LastTimberHaul.Accepted;
        result.Value = LastTimberHaul.Accepted ? $"a #{truck.Id} teherautó a {mill.Kind.Label()} felé hordja" : "a teherautó nem indult: " + Status;
    }
}

partial class SimulationWorld
{
    internal void QueueDispatchCrew(int tile) => Enqueue(new DispatchCrewCommand(tile));
}
