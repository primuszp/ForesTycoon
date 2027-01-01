using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>
/// Runs an estate with the orders a player gives: it fells the best wood in reach and replants, has the wood carried, buys the machine
/// its work waits for, opens the development tree and founds plants. It reads every decision from the world, so it goes on after a load.
/// </summary>
internal sealed class ComputerForester(SimulationWorld world, int estate = 0)
{
    private const int LookTicks = 60;            // eight seconds of play between two looks
    private const double Reserve = 800;          // kept for wages, fuel and repairs
    private const int CutSide = 5, CutReach = 16; // a trail to the middle of such a square serves every corner of it
    private const double CutVolume = 12;
    private const float WorthATrip = 4;
    private static readonly ForestIndustry[] Founding = [ForestIndustry.Sawmill, ForestIndustry.TimberMerchant, ForestIndustry.PowerPlant, ForestIndustry.CoalMine, ForestIndustry.PaperMill,
        ForestIndustry.KaolinPit, ForestIndustry.ChemicalWorks, ForestIndustry.PrintWorks];

    /// <summary>What it has just done, for a log or the news of the day.</summary>
    internal Action<string> Say = _ => { };
    // Tried in vain since it took over: it does not try the same again at every look.
    private readonly HashSet<HarvestSite> cutOff = new();
    private readonly HashSet<int> cut = new();
    private readonly HashSet<ForestMachine> mended = new();
    private readonly HashSet<TimberStack> lostPiles = new();
    private readonly HashSet<ForestIndustry> noPlace = new();
    private bool noParking, outOfWood;
    private int month = -1;

    private ForestryLogistics L => world.Logistics;
    private IEnumerable<ForestMachine> Machines => L.Machines.Where(m => m.Estate == estate);
    private IEnumerable<FleetTruck> Trucks => L.Trucks.Where(t => t.Estate == estate);
    private IEnumerable<TimberStack> Stacks => L.Stacks.Where(s => s.Estate == estate);
    private IEnumerable<HarvestSite> Sites => L.Sites.Where(s => s.Estate == estate);
    private IEnumerable<Depot> Depots => L.Depots.Where(d => d.Estate == estate);
    private IEnumerable<Sawmill> Plants => L.Mills.Where(m => m.Works != null && m.Estate == estate);
    private int Rows => world.Map.Settings.TileRows;
    private int Columns => world.Map.Settings.TileColumns;
    private bool FellingSeason => new ForestWorkCalendar(world.Forest.ForestYear).Allows(world.Forest.Gameplay, "forest.fellSeason");
    private void Do(Action order) { order(); world.ExecutePendingCommands(); }

    /// <summary>After every step of the world.</summary>
    internal void Update()
    {
        if (world.SimulationTick % LookTicks != 0 || !Depots.Any()) return;
        int before = L.Acting.Number;
        L.Act(estate);   // it reads its own money and its orders go out in its own name
        try { Look(); } finally { L.Act(before); }
    }

    private void Look()
    {
        SendCrews();
        var date = new ForestWorkCalendar(world.Forest.ForestYear);
        if (date.Month == month) return;
        month = date.Month;
        if (month is 3 or 9) Replant();
        if (month == 1) { lostPiles.Clear(); noPlace.Clear(); noParking = false; }   // a year later the ground or the purse may allow it
        KeepRoads();
        ReopenTrail();
        Invest();
        foreach (var mill in Plants.ToArray()) {
            // A plant works as fast as its condition allows.
            if (mill.Works is { Operational: true, Condition: < .7 } && world.Balance > Reserve) Do(() => world.QueuePlantRenovation(mill.TileId));
            Supply(mill);
        }
    }

