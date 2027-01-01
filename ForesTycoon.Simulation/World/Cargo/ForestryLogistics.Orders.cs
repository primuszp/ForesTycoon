using System;
using System.Collections.Generic;

namespace ForesTycoon
{
    /// <summary>
    /// Checks and route previews for giving orders on the map. Each check returns null when the pick is valid, or the
    /// reason in plain words, so the order tool can mark the tile green or red and say why.
    /// </summary>
    internal sealed partial class ForestryLogistics
    {
        /// <summary>Path a machine would drive from <paramref name="from"/> to <paramref name="to"/>, or null.</summary>
        internal int[] PreviewMachinePath(int from, int to, ForestMachine machine = null) => machine?.Kind == ForestMachineKind.Forwarder
            ? ForwarderPath(machine, from, to) : FindPath(null, from, t => t == to, to, agent: machine);

        /// <summary>Network route a truck would shuttle between a source stack and a destination, or null.</summary>
        internal int[] PreviewTruckRoute(int source, int destination, FleetTruck truck = null) => TruckRoute(truck, source, destination);
        internal IEnumerable<int> PreviewTruckRouteWork(int source, int destination, FleetTruck truck, WorkResult<int[]> result)
            => TruckRouteWork(truck, source, destination, result);
        internal IEnumerable<int> PreviewMachinePathWork(int from, int to, ForestMachine machine, WorkResult<int[]> result)
            => machine?.Kind == ForestMachineKind.Forwarder ? ForwarderPathWork(machine, from, to, result)
                : FindPathWork(null, from, t => t == to, result, to, agent: machine);

        private const string ProcessorAccessHint = "A processzor nem jut el a saranghoz. Ellenőrizd a telephely útját és a saranghoz vezető közelítőnyomot. A felhagyott nyomot újra ki lehet jelölni.";

        internal ulong OrderSiteVersion { get; private set; }
        internal void InvalidateOrderPreviews() => OrderSiteVersion++;

        private string MachineOrderRejection(ForestMachine machine, TimberStack source, bool mill = false, bool hasTimber = false)
        {
            if (machine?.Upkeep.ServiceBooked == true) return "A gép műhelyszervizre van előjegyezve.";
            string kind = machine?.Kind == ForestMachineKind.Harvester ? "processor" : "forwarder";
            var inputs = new LogisticsInputs(MachineKind: kind == "processor" ? 0 : 1,
                MachineCargo: (machine?.Cargo ?? 0) + (machine?.LogTransferVolume ?? 0),
                MachineCapacity: machine?.Capacity ?? Tuning[Tune.ForwarderCapacity], MachineWear: machine?.Upkeep.Wear ?? 0,
                MachineHomeRequested: machine?.HomeRequested == true ? 1 : 0, SourceStock: source?.Volume ?? 0,
                OrderHasTimber: hasTimber ? 1 : 0, OrderDestinationIsMill: mill ? 1 : 0);
            return OrderRejection(kind, machine?.Id ?? 0, inputs);
        }
        internal const string NeedsLoader = "Ennek a szerelvénynek nincs daruja: építs rakodógépet a rakodóra, vagy küldj darus kocsit.";
        private string TruckOrderRejection(FleetTruck truck, TimberStack source, bool mill) => truck?.Upkeep.ServiceBooked == true ? "A jármű műhelyszervizre van előjegyezve." : OrderRejection("truck", truck?.Id ?? 0,
            new(MachineKind: 2, MachineCargo: truck?.Vehicle?.CargoAmount ?? 0, MachineCapacity: truck?.Vehicle?.CargoCapacity ?? 25,
                MachineWear: truck?.Upkeep.Wear ?? 0, MachineHomeRequested: truck?.HomeRequested == true ? 1 : 0,
                SourceStock: source?.Volume ?? 0, OrderDestinationIsMill: mill ? 1 : 0));
        private string OrderRejection(string kind, int id, in LogisticsInputs inputs) =>
            rules.Evaluate(Behaviors, "orders.allow", kind, (ulong)id, inputs) >= .5 ? null
                : "A munkára küldést a szabály nem engedélyezi. A meglévő megbízás és rakomány megmarad.";

        internal string CheckProcessorStack(ForestMachine machine, int tile)
        {
            var result = new WorkResult<string>(); SimulationWork.Complete(CheckProcessorStackWork(machine, tile, result)); return result.Value;
        }
        internal IEnumerable<int> CheckProcessorStackWork(ForestMachine machine, int tile, WorkResult<string> result)
        {
            var check = new WorkResult<(string Problem, bool HasTimber)>();
            foreach (int unit in CheckProcessorOrderWork(machine, StackAt(tile), tile, check)) yield return unit;
            result.Value = check.Value.Problem;
        }

