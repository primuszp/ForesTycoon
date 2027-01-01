using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>
/// Runs an estate with the orders a player gives: it fells the best wood in reach and replants, has the wood carried, buys the machine
/// its work waits for, opens the development tree and founds plants. It reads every decision from the world, so it goes on after a load.
/// shortcut: it runs the world's only estate; before it can compete with the player, machines, money and land need an owner.
/// </summary>
internal sealed class ComputerForester(SimulationWorld world)
{
    private const int LookTicks = 60;            // eight seconds of play between two looks
    private const double Reserve = 800;          // kept for wages, fuel and repairs
    private const int CutSide = 5, CutReach = 16; // a trail to the middle of such a square serves every corner of it
    private const double CutVolume = 12;
    private static readonly ForestIndustry[] Plants = [ForestIndustry.Sawmill, ForestIndustry.TimberMerchant, ForestIndustry.CoalMine, ForestIndustry.PowerPlant, ForestIndustry.PaperMill,
        ForestIndustry.KaolinPit, ForestIndustry.ChemicalWorks, ForestIndustry.PrintWorks];

    /// <summary>What it has just done, for a log or the news of the day.</summary>
    internal Action<string> Say = _ => { };
    // Tried in vain since it took over: it does not try the same again at every look.
    private readonly HashSet<HarvestSite> cutOff = new();
    private readonly HashSet<int> cut = new();
    private int month = -1;

    private ForestryLogistics L => world.Logistics;
    private int Rows => world.Map.Settings.TileRows;
    private int Columns => world.Map.Settings.TileColumns;
    private bool FellingSeason => new ForestWorkCalendar(world.Forest.ForestYear).Allows(world.Forest.Gameplay, "forest.fellSeason");
    private void Do(Action order) { order(); world.ExecutePendingCommands(); }

    /// <summary>After every step of the world.</summary>
    internal void Update()
    {
        if (world.SimulationTick % LookTicks != 0 || L.Depots.Count == 0) return;
        SendCrews();
        var date = new ForestWorkCalendar(world.Forest.ForestYear);
        if (date.Month == month) return;
        month = date.Month;
        if (month is 3 or 9) Replant();
        Invest();
        foreach (var mill in L.Mills.Where(m => m.Works != null).ToArray()) Supply(mill);
    }

    private void SendCrews()
    {
        int crews = L.Machines.Count(m => (m.Skidder || m.Kind == ForestMachineKind.Harvester) && (!m.Working || m.Skidder && L.WaitsForSeason(m)) && !m.HomeRequested && !m.Upkeep.Broken);
        if (crews > 0 && FellingSeason && !L.Sites.Any(Awaits)) MarkFelling();
        foreach (var site in L.Sites.Where(Awaits).ToArray()) {
            if (crews <= 0) break;
            Do(() => world.QueueDispatchCrew(site.Tiles[0]));
            Say($"{(site.Thinning ? "thin" : "fell")} {site.Tiles.Sum(L.DesignatedTimber):0} m3: {L.Status}");
            if (L.AwaitsCrew(site) && !L.Machines.Exists(m => m.Crew?.Next is { } next && Array.IndexOf(site.Tiles, next) >= 0)) cutOff.Add(site); else crews--;
        }
        if (L.LandingAwaitsTruck || L.PileAwaitsForwarder) Do(() => world.QueueDispatchCrew(-1));

        bool Awaits(HarvestSite site) => !cutOff.Contains(site) && L.CampOpen(site) && L.AwaitsCrew(site);
    }

    /// <summary>The fullest square for its distance from the network; a trail is drawn to its middle first.</summary>
    private void MarkFelling()
    {
        var network = Enumerable.Range(0, world.Map.Tiles.Count).Where(world.Map.IsNetworkTile).ToArray();
        (double Score, int U, int V, int Road) best = default;
        for (int u = 2; u < Columns - CutSide - 2; u += 2)
            for (int v = 2; v < Rows - CutSide - 2; v += 2) {
                double volume = 0;
                foreach (int tile in Square(u, v)) {
                    if (cut.Contains(tile) || L.SiteAt(tile) != null || world.Map.HasDynamicWater(world.Map.Tiles[tile])) { volume = 0; break; }
                    volume += world.Forest.AvailableTimber(tile);
                }
                if (volume < CutVolume) continue;
                int road = -1, away = int.MaxValue;
                foreach (int r in network) { int d = Math.Abs(r / Rows - u - CutSide / 2) + Math.Abs(r % Rows - v - CutSide / 2); if (d < away) { away = d; road = r; } }
                double score = volume / (6 + away);
                if (away <= CutReach && score > best.Score) best = (score, u, v, road);
            }
        if (best.Score == 0) return;
        int middle = (best.U + CutSide / 2) * Rows + best.V + CutSide / 2;
        if (!world.Map.IsNetworkTile(middle)) Do(() => world.QueueSkidTrailPath(best.Road, middle, false));
        Do(() => world.QueueHarvestForestArea(best.U * Rows + best.V, (best.U + CutSide - 1) * Rows + best.V + CutSide - 1));
        cut.UnionWith(Square(best.U, best.V));
    }