    private void SendCrews()
    {
        int crews = Machines.Count(m => (m.Skidder || m.Kind == ForestMachineKind.Harvester) && (!m.Working || m.Skidder && L.WaitsForSeason(m)) && !m.HomeRequested && !m.Upkeep.Broken);
        // Felled wood nobody carries earns nothing: first it clears what lies there.
        if (crews > 0 && FellingSeason && !Sites.Any(Awaits) && Stacks.Where(Reached).Sum(s => s.Volume) < 4 * Trucks.Sum(t => t.Capacity)) MarkFelling();
        foreach (var site in Sites.Where(Awaits).ToArray()) {
            if (crews <= 0) break;
            if (!Sent(site)) {
                // Its trail has grown over, or the nearest one lies too far: a new one goes to its middle.
                int middle = site.Tiles[site.Tiles.Length / 2];
                if (NearestNetwork(middle) is { Away: <= CutReach } from) DrawTrail(from.Tile, middle);
                if (!Sent(site)) cutOff.Add(site);
            }
            if (!cutOff.Contains(site)) crews--;
            Say($"{(site.Thinning ? "thin" : "fell")} {site.Tiles.Sum(L.DesignatedTimber):0} m3: {L.Status}");
        }
        HelpCutOffSkidders();
        FreeIdleTruck();
        if (L.WoodLeftBehind) {
            Do(() => world.QueueDispatchCrew(-1));
            // The fullest pile's trail has grown over: without a way out it would keep the forwarder from the others too.
            if (L.WoodLeftBehind && Stacks.Where(s => L.IsForestPile(s) && !Machines.Any(m => m.Source == s)).MaxBy(s => s.Volume) is { } pile &&
                NearestNetwork(pile.Tile, road: true) is { Away: <= CutReach } from) DrawTrail(from.Tile, pile.Tile);
        }

        bool Sent(HarvestSite site)
        {
            Do(() => world.QueueDispatchCrew(site.Tiles[0]));
            return !L.AwaitsCrew(site) || Machines.Any(m => m.Crew?.Next is { } next && Array.IndexOf(site.Tiles, next) >= 0);
        }
        bool Awaits(HarvestSite site) => !cutOff.Contains(site) && L.CampOpen(site) && L.AwaitsCrew(site);
    }

    /// <summary>One whose trail has grown over under it gets a new one; when that does not help either, it comes home.</summary>
    private void HelpCutOffSkidders()
    {
        mended.RemoveWhere(m => !m.PathBlocked);
        foreach (var m in Machines.Where(m => m is { Skidder: true, PathBlocked: true, Crew.Stand: >= 0 }).ToArray()) {
            // Cut off where it stands, or from the place it works at.
            int stand = world.Map.IsNetworkTile(m.Tile) && !m.HomeRequested ? m.Crew.Stand : m.Tile;
            // Without money for it the trail comes later: the people out there wait for the machine.
            if (!world.Map.IsNetworkTile(stand) || mended.Add(m)) DrawTrail(NearestNetwork(stand, road: true).Tile, stand);
            else if (!m.HomeRequested) Do(() => world.QueueSendHome(m.Id, truck: false));
            else continue;
            Say($"skidder {m.Id} cut off from {stand / Rows},{stand % Rows}: {(m.HomeRequested ? "home" : "new trail")}, {world.TrailRefusal}, {L.Status}");
        }
    }

    /// <summary>The trail turns once. When something stands in its way, the other turn may be free.</summary>
    private void DrawTrail(int from, int to)
    {
        Do(() => world.QueueSkidTrailPath(from, to, false));
        if (world.TrailRefusal != null) Do(() => world.QueueSkidTrailPath(to, from, false));
    }

    /// <summary>A truck that waits at an empty landing while wood lies at another is called home: from there the next order sends it on.</summary>
    private void FreeIdleTruck()
    {
        var left = Stacks.Where(s => s.Volume >= 12 && L.IsRoadLanding(s.Tile) && !Trucks.Any(t => t.Source == s)).ToList();
        if (left.Count == 0 || Trucks.Any(t => t.Phase == TruckPhase.Parked && !t.Upkeep.Broken && !t.Craneless)) return;
        if (Trucks.FirstOrDefault(t => t is { HomeRequested: false, Vehicle.CargoAmount: 0, Source: not null } && L.AvailableFor(t) < WorthATrip && (t.YieldingBay || t is { Phase: TruckPhase.Working, Vehicle.TransportState: VehicleTransportState.Waiting }) &&
            (!t.Craneless || left.Exists(s => s.Loader))) is { } idle) Do(() => world.QueueSendHome(idle.Id, truck: true));
    }