        internal string CheckSource(int tile, bool truck, int vehicleTile, ForestMachine machine = null, FleetTruck unit = null)
        {
            var result = new WorkResult<string>(); SimulationWork.Complete(CheckSourceWork(tile, truck, vehicleTile, machine, result, unit)); return result.Value;
        }
        internal IEnumerable<int> CheckSourceWork(int tile, bool truck, int vehicleTile, ForestMachine machine, WorkResult<string> result, FleetTruck unit = null)
        {
            if (!truck && machine?.Kind == ForestMachineKind.Harvester) {
                if (DesignatedTimber(tile) <= 0) { result.Value = "Válassz kitermelésre kijelölt, még fás területet."; yield break; }
                var path = new WorkResult<int[]>();
                foreach (int step in FindPathWork(null, OrderOrigin(machine), t => t == tile, path, agent: machine)) yield return step;
                if (path.Value == null) result.Value = "A processzor nem jut el erre a vágásterületre.";
                yield break;
            }
            var stack = StackAt(tile);
            if (stack == null) { result.Value = "A forrás egy sarang legyen."; yield break; }
            if (truck && !terrain.HasNetworkDock(tile)) { result.Value = "A teherautó csak úthoz vagy nyomhoz közeli sarangnál rakodhat."; yield break; }
            if (truck && unit is { Craneless: true } && !stack.Loader) { result.Value = NeedsLoader; yield break; }
            if (truck && vehicleTile >= 0) {
                if (unit != null && unit.Phase != TruckPhase.Parked) { result.Value = "A rönkszállító épp úton van: előbb hívd haza."; yield break; }
                var starts = terrain.IsNetworkTile(vehicleTile) ? new System.Collections.Generic.List<int> { vehicleTile } : DestinationDocks(vehicleTile);
                var ends = DestinationDocks(tile); bool reachable = false;
                foreach (int start in starts) {
                    var approach = new WorkResult<(int[] Path, float Cost)>();
                    foreach (int step in BestTruckPathWork(unit, start, ends, approach)) yield return step;
                    if (approach.Value.Path.Length > 0) { reachable = true; break; }
                }
                if (!reachable) result.Value = "A telephelyről nem vezet engedélyezett út vagy nyom ehhez a saranghoz.";
            }
            if (!truck) {
                var path = new WorkResult<int[]>();
                foreach (int step in ForwarderPathWork(machine, vehicleTile, tile, path)) yield return step;
                if (path.Value == null) result.Value = "A forwarder nem jut el ehhez a saranghoz.";
            }
        }

        private IEnumerable<int> PreviewTruckOrderWork(FleetTruck truck, int source, int destination, TimberHaulPreview plan, bool allowExisting = false)
        {
            var stack = StackAt(source);
            var mill = MillAt(destination);
            bool same = allowExisting && stack != null && TruckOnHaul(truck, stack.Id, destination);
            if (destination == source) plan.Problem = "A cél nem lehet maga a forrás.";
            else if (mill is { AcceptsWood: false }) plan.Problem = WoodRejected;
            else if (mill == null && StackAt(destination) == null && !CanPlaceStack(destination)) plan.Problem = "Ide nem rakható le a fa.";
            else if (truck != null && truck.Phase != TruckPhase.Parked && !same) plan.Problem = "A rönkszállító más fuvaron van. Előbb hívd haza.";
            else if (truck is { Craneless: true } && (stack?.Loader == false || mill == null && StackAt(destination)?.Loader != true))
                plan.Problem = NeedsLoader;
            if (plan.Problem != null) yield break;
            var journey = new WorkResult<TruckJourney>();
            int dock = same && truck.Vehicle != null ? truck.Phase == TruckPhase.Working ? truck.Vehicle.Route[0] : truck.Vehicle.Route[^1] : -1;
            foreach (int unit in TruckJourneyWork(truck, source, destination, journey, dock)) yield return unit;
            plan.Delivery = journey.Value.Route;
            plan.TruckApproach = journey.Value.Approach;
            plan.PlannedLoad = journey.Value.Load;
            plan.Available = stack?.Available(DestinationGrade(destination)) ?? 0;
            plan.Problem = plan.Delivery == null ? "Nincs összefüggő, engedélyezett fuvarút a saranghoz és a célhoz."
                : TruckOrderRejection(truck, stack, mill != null);
            if (plan.Delivery == null || !CargoRouting) yield break;
            float full = LoadLimit(truck, source, destination, 0);
            if (plan.PlannedLoad >= full) yield break;
            for (int i = 1; i < plan.Delivery.Length; i++) {
                if (!float.IsFinite(RouteCost("truck", truck?.Id ?? -1, full, truck?.Capacity ?? Vehicle.StandardCapacity, plan.Delivery[i - 1], plan.Delivery[i], 1))) {
                    plan.LimitTile = plan.Delivery[i]; break;
                }
                yield return 1;
            }
        }

        internal string CheckDestination(int source, int tile, bool truck, ForestMachine machine = null, FleetTruck unit = null)
        {
            var result = new WorkResult<string>(); SimulationWork.Complete(CheckDestinationWork(source, tile, truck, machine, unit, result)); return result.Value;
        }
        internal IEnumerable<int> CheckDestinationWork(int source, int tile, bool truck, ForestMachine machine, FleetTruck unit, WorkResult<string> result)
        {
            if (!truck && machine?.Kind == ForestMachineKind.Harvester) {
                var check = new WorkResult<(string Problem, bool HasTimber)>();
                foreach (int work in CheckProcessorOrderWork(machine, StackAt(tile), tile, check, source)) yield return work;
                result.Value = check.Value.Problem;
                yield break;
            }
            if (truck) {
                var plan = new TimberHaulPreview();
                foreach (int work in PreviewTruckOrderWork(unit, source, tile, plan)) yield return work;
                result.Value = plan.Problem;
                yield break;
            }
            if (tile == source) { result.Value = "A cél nem lehet maga a forrás."; yield break; }
            var industry = MillAt(tile);
            if (industry is { AcceptsWood: false }) { result.Value = WoodRejected; yield break; }
            bool mill = industry != null;
            if (!mill && StackAt(tile) == null && !CanPlaceStack(tile)) { result.Value = "Ide nem rakható le fa: sarang csak nyom vagy út mellé, szabad talajra kerülhet."; yield break; }
            var path = new WorkResult<int[]>();
            var destinationWork = machine?.Kind == ForestMachineKind.Forwarder
                ? ForwarderOrderPathWork(machine, source, tile, path) : ForwarderPathWork(machine, source, tile, path);
            foreach (int work in destinationWork) yield return work;
            result.Value = path.Value == null ? "A forwarder nem jut el a forrástól idáig." : MachineOrderRejection(machine, StackAt(source), mill);
        }
    }
}