    private IEnumerable<int> Square(int u, int v)
    {
        for (int du = 0; du < CutSide; du++) for (int dv = 0; dv < CutSide; dv++) yield return (u + du) * Rows + v + dv;
    }

    private void Replant()
    {
        int planted = 0;
        for (int tile = 0; tile < world.Map.Tiles.Count && planted < 40 && world.Balance > Reserve; tile++) {
            if (!world.Forest.IndividualTrees.TryGet(tile, out var patch) || patch.Count > 0 || patch.Stumps is not { Count: > 0 } ||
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
        if (WantedMachine() is { } type && Spend(L.PurchasePrice(type))) Buy(type);
        // One building site at a time, and the next only when the last one works.
        if (L.Mills.TrueForAll(m => m.Works?.Operational != false) && Plants.Where(k => !L.Mills.Exists(m => m.Kind == k)).Cast<ForestIndustry?>().FirstOrDefault() is { } plant &&
            world.Opened(DevelopmentTree.For(plant)) && Spend(L.PlantPrice(plant))) Found(plant);
        foreach (var node in DevelopmentTree.Nodes.Where(n => world.StateOf(n) == DevelopmentState.Ready).OrderBy(n => n.Fee))
            if (Spend(node.Fee)) { Do(() => world.QueueOpenDevelopment(node.Id)); Say("OPEN " + node.Name); }

        bool Spend(double price) { free -= price; return free >= 0; }
    }

    /// <summary>The machine the estate's work waits for, or null while the chain runs evenly.</summary>
    internal FleetVehicleType? WantedMachine()
    {
        var fellers = L.Machines.Where(m => m.Skidder || m.Kind == ForestMachineKind.Harvester).ToArray();
        var forwarders = L.Machines.Where(m => m.Kind == ForestMachineKind.Forwarder && !m.Skidder).ToArray();
        float Waiting(bool road) => L.Stacks.Where(s => L.IsRoadLanding(s.Tile) == road).Sum(s => s.Volume);
        // With a crane of its own a truck serves any landing.
        var truck = world.Opened(DevelopmentTree.CraneTruck) ? FleetVehicleType.Truck : world.Opened(DevelopmentTree.CraneRear) ? FleetVehicleType.CraneRear : FleetVehicleType.OldTruck;
        if (fellers.Length == 0) return FleetVehicleType.Skidder;
        if (truck != FleetVehicleType.OldTruck && L.Trucks.TrueForAll(t => t.Craneless)) return truck;
        if (world.Opened(DevelopmentTree.Forwarder) && Waiting(road: false) > 20 * (1 + forwarders.Length) && forwarders.All(m => m.Working) && forwarders.Length < 3) return FleetVehicleType.Forwarder;
        // A round and a half for every truck may wait; more than that and they fall behind.
        if (Waiting(road: true) > 1.5 * L.Trucks.Sum(t => t.Capacity) && L.Trucks.TrueForAll(t => t.Phase != TruckPhase.Parked || t.Upkeep.Broken) && L.Trucks.Count < 6) return truck;
        if (fellers.Length < 5 && fellers.All(m => m.Working) && Waiting(road: true) < L.Trucks.Sum(t => t.Capacity))
            return world.Opened(DevelopmentTree.Processor) && !Array.Exists(fellers, m => !m.Skidder) ? FleetVehicleType.Processor : FleetVehicleType.Skidder;
        return null;
    }

    private void Buy(FleetVehicleType type)
    {
        if (L.Depots.Find(d => d.Hall == null && L.FreeYard(d) != null) is { } depot) { Do(() => world.QueuePurchase(depot.TileId, type)); Say($"BUY {type}: {L.Status}"); }
        else if (world.Opened(DevelopmentTree.Yard)) Park(L.Depots[0]);
    }

    private void Park(Depot depot)
    {
        int lots = L.Lots(depot);
        foreach (int tile in Enumerable.Range(0, world.Map.Tiles.Count).Where(t => Math.Abs(t / Rows - depot.TileId / Rows) <= 4 && Math.Abs(t % Rows - depot.TileId % Rows) <= 4)) {
            Do(() => world.QueuePlaceParking(tile));
            if (L.Lots(depot) == lots && L.Status.Contains("buldózer")) {
                Do(() => world.QueueBulldoze(tile, tile + Rows + 1, BulldozeFilter.Trees));
                Do(() => world.QueuePlaceParking(tile));
            }
            if (L.Lots(depot) > lots) { Say($"PARKING at {tile / Rows},{tile % Rows}"); return; }
        }
        Say("no place for parking: " + L.Status);
    }

    private void Found(ForestIndustry kind)
    {
        int side = kind.PlotSide(), depot = L.Depots[0].TileId, count = L.Mills.Count;
        foreach (int tile in Enumerable.Range(0, world.Map.Tiles.Count).OrderBy(t => Math.Abs(t / Rows - depot / Rows) + Math.Abs(t % Rows - depot % Rows))) {
            if (world.PlantLane(tile, side, 0) == 0) continue;
            Do(() => world.QueuePlantInvestment(tile, kind));
            if (L.Mills.Count > count) { Say($"FOUND {kind} at {tile / Rows},{tile % Rows}"); return; }
        }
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
