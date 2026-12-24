using System;
using System.Collections.Generic;

namespace ForesTycoon;

internal sealed record IndustryFreight(int Mill, IndustrySupply Cargo, double Fee, double Sale, int Depot);

internal sealed partial class ForestryLogistics
{
    internal int InTransit(int mill, IndustrySupply cargo)
    {
        int total = 0;
        if (Vehicles != null)
            foreach (var truck in Vehicles.Vehicles)
                if (truck.Freight is { } order && order.Mill == mill && order.Cargo == cargo)
                    total += (int)truck.CargoAmount;
        foreach (var train in Railways)
            // Supplies the plant had no room for ride back without counting.
            if (train.To == mill && train.Supply == cargo && train.Returning == (cargo == IndustrySupply.Export)) total += (int)train.Cargo;
        return total;
    }

    private float ContractEdgeCost(int load, int from, int to, Func<int, bool> allowed) => allowed(to)
        ? RouteCost("truck", -1, load, Vehicle.StandardCapacity, from, to, 1) : float.PositiveInfinity;

    private IEnumerable<int> DispatchIndustrialFreightWork(Sawmill mill, IndustrySupply cargo, int units, HashSet<int> starts,
        HashSet<int> ends, Func<int, bool> allowed, WorkResult<double> expense, List<Sawmill> sources = null)
    {
        if (Vehicles == null) { Status = "A járműrendszer nem elérhető."; yield break; }
        bool export = cargo == IndustrySupply.Export;
        double sale = export ? Payout(mill, units) * (sources != null ? BuyerPremium : 1) : 0;
        var plans = new Dictionary<int, (int[] Route, int Depot, double Fee)>();
        // Validate both payload sizes before committing any part of a split order.
        for (int remaining = units; remaining > 0;) {
            int load = Math.Min(remaining, Vehicle.StandardCapacity);
            remaining -= load;
            if (plans.ContainsKey(load)) continue;
            var path = new WorkResult<(int[] Path, float Cost)>();
            foreach (int unit in terrain.FindNetworkPathWork(starts, ends, path, (a, b, _) => ContractEdgeCost(load, a, b, allowed))) yield return unit;
            if (path.Value.Path.Length == 0) { Status = "A szállítmányhoz nincs engedélyezett útvonal."; yield break; }
            int dock = export ? path.Value.Path[^1] : path.Value.Path[0];
            // A load from a source or for a buyer names that plant where one through the yard names the depot.
            int origin = sources == null ? Depots.Find(d => terrain.FindRoadDocks(d.Footprint).Contains(dock)).TileId : LoadedAt(sources, dock).TileId;
            double fee = Gameplay.Evaluate("industry.freightCost", path.Value.Cost) * load / units;
            plans.Add(load, (path.Value.Path, origin, fee));
        }
        double purchase = export || sources != null ? 0 : Gameplay.Evaluate("industry.purchaseCost", units, (int)cargo);
        if (!CanAfford(purchase)) { Status = Economy.NoFunds; yield break; }
        for (int remaining = units; remaining > 0;) {
            int load = Math.Min(remaining, Vehicle.StandardCapacity);
            var plan = plans[load];
            var carrier = new WorkResult<Vehicle>();
            foreach (int unit in Vehicles.SpawnFleetWork(plan.Route, null, -1, true, carrier)) yield return unit;
            carrier.Value.Load(load);
            carrier.Value.Freight = new(mill.TileId, cargo, plan.Fee, sale * load / units, plan.Depot);
            if (sources != null) MillAt(plan.Depot).Shipped += load;
            remaining -= load;
        }
        if (!export) {
            expense.Value = purchase;
            mill.Accounts = mill.Accounts with { Purchases = mill.Accounts.Purchases + expense.Value };
        }
        Status = $"A fuvar elindult · {units} egység.";
    }

    private IEnumerable<int> UpdateIndustryFreightWork()
    {
        for (int i = Vehicles.Count - 1; i >= 0; i--) {
            var truck = Vehicles.Vehicles[i];
            if (truck.Freight is not { } order) continue;
            yield return 1;
            if (truck.FreightNavigationVersion != terrain.NavigationVersion || truck.FreightRules != Gameplay) {
                foreach (int unit in RefreshFreightRouteWork(truck)) yield return unit;
                truck.FreightNavigationVersion = terrain.NavigationVersion;
                truck.FreightRules = Gameplay;
            }
            if (truck.RouteBlocked || !truck.TransitArrived) continue;
            var mill = MillAt(order.Mill);
            int units = (int)truck.Unload();
            if (order.Cargo == IndustrySupply.Export) {
                mill.Shipped += units;
                Income += order.Sale;
            } else mill.Restock(order.Cargo, units);
            mill.Accounts = mill.Accounts with { Freight = mill.Accounts.Freight + order.Fee, Sales = mill.Accounts.Sales + order.Sale };
            RunningCosts += order.Fee;
            Vehicles.Remove(truck);
            Status = $"A fuvar célba ért · {units} egység · fuvardíj {order.Fee:F1} eFt.";
        }
    }

    private IEnumerable<int> RefreshFreightRouteWork(Vehicle truck)
    {
        bool roads = Gameplay.Evaluate("industry.contractSurface", 1, 0) >= .5;
        bool trails = Gameplay.Evaluate("industry.contractSurface", 0, 0) >= .5;
        bool Allowed(int tile) => terrain.IsNetworkTile(tile) && (terrain.IsRoadTile(tile) ? roads : trails);
        float Cost(int a, int b, float unused) => ContractEdgeCost((int)truck.CargoAmount, a, b, Allowed);
        int last = truck.Route.Length - 1;
        double position = Math.Min(truck.RoutePosition, last);
        int index = (int)position, from = truck.Route[index];
        bool valid = Allowed(from);
        for (int j = index + 1; valid && j <= last; j++) {
            valid = terrain.AreNetworkNeighbours(truck.Route[j-1], truck.Route[j]) && float.IsFinite(Cost(truck.Route[j-1], truck.Route[j], 1));
            yield return 1;
        }
        truck.RouteBlocked = !valid;
        if (valid) yield break;
        truck.Hold();
        if (!Allowed(from)) yield break;
        double fraction = position - index;
        bool between = fraction > 1e-6;
        int start = between ? truck.Route[index + 1] : from;
        if (between && (!terrain.AreNetworkNeighbours(from, start) || !float.IsFinite(Cost(from, start, 1)))) yield break;
        var next = new WorkResult<(int[] Path, float Cost)>();
        var destinations = truck.Freight.Cargo == IndustrySupply.Export
            ? Depots.Find(d => d.TileId == truck.Freight.Depot) is { } yard ? terrain.FindRoadDocks(yard.Footprint) : terrain.FindNetworkDocks(MillAt(truck.Freight.Depot).Footprint)
            : terrain.FindNetworkDocks(MillAt(truck.Freight.Mill).Footprint);
        var ends = new HashSet<int>();
        foreach (int dock in destinations) if (Allowed(dock)) ends.Add(dock);
        foreach (int unit in terrain.FindNetworkPathWork(new HashSet<int> { start }, ends, next, Cost)) yield return unit;
        if (next.Value.Path.Length == 0) yield break;
        int[] path = next.Value.Path;
        if (between) {
            var joined = new int[path.Length + 1];
            joined[0] = from;
            path.CopyTo(joined, 1);
            path = joined;
        }
        foreach (int unit in Vehicles.ReplaceRouteWork(truck, path, fraction)) yield return unit;
        truck.TransitArrived = path.Length == 1;
    }
}
