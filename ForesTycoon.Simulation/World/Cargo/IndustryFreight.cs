using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace ForesTycoon;

/// <summary>Where a contract lorry is in its round: with the load, on its way to fetch it, or empty again and leaving. Saves of older games only know the first.</summary>
internal enum FreightLeg { Haul, Collect, Leave }

/// <param name="Depot">The depot, source or buyer at the other end.</param>
/// <param name="Units">The whole order, also while the lorry is still empty; 0 in older saves.</param>
/// <param name="Paper">The product on board is paper, not sawn timber.</param>
internal sealed record IndustryFreight(int Mill, IndustrySupply Cargo, double Fee, double Sale, int Depot,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] FreightLeg Leg = FreightLeg.Haul,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Units = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Paper = false);

internal sealed partial class ForestryLogistics
{
    internal int InTransit(int mill, IndustrySupply cargo)
    {
        int total = 0;
        if (Vehicles != null)
            foreach (var truck in Vehicles.Vehicles)
                if (truck.Freight is { Leg: not FreightLeg.Leave } order && order.Mill == mill && order.Cargo == cargo)
                    total += order.Units > 0 ? order.Units : (int)truck.CargoAmount;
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
            int origin = sources == null ? Depots.Find(d => Mine(d.Estate) && terrain.FindRoadDocks(d.Footprint).Contains(dock)).TileId : LoadedAt(sources, dock).TileId;
            double fee = Gameplay.Evaluate("industry.freightCost", path.Value.Cost) * load / units;
            plans.Add(load, (path.Value.Path, origin, fee));
        }
        double purchase = export || sources != null ? 0 : Gameplay.Evaluate("industry.purchaseCost", units, (int)cargo);
        if (!CanAfford(purchase)) { Status = Economy.NoFunds; yield break; }
        for (int remaining = units; remaining > 0;) {
            int load = Math.Min(remaining, Vehicle.StandardCapacity);
            var plan = plans[load];
            // At a stand the lorry comes empty from a depot and loads there; without a way from one it is there already.
            bool stand = terrain.IsLaneTile(plan.Route[0]);
            var approach = new WorkResult<(int[] Path, float Cost)>();
            if (stand) foreach (int unit in terrain.FindNetworkPathWork(DepotDocks(allowed), [plan.Route[0]], approach, (a, b, _) => ContractEdgeCost(0, a, b, allowed))) yield return unit;
            bool collect = approach.Value.Path is { Length: > 1 };
            var carrier = new WorkResult<Vehicle>();
            foreach (int unit in Vehicles.SpawnFleetWork(collect ? approach.Value.Path : plan.Route, null, -1, true, carrier)) yield return unit;
            carrier.Value.Freight = new(mill.TileId, cargo, plan.Fee, sale * load / units, plan.Depot,
                collect ? FreightLeg.Collect : FreightLeg.Haul, load, export && mill.Kind == ForestIndustry.PaperMill);
            if (!collect) carrier.Value.Load(load);
            if (stand && !collect) carrier.Value.StandAt(VehicleTransportState.Loading);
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
            Act(MillAt(order.Mill)?.Estate ?? 0);
            if (truck.LocalCargo) {
                if (truck.TransferProgress < 1) continue;
                // The loaded one keeps its stand until the way to the next is its own.
                if (truck.TransportState == VehicleTransportState.Loading && terrain.IsLaneTile(truck.Route[^1]) &&
                    Vehicles.Vehicles.Any(other => other != truck && VehicleSystem.HeadsFor(other, truck.Route[^1], truck))) continue;
                if (truck.TransportState == VehicleTransportState.Loading) { truck.DriveOn(VehicleTransportState.Hauling); continue; }
                Deliver(truck, order);
                foreach (int unit in LeaveStandWork(truck, order)) yield return unit;
                continue;
            }
            if (truck.FreightNavigationVersion != terrain.NavigationVersion || truck.FreightRules != Gameplay) {
                foreach (int unit in RefreshFreightRouteWork(truck)) yield return unit;
                truck.FreightNavigationVersion = terrain.NavigationVersion;
                truck.FreightRules = Gameplay;
            }
            if (truck.RouteBlocked || !truck.TransitArrived) continue;
            if (order.Leg == FreightLeg.Collect) {
                order = order with { Leg = FreightLeg.Haul };
                var haul = new WorkResult<int[]>();
                foreach (int unit in FreightPathWork(order, truck.Route[^1], order.Units, haul)) yield return unit;
                // Tried again when the roads change.
                if (haul.Value.Length < 2) { truck.RouteBlocked = true; continue; }
                foreach (int unit in Vehicles.ReplaceRouteWork(truck, haul.Value, 0)) yield return unit;
                truck.Load(order.Units);
                truck.Freight = order;
                truck.StandAt(VehicleTransportState.Loading);
            }
            else if (truck.HeadsForStand) truck.StandAt(VehicleTransportState.Unloading);
            else {
                if (order.Leg == FreightLeg.Haul) Deliver(truck, order);
                Vehicles.Remove(truck);
            }
        }