    /// <summary>A worn road cuts off what lies beyond it: every road is under maintenance, and one that wore down before gets mended.</summary>
    private void KeepRoads()
    {
        for (int t = 0; t < world.Map.Tiles.Count; t++) {
            if (!world.Map.IsRoadTile(t)) continue;
            int tile = t;
            if (!world.IsMaintainedRoad(t)) Do(() => world.QueueRoadMaintenance(tile, tile, true));
            if (world.Map.GetRoadCondition(t) < .5 && world.Balance > Reserve) Do(() => world.QueueRoadRepair(tile, tile));
        }
    }

    private bool Reached(TimberStack stack) => L.IsRoadLanding(stack.Tile) || L.IsForestPile(stack);

    /// <summary>A trail grows over in a few years, and the pile beside it with it: the fullest one gets a new trail.</summary>
    private void ReopenTrail()
    {
        if (world.Balance <= 0 || Stacks.Where(s => s.Volume >= 6 && !Reached(s) && !lostPiles.Contains(s) && !Machines.Any(m => m.Source == s)).MaxBy(s => s.Volume) is not { } lost) return;
        var from = NearestNetwork(lost.Tile);
        if (from.Away <= 2 * CutReach) DrawTrail(from.Tile, lost.Tile);
        if (!Reached(lost)) lostPiles.Add(lost);
        Say($"trail to {lost.Volume:0} m3 at {lost.Tile / Rows},{lost.Tile % Rows}: {L.Status}");
    }

    /// <summary>The fullest square for its distance from the network; a trail is drawn to its middle first.</summary>
    private void MarkFelling()
    {
        (double Score, int U, int V, int Road) best = default;
        for (int u = 2; u < Columns - CutSide - 2; u += 2)
            for (int v = 2; v < Rows - CutSide - 2; v += 2) {
                double volume = 0;
                foreach (int tile in Square(u, v)) {
                    if (!L.OwnLand(tile) || cut.Contains(tile) || L.SiteAt(tile) != null || world.Map.HasDynamicWater(world.Map.Tiles[tile])) { volume = 0; break; }
                    volume += world.Forest.AvailableTimber(tile);
                }
                if (volume < CutVolume) continue;
                var (road, away) = NearestNetwork((u + CutSide / 2) * Rows + v + CutSide / 2);
                double score = volume / (6 + away);
                if (away <= CutReach && score > best.Score) best = (score, u, v, road);
            }
        outOfWood = best.Score == 0;
        if (outOfWood) return;
        int middle = (best.U + CutSide / 2) * Rows + best.V + CutSide / 2;
        if (!world.Map.IsNetworkTile(middle)) DrawTrail(best.Road, middle);
        Do(() => world.QueueHarvestForestArea(best.U * Rows + best.V, (best.U + CutSide - 1) * Rows + best.V + CutSide - 1));
        cut.UnionWith(Square(best.U, best.V));
    }

    private (int Tile, int Away) NearestNetwork(int tile, bool road = false)
    {
        (int Tile, int Away) best = (-1, int.MaxValue);
        for (int t = 0; t < world.Map.Tiles.Count; t++) {
            int away = Math.Abs(t / Rows - tile / Rows) + Math.Abs(t % Rows - tile % Rows);
            if (away < best.Away && (road ? world.Map.IsRoadTile(t) : world.Map.IsNetworkTile(t))) best = (t, away);
        }
        return best;
    }

    private IEnumerable<int> Square(int u, int v)
    {
        for (int du = 0; du < CutSide; du++) for (int dv = 0; dv < CutSide; dv++) yield return (u + du) * Rows + v + dv;
    }

    private void Replant()
    {
        int planted = 0;
        for (int tile = 0; tile < world.Map.Tiles.Count && planted < 40 && world.Balance > Reserve; tile++) {
            if (!world.Forest.IndividualTrees.TryGet(tile, out var patch) || patch.Count > 0 || patch.Stumps is not { Count: > 0 } || !L.OwnLand(tile) ||
                world.Map.IsNetworkTile(tile) || L.SiteAt(tile) != null || world.Forest.AvailableTimber(tile) > 0) continue;
            double before = world.Expenses;
            Do(() => world.QueuePlantForest(tile, ForestSpecies.Spruce));
            if (world.Expenses > before) { planted++; cut.Remove(tile); }
        }
        if (planted > 0) Say($"planted {planted} tiles");
    }

