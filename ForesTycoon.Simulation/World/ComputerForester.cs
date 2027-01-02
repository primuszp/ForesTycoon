using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>How a rival plays. None gets anything for nothing: they differ in how often they look round and in what they dare.</summary>
internal enum RivalLevel
{
    /// <summary>Looks round once a month, founds no plant, and buys land only when its own is felled.</summary>
    Beginner,
    /// <summary>At most one parcel of land a year.</summary>
    Skilled,
    /// <summary>Land whenever it can pay for it, on credit too, and the dearest wood first.</summary>
    Hard
}

/// <summary>
/// Runs an estate with the orders a player gives: it fells the best wood in reach and replants, has the wood carried, buys the machine
/// its work waits for, opens the development tree, buys land and founds plants. It reads every decision from the world, so it goes on after a load.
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

    internal RivalLevel Level = RivalLevel.Skilled;
    /// <summary>What it has just done, for a log or the news of the day.</summary>
    internal Action<string> Say = _ => { };
    // Tried in vain since it took over: it does not try the same again at every look.
    private readonly HashSet<HarvestSite> cutOff = new();
    private readonly HashSet<int> cut = new();
    private readonly HashSet<ForestMachine> mended = new();
    private readonly HashSet<TimberStack> lostPiles = new();
    private readonly HashSet<ForestIndustry> noPlace = new();
    private bool noParking, outOfWood, boughtLand;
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

    // Every look is work in slices: it pauses after each order until that is carried out, and now and then while it searches.
    private IEnumerator<int> look;

    /// <summary>A loaded or newly built world hands its state over to the one on the screen; the forester goes with it.</summary>
    internal void Serve(SimulationWorld owner) { world = owner; look = null; }

    /// <summary>What it has learnt, for a save. A look that is under way starts anew, here as after the load.</summary>
    internal RivalCheckpoint Capture()
    {
        look = null;
        return new(month, [.. cutOff.Where(L.Sites.Contains).Select(s => s.Tiles[0])], [.. cut.Order()], [.. mended.Where(L.Machines.Contains).Select(m => m.Id)],
            [.. lostPiles.Where(L.Stacks.Contains).Select(s => s.Id)], [.. noPlace], noParking, outOfWood, Level, boughtLand);
    }

    internal void Restore(RivalCheckpoint s)
    {
        CheckpointGuard.Require(s.CutOff != null && s.Cut != null && s.Mended != null && s.LostPiles != null && s.NoPlace != null, "rival's forester");
        (month, noParking, outOfWood, Level, boughtLand) = (s.Month, s.NoParking, s.OutOfWood, s.Level, s.BoughtLand);
        cutOff.UnionWith(L.Sites.Where(site => s.CutOff.Contains(site.Tiles[0]))); cut.UnionWith(s.Cut);
        mended.UnionWith(L.Machines.Where(m => s.Mended.Contains(m.Id))); lostPiles.UnionWith(L.Stacks.Where(p => s.LostPiles.Contains(p.Id)));
        noPlace.UnionWith(s.NoPlace);
    }

    /// <summary>After every step of the world, in a host that waits for the whole look.</summary>
    internal void Update()
    {
        do if (Continue()) world.ExecutePendingCommands(); while (look != null && !world.HasQueuedOrRunningCommands);
    }

    /// <summary>One slice of it after a step of the world; true when it has given an order, which has to be carried out before the next slice.</summary>
    internal bool Continue()
    {
        if (look == null && (world.SimulationTick % LookTicks != 0 || !Depots.Any()) || world.HasQueuedOrRunningCommands) return false;
        int before = L.Acting.Number;
        L.Act(estate);   // it reads its own money and its orders go out in its own name
        try {
            look ??= Look().GetEnumerator();
            if (!look.MoveNext()) look = null;
            return world.HasQueuedOrRunningCommands;
        } finally { L.Act(before); }
    }

    private IEnumerable<int> Look()
    {
        var date = new ForestWorkCalendar(world.Forest.ForestYear);
        if (Level > RivalLevel.Beginner || date.Month != month) foreach (int unit in SendCrews()) yield return unit;
        date = new ForestWorkCalendar(world.Forest.ForestYear);
        if (date.Month == month) yield break;
        int now = date.Month;
        if (now is 3 or 9) foreach (int unit in Replant()) yield return unit;
        if (now == 1) { lostPiles.Clear(); noPlace.Clear(); noParking = boughtLand = false; cutOff.RemoveWhere(s => s.Tiles.Sum(L.DesignatedTimber) >= WorthATrip); }   // a year later the ground or the purse may allow it
        foreach (int unit in KeepRoads()) yield return unit;
        foreach (int unit in ReopenTrail()) yield return unit;
        foreach (int unit in Invest()) yield return unit;
        foreach (var mill in Plants.ToArray()) {
            // A plant works as fast as its condition allows.
            if (mill.Works is { Operational: true, Condition: < .7 } && world.Balance > Reserve) { world.QueuePlantRenovation(mill.TileId); yield return 1; }
            foreach (int unit in Supply(mill)) yield return unit;
        }
        month = now;   // last: a month cut short by a save is looked at again
    }

    private IEnumerable<int> SendCrews()
    {
        int crews = Machines.Count(m => (m.Skidder || m.Kind == ForestMachineKind.Harvester) && (!m.Working || m.Skidder && L.WaitsForSeason(m)) && !m.HomeRequested && !m.Upkeep.Broken);
        // Felled wood nobody carries earns nothing: first it clears what lies there.
        if (crews > 0 && FellingSeason && !Sites.Any(Awaits) && Stacks.Where(Reached).Sum(s => s.Volume) < 4 * Trucks.Sum(t => t.Capacity)) foreach (int unit in MarkFelling()) yield return unit;
        foreach (var site in Sites.Where(Awaits).ToArray()) {
            if (crews <= 0) break;
            world.QueueDispatchCrew(site.Tiles[0]); yield return 1;
            if (!Sent(site)) {
                // Its trail has grown over, or the nearest one lies too far: a new one goes to its middle.
                int middle = site.Tiles[site.Tiles.Length / 2];
                if (NearestNetwork(middle) is { Away: <= CutReach } from) foreach (int unit in DrawTrail(from.Tile, middle)) yield return unit;
                world.QueueDispatchCrew(site.Tiles[0]); yield return 1;
                if (!Sent(site)) cutOff.Add(site);
            }
            if (!cutOff.Contains(site)) crews--;
            Say($"{(site.Thinning ? "thin" : "fell")} {site.Tiles.Sum(L.DesignatedTimber):0} m3: {L.Status}");
        }
        foreach (int unit in HelpCutOffSkidders()) yield return unit;
        foreach (int unit in FreeIdleTruck()) yield return unit;
        if (L.WoodLeftBehind) {
            world.QueueDispatchCrew(-1); yield return 1;
            // The fullest pile's trail has grown over: without a way out it would keep the forwarder from the others too.
            if (L.WoodLeftBehind && Stacks.Where(s => L.IsForestPile(s) && !Machines.Any(m => m.Source == s)).MaxBy(s => s.Volume) is { } pile &&
                NearestNetwork(pile.Tile, road: true) is { Away: <= CutReach } from) foreach (int unit in DrawTrail(from.Tile, pile.Tile)) yield return unit;
        }

        bool Sent(HarvestSite site) => !L.AwaitsCrew(site) || Machines.Any(m => m.Crew?.Next is { } next && Array.IndexOf(site.Tiles, next) >= 0);
        bool Awaits(HarvestSite site) => !cutOff.Contains(site) && L.CampOpen(site) && L.AwaitsCrew(site);
    }

    /// <summary>One whose trail has grown over under it gets a new one; when that does not help either, it comes home.</summary>
    private IEnumerable<int> HelpCutOffSkidders()
    {
        mended.RemoveWhere(m => !m.PathBlocked);
        foreach (var m in Machines.Where(m => m is { Skidder: true, PathBlocked: true, Crew.Stand: >= 0 }).ToArray()) {
            // Cut off where it stands, or from the place it works at.
            int stand = world.Map.IsNetworkTile(m.Tile) && !m.HomeRequested ? m.Crew.Stand : m.Tile;
            // Without money for it the trail comes later: the people out there wait for the machine.
            if (mended.Add(m) || !world.Map.IsNetworkTile(stand)) {
                foreach (int unit in DrawTrail(NearestNetwork(stand, road: true).Tile, stand)) yield return unit;
                if (world.TrailRefusal != null && world.CanAfford(0) && !m.HomeRequested) { world.QueueSendHome(m.Id, truck: false); yield return 1; }
            } else if (!m.HomeRequested) { world.QueueSendHome(m.Id, truck: false); yield return 1; }
            else continue;
            Say($"skidder {m.Id} cut off from {stand / Rows},{stand % Rows}: {(m.HomeRequested ? "home" : "new trail")}, {world.TrailRefusal}, {L.Status}");
        }
    }

    /// <summary>The trail turns once. When something stands in its way, the other turn may be free.</summary>
    private IEnumerable<int> DrawTrail(int from, int to)
    {
        world.QueueSkidTrailPath(from, to, false); yield return 1;
        if (world.TrailRefusal != null) { world.QueueSkidTrailPath(to, from, false); yield return 1; }
    }

    /// <summary>A truck that waits at an empty landing while wood lies at another is called home: from there the next order sends it on.</summary>
    private IEnumerable<int> FreeIdleTruck()
    {
        var left = Stacks.Where(s => s.Volume >= 12 && L.IsRoadLanding(s.Tile) && !Trucks.Any(t => t.Source == s)).ToList();
        if (left.Count == 0 || Trucks.Any(t => t.Phase == TruckPhase.Parked && !t.Upkeep.Broken && !t.Craneless)) yield break;
        if (Trucks.FirstOrDefault(t => t is { HomeRequested: false, Vehicle.CargoAmount: 0, Source: not null } && L.AvailableFor(t) < WorthATrip && (t.YieldingBay || t is { Phase: TruckPhase.Working, Vehicle.TransportState: VehicleTransportState.Waiting }) &&
            (!t.Craneless || left.Exists(s => s.Loader))) is { } idle) { world.QueueSendHome(idle.Id, truck: true); yield return 1; }
    }

    /// <summary>A worn road cuts off what lies beyond it: every road is under maintenance, and one that wore down before gets mended.</summary>
    private IEnumerable<int> KeepRoads()
    {
        for (int t = 0; t < world.Map.Tiles.Count; t++) {
            if (!world.Map.IsRoadTile(t) || !L.OpenLand(t)) continue;
            if (!world.IsMaintainedRoad(t)) { world.QueueRoadMaintenance(t, t, true); yield return 1; }
            if (world.Map.GetRoadCondition(t) < .5 && world.Balance > Reserve) { world.QueueRoadRepair(t, t); yield return 1; }
        }
    }

    private bool Reached(TimberStack stack) => L.IsRoadLanding(stack.Tile) || L.IsForestPile(stack);

    /// <summary>A trail grows over in a few years, and the pile beside it with it: the fullest one gets a new trail.</summary>
    private IEnumerable<int> ReopenTrail()
    {
        if (world.Balance <= 0 || Stacks.Where(s => s.Volume >= 6 && !Reached(s) && !lostPiles.Contains(s) && !Machines.Any(m => m.Source == s)).MaxBy(s => s.Volume) is not { } lost) yield break;
        var from = NearestNetwork(lost.Tile);
        if (from.Away <= 2 * CutReach) foreach (int unit in DrawTrail(from.Tile, lost.Tile)) yield return unit;
        if (!Reached(lost)) lostPiles.Add(lost);
        Say($"trail to {lost.Volume:0} m3 at {lost.Tile / Rows},{lost.Tile % Rows}: {L.Status}");
    }

    /// <summary>The fullest square for its distance from the network; a trail is drawn to its middle first.</summary>
    private IEnumerable<int> MarkFelling()
    {
        (double Score, int U, int V, int Road) best = default;
        for (int u = 2; u < Columns - CutSide - 2; u += 2) {
            yield return 1;
            for (int v = 2; v < Rows - CutSide - 2; v += 2) {
                double volume = 0, value = 0;
                foreach (int tile in Square(u, v)) {
                    if (!L.OwnLand(tile) || cut.Contains(tile) || L.SiteAt(tile) != null || world.Map.HasDynamicWater(world.Map.Tiles[tile])) { volume = 0; break; }
                    volume += world.Forest.AvailableTimber(tile);
                    if (Level == RivalLevel.Hard) value += world.WoodValue(tile);
                }
                if (volume < CutVolume) continue;
                var (road, away) = NearestNetwork((u + CutSide / 2) * Rows + v + CutSide / 2);
                double score = (Level == RivalLevel.Hard ? value : volume) / (6 + away);
                if (away <= CutReach && score > best.Score) best = (score, u, v, road);
            }
        }
        outOfWood = best.Score == 0;
        if (outOfWood) yield break;
        int middle = (best.U + CutSide / 2) * Rows + best.V + CutSide / 2;
        if (!world.Map.IsNetworkTile(middle)) foreach (int unit in DrawTrail(best.Road, middle)) yield return unit;
        world.QueueHarvestForestArea(best.U * Rows + best.V, (best.U + CutSide - 1) * Rows + best.V + CutSide - 1); yield return 1;
        cut.UnionWith(Square(best.U, best.V));
    }

    // The nearest tile of the network, or of its roads, for every tile of the map; drawn anew when something is built.
    private readonly (int Tile, int Away)[][] nearest = new (int, int)[2][];
    private (TerrainMap Map, ulong Version) nearestOf;

    private (int Tile, int Away) NearestNetwork(int tile, bool road = false)
    {
        var map = world.Map;
        if (nearestOf != (map, map.NavigationVersion)) { nearestOf = (map, map.NavigationVersion); nearest[0] = nearest[1] = null; }
        return (nearest[road ? 1 : 0] ??= Distances())[tile];

        (int Tile, int Away)[] Distances()
        {
            var field = new (int Tile, int Away)[map.Tiles.Count];
            for (int t = 0; t < field.Length; t++) field[t] = (road ? map.IsRoadTile(t) : map.IsNetworkTile(t)) ? (t, 0) : (-1, int.MaxValue);
            for (int t = 0; t < field.Length; t++) { if (t >= Rows) Take(t, t - Rows); if (t % Rows > 0) Take(t, t - 1); }
            for (int t = field.Length - 1; t >= 0; t--) { if (t + Rows < field.Length) Take(t, t + Rows); if (t % Rows < Rows - 1) Take(t, t + 1); }
            return field;
            void Take(int to, int from)
            {
                var (source, away) = field[from];
                if (source >= 0 && (away + 1, source).CompareTo((field[to].Away, field[to].Tile)) < 0) field[to] = (source, away + 1);
            }
        }
    }

    private IEnumerable<int> Square(int u, int v)
    {
        for (int du = 0; du < CutSide; du++) for (int dv = 0; dv < CutSide; dv++) yield return (u + du) * Rows + v + dv;
    }

    private IEnumerable<int> Replant()
    {
        int planted = 0;
        for (int tile = 0; tile < world.Map.Tiles.Count && planted < 40 && world.Balance > Reserve; tile++) {
            if (!world.Forest.IndividualTrees.TryGet(tile, out var patch) || patch.Count > 0 || patch.Stumps is not { Count: > 0 } || !L.OwnLand(tile) ||
                world.Map.IsNetworkTile(tile) || L.SiteAt(tile) != null || world.Forest.AvailableTimber(tile) > 0) continue;
            double before = world.Expenses;
            world.QueuePlantForest(tile, ForestSpecies.Spruce); yield return 1;
            if (world.Expenses > before) { planted++; cut.Remove(tile); }
        }
        if (planted > 0) Say($"planted {planted} tiles");
    }

    /// <summary>The most urgent first: what comes after it is paid only from what this one leaves over.</summary>
    private IEnumerable<int> Invest()
    {
        double free = world.Balance - Reserve;
        // With nothing left to fell, land comes before machines; otherwise it is bought from what they leave over.
        if (outOfWood) foreach (int unit in BuyLand()) yield return unit;
        if (WantedMachine() is { } type && Spend(L.PurchasePrice(type))) foreach (int unit in Buy(type)) yield return unit;
        // One building site at a time, and the next only when the last one works.
        if (Level > RivalLevel.Beginner && Plants.All(m => m.Works.Operational) && Founding.Where(k => !noPlace.Contains(k) && !Plants.Any(m => m.Kind == k)).Cast<ForestIndustry?>().FirstOrDefault() is { } plant &&
            world.Opened(DevelopmentTree.For(plant)) && Spend(L.PlantPrice(plant))) foreach (int unit in Found(plant)) yield return unit;
        foreach (var node in DevelopmentTree.Nodes.Where(n => world.StateOf(n) == DevelopmentState.Ready).OrderBy(n => n.Fee))
            if (Spend(node.Fee)) { world.QueueOpenDevelopment(node.Id); yield return 1; Say("OPEN " + node.Name); }
        if (!outOfWood) foreach (int unit in BuyLand()) yield return unit;

        IEnumerable<int> BuyLand()
        {
            if (L.Land is not { } land || Level == RivalLevel.Beginner && !outOfWood || Level == RivalLevel.Skilled && boughtLand) yield break;
            // Without wood nothing more is earned, and standing wood grows in value: half the credit line is there for land, the other half pays for getting the wood out.
            double purse = free + (outOfWood || Level == RivalLevel.Hard ? world.Tuning[Tune.CreditLimit] / 2 : 0);
            // Every parcel costs what its wood is worth: the best one within its means has the most of it nearest to a road or trail.
            (double Score, int Parcel, double Price) best = default;
            for (int p = 0; p < land.Owners.Length; p++) {
                if (land.Owners[p] != LandRegister.State || !land.Touches(p, estate)) continue;
                yield return 1;
                double price = world.LandPrice(p), away = land.Tiles(p).Min(t => NearestNetwork(t).Away);
                if (price > 800 && price <= purse && away <= CutReach && price / (6 + away) > best.Score) best = (price / (6 + away), p, price);
            }
            if (best.Score == 0) yield break;
            free -= best.Price; outOfWood = false; boughtLand = true;
            world.QueueBuyLand(best.Parcel); yield return 1; Say($"LAND {best.Parcel}: {L.Status}");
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

    private IEnumerable<int> Buy(FleetVehicleType type)
    {
        if (Depots.FirstOrDefault(d => d.Hall == null && L.FreeYard(d) != null) is { } depot) { world.QueuePurchase(depot.TileId, type); yield return 1; Say($"BUY {type}: {L.Status}"); }
        else if (!noParking && world.Opened(DevelopmentTree.Yard)) foreach (int unit in Park(Depots.First())) yield return unit;
    }

    private IEnumerable<int> Park(Depot depot)
    {
        int lots = L.Lots(depot);
        foreach (int tile in Enumerable.Range(0, world.Map.Tiles.Count).Where(t => L.OwnLand(t) && Math.Abs(t / Rows - depot.TileId / Rows) <= 4 && Math.Abs(t % Rows - depot.TileId % Rows) <= 4)) {
            world.QueuePlaceParking(tile); yield return 1;
            if (L.Lots(depot) == lots && L.Status.Contains("buldózer")) {
                world.QueueBulldoze(tile, tile + Rows + 1, BulldozeFilter.Trees); yield return 1;
                world.QueuePlaceParking(tile); yield return 1;
            }
            if (L.Lots(depot) > lots) { Say($"PARKING at {tile / Rows},{tile % Rows}"); yield break; }
        }
        noParking = true;
        Say("no place for parking: " + L.Status);
    }

    private IEnumerable<int> Found(ForestIndustry kind)
    {
        int side = kind.PlotSide(), depot = Depots.First().TileId, count = L.Mills.Count, tried = 0, looked = 0;
        foreach (int tile in Enumerable.Range(0, world.Map.Tiles.Count).OrderBy(t => Math.Abs(t / Rows - depot / Rows) + Math.Abs(t % Rows - depot % Rows))) {
            if (++looked % 128 == 0) yield return 1;
            // Trees are no obstacle here: the plot and the row its receiving lane takes are cleared.
            if (!world.Map.TryGetBuildingFootprint(tile, side, out var plot, out _) || Array.Exists(plot, t => L.StackAt(t) != null || L.SiteAt(t) != null) ||
                world.Map.FindLane(plot, t => L.StackAt(t) == null) is not { } lane) continue;
            int[] site = [.. plot, .. lane.Tiles];
            if (!Array.TrueForAll(site, L.OwnLand)) continue;
            if (Array.Exists(site, world.Forest.HasPhysicalObjects))
                { world.QueueBulldoze(site.Min(t => t / Rows) * Rows + site.Min(t => t % Rows), site.Max(t => t / Rows) * Rows + site.Max(t => t % Rows), BulldozeFilter.Trees); yield return 1; }
            world.QueuePlantInvestment(tile, kind); yield return 1;
            if (L.Mills.Count > count) { Say($"FOUND {kind} at {tile / Rows},{tile % Rows}"); yield break; }
            if (++tried == 8) break;   // no clearing of half the estate for one plot
        }
        noPlace.Add(kind);
        Say($"no place for {kind}: {L.Status}");
    }

    /// <summary>Building material while it is being built, then what it works with and the way out for what it makes.</summary>
    private IEnumerable<int> Supply(Sawmill mill)
    {
        foreach (var cargo in Enum.GetValues<IndustrySupply>()) {
            if (!mill.Accepts(cargo)) continue;
            int level = cargo is IndustrySupply.ConstructionMaterials or IndustrySupply.Export ? 0 : L.Inventory.Mills[mill.TileId].SupplyLevel(cargo);
            for (int i = 0; i < 4 && level + L.InTransit(mill.TileId, cargo) < 24; i++) {
                int before = L.InTransit(mill.TileId, cargo);
                world.QueueIndustrySupply(mill.TileId, cargo); yield return 1;
                if (L.InTransit(mill.TileId, cargo) == before) break;
            }
        }
    }
}