        void Deliver(Vehicle truck, IndustryFreight order)
        {
            var mill = MillAt(order.Mill);
            int units = (int)truck.Unload();
            if (order.Cargo == IndustrySupply.Export) {
                mill.Shipped += units;
                Income += order.Sale;
            } else mill.Restock(order.Cargo, units);
            mill.Accounts = mill.Accounts with { Freight = mill.Accounts.Freight + order.Fee, Sales = mill.Accounts.Sales + order.Sale };
            RunningCosts += order.Fee;
            Status = $"A fuvar célba ért · {units} egység · fuvardíj {order.Fee:F1} eFt.";
        }
    }

    // The emptied lorry goes back to a depot, where it leaves the map; without a way there it is gone at once.
    private IEnumerable<int> LeaveStandWork(Vehicle truck, IndustryFreight order)
    {
        truck.Freight = order with { Leg = FreightLeg.Leave };
        var path = new WorkResult<int[]>();
        foreach (int unit in FreightPathWork(truck.Freight, truck.Route[^1], 0, path)) yield return unit;
        if (path.Value.Length < 2) { Vehicles.Remove(truck); yield break; }
        foreach (int unit in Vehicles.ReplaceRouteWork(truck, path.Value, 0)) yield return unit;
        truck.DriveOn(VehicleTransportState.Returning);
    }

    private bool FreightAllowed(int tile) => terrain.IsNetworkTile(tile) && Gameplay.Evaluate("industry.contractSurface", terrain.IsRoadTile(tile) ? 1 : 0, 0) >= .5;

    private HashSet<int> DepotDocks(Func<int, bool> allowed)
    {
        var docks = new HashSet<int>();
        foreach (var depot in Depots.Where(d => Mine(d.Estate))) foreach (int dock in terrain.FindRoadDocks(depot.Footprint)) if (allowed(dock)) docks.Add(dock);
        return docks;
    }

    private IEnumerable<int> FreightPathWork(IndustryFreight order, int from, int load, WorkResult<int[]> result)
    {
        bool export = order.Cargo == IndustrySupply.Export;
        HashSet<int> ends;
        if (order.Leg == FreightLeg.Leave || order.Leg == FreightLeg.Haul && export && Depots.Exists(d => d.TileId == order.Depot))
            ends = DepotDocks(FreightAllowed);
        else {
            // Out with the load: to the plant or its buyer. For it: to the plant or its source.
            ends = [.. terrain.FindNetworkDocks(MillAt(export == (order.Leg == FreightLeg.Haul) ? order.Depot : order.Mill).Footprint)];
            ends.RemoveWhere(dock => !FreightAllowed(dock));
        }
        var path = new WorkResult<(int[] Path, float Cost)>();
        foreach (int unit in terrain.FindNetworkPathWork([from], ends, path, (a, b, _) => ContractEdgeCost(load, a, b, FreightAllowed))) yield return unit;
        result.Value = path.Value.Path;
    }

    private IEnumerable<int> RefreshFreightRouteWork(Vehicle truck)
    {
        float Cost(int a, int b, float unused) => ContractEdgeCost((int)truck.CargoAmount, a, b, FreightAllowed);
        int last = truck.Route.Length - 1;
        double position = Math.Min(truck.RoutePosition, last);
        int index = (int)position, from = truck.Route[index];
        bool valid = FreightAllowed(from);
        for (int j = index + 1; valid && j <= last; j++) {
            valid = terrain.AreNetworkNeighbours(truck.Route[j-1], truck.Route[j]) && float.IsFinite(Cost(truck.Route[j-1], truck.Route[j], 1));
            yield return 1;
        }
        truck.RouteBlocked = !valid;
        if (valid) yield break;
        truck.Hold();
        if (!FreightAllowed(from)) yield break;
        double fraction = position - index;
        bool between = fraction > 1e-6;
        int start = between ? truck.Route[index + 1] : from;
        if (between && (!terrain.AreNetworkNeighbours(from, start) || !float.IsFinite(Cost(from, start, 1)))) yield break;
        var next = new WorkResult<int[]>();
        foreach (int unit in FreightPathWork(truck.Freight, start, (int)truck.CargoAmount, next)) yield return unit;
        if (next.Value.Length == 0) {
            if (truck.Freight.Leg == FreightLeg.Leave) Vehicles.Remove(truck);
            yield break;
        }
        int[] path = next.Value;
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