    /// <summary>The most urgent first: what comes after it is paid only from what this one leaves over.</summary>
    private void Invest()
    {
        double free = world.Balance - Reserve;
        // With nothing left to fell, land comes before machines; otherwise it is bought from what they leave over.
        if (outOfWood) BuyLand();
        if (WantedMachine() is { } type && Spend(L.PurchasePrice(type))) Buy(type);
        // One building site at a time, and the next only when the last one works.
        if (Plants.All(m => m.Works.Operational) && Founding.Where(k => !noPlace.Contains(k) && !Plants.Any(m => m.Kind == k)).Cast<ForestIndustry?>().FirstOrDefault() is { } plant &&
            world.Opened(DevelopmentTree.For(plant)) && Spend(L.PlantPrice(plant))) Found(plant);
        foreach (var node in DevelopmentTree.Nodes.Where(n => world.StateOf(n) == DevelopmentState.Ready).OrderBy(n => n.Fee))
            if (Spend(node.Fee)) { Do(() => world.QueueOpenDevelopment(node.Id)); Say("OPEN " + node.Name); }
        if (!outOfWood) BuyLand();

        void BuyLand()
        {
            if (L.Land is not { } land) return;
            // Every parcel costs what its wood is worth: the best one has the most of it nearest to a road or trail.
            var parcel = Enumerable.Range(0, land.Owners.Length).Where(p => land.Owners[p] == LandRegister.State && land.Touches(p, estate))
                .Select(p => (Number: p, Price: world.LandPrice(p), Away: land.Tiles(p).Min(t => NearestNetwork(t).Away))).Where(p => p.Price > 800 && p.Away <= CutReach)
                .OrderByDescending(p => p.Price / (6 + p.Away)).FirstOrDefault();
            if (parcel.Price > 0 && Spend(parcel.Price)) { Do(() => world.QueueBuyLand(parcel.Number)); Say($"LAND {parcel.Number}: {L.Status}"); }
        }
        bool Spend(double price) { free -= price; return free >= 0; }
    }

    /// <summary>The machine the estate's work waits for, or null while the chain runs evenly.</summary>
    internal FleetVehicleType? WantedMachine()
    {
        var fellers = Machines.Where(m => m.Skidder || m.Kind == ForestMachineKind.Harvester).ToArray();
        var forwarders = Machines.Where(m => m.Kind == ForestMachineKind.Forwarder && !m.Skidder).ToArray();
        float Waiting(bool road) => Stacks.Where(s => road ? L.IsRoadLanding(s.Tile) : L.IsForestPile(s)).Sum(s => s.Volume);
        // With a crane of its own a truck serves any landing.
        var truck = world.Opened(DevelopmentTree.CraneTruck) ? FleetVehicleType.Truck : world.Opened(DevelopmentTree.CraneRear) ? FleetVehicleType.CraneRear : FleetVehicleType.OldTruck;
        if (fellers.Length == 0) return FleetVehicleType.Skidder;
        if (truck != FleetVehicleType.OldTruck && Trucks.All(t => t.Craneless)) return truck;
        if (world.Opened(DevelopmentTree.Forwarder) && Waiting(road: false) > 20 * (1 + forwarders.Length) && forwarders.All(m => m.Working) && forwarders.Length < 3) return FleetVehicleType.Forwarder;
        // Three rounds for every truck may wait, as when a crew asks for a second truck; more than that and they fall behind.
        if (Waiting(road: true) > 3 * Trucks.Sum(t => t.Capacity) && Trucks.All(t => t.Phase != TruckPhase.Parked || t.Upkeep.Broken) && Trucks.Count() < 6) return truck;
        if (fellers.Length >= 5 || !fellers.All(m => m.Working) || Waiting(road: true) >= Trucks.Sum(t => t.Capacity)) return null;
        // A processor leaves its wood beside the trail: without the money for a forwarder as well, what it fells stays there.
        bool pair = world.Opened(DevelopmentTree.Forwarder) && !Array.Exists(fellers, m => !m.Skidder) &&
            world.Balance - Reserve >= L.PurchasePrice(FleetVehicleType.Processor) + (forwarders.Length > 0 ? 0 : L.PurchasePrice(FleetVehicleType.Forwarder));
        return pair ? FleetVehicleType.Processor : fellers.Count(m => m.Skidder) < 3 ? FleetVehicleType.Skidder : null;
    }

    private void Buy(FleetVehicleType type)
    {
        if (Depots.FirstOrDefault(d => d.Hall == null && L.FreeYard(d) != null) is { } depot) { Do(() => world.QueuePurchase(depot.TileId, type)); Say($"BUY {type}: {L.Status}"); }
        else if (!noParking && world.Opened(DevelopmentTree.Yard)) Park(Depots.First());
    }

    private void Park(Depot depot)
    {
        int lots = L.Lots(depot);
        foreach (int tile in Enumerable.Range(0, world.Map.Tiles.Count).Where(t => L.OwnLand(t) && Math.Abs(t / Rows - depot.TileId / Rows) <= 4 && Math.Abs(t % Rows - depot.TileId % Rows) <= 4)) {
            Do(() => world.QueuePlaceParking(tile));
            if (L.Lots(depot) == lots && L.Status.Contains("buldózer")) {
                Do(() => world.QueueBulldoze(tile, tile + Rows + 1, BulldozeFilter.Trees));
                Do(() => world.QueuePlaceParking(tile));
            }
            if (L.Lots(depot) > lots) { Say($"PARKING at {tile / Rows},{tile % Rows}"); return; }
        }
        noParking = true;
        Say("no place for parking: " + L.Status);
    }

    private void Found(ForestIndustry kind)
    {
        int side = kind.PlotSide(), depot = Depots.First().TileId, count = L.Mills.Count, tried = 0;
        foreach (int tile in Enumerable.Range(0, world.Map.Tiles.Count).OrderBy(t => Math.Abs(t / Rows - depot / Rows) + Math.Abs(t % Rows - depot % Rows))) {
            // Trees are no obstacle here: the plot and the row its receiving lane takes are cleared.
            if (!world.Map.TryGetBuildingFootprint(tile, side, out var plot, out _) || Array.Exists(plot, t => L.StackAt(t) != null || L.SiteAt(t) != null) ||
                world.Map.FindLane(plot, t => L.StackAt(t) == null) is not { } lane) continue;
            int[] site = [.. plot, .. lane.Tiles];
            if (!Array.TrueForAll(site, L.OwnLand)) continue;
            if (Array.Exists(site, world.Forest.HasPhysicalObjects))
                Do(() => world.QueueBulldoze(site.Min(t => t / Rows) * Rows + site.Min(t => t % Rows), site.Max(t => t / Rows) * Rows + site.Max(t => t % Rows), BulldozeFilter.Trees));
            Do(() => world.QueuePlantInvestment(tile, kind));
            if (L.Mills.Count > count) { Say($"FOUND {kind} at {tile / Rows},{tile % Rows}"); return; }
            if (++tried == 8) break;   // no clearing of half the estate for one plot
        }
        noPlace.Add(kind);
        Say($"no place for {kind}: {L.Status}");
    }

    /// <summary>Building material while it is being built, then what it works with and the way out for what it makes.</summary>
    private void Supply(Sawmill mill)
    {
        foreach (var cargo in Enum.GetValues<IndustrySupply>()) {
            if (!mill.Accepts(cargo)) continue;
            int level = cargo is IndustrySupply.ConstructionMaterials or IndustrySupply.Export ? 0 : L.Inventory.Mills[mill.TileId].SupplyLevel(cargo);
            for (int i = 0; i < 4 && level + L.InTransit(mill.TileId, cargo) < 24; i++) {
                int before = L.InTransit(mill.TileId, cargo);
                Do(() => world.QueueIndustrySupply(mill.TileId, cargo));
                if (L.InTransit(mill.TileId, cargo) == before) break;
            }
        }
    }
}
