using System;
using System.Collections.Generic;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>The forestry depot: the machine yard where the fleet is kept and from where every vehicle sets out.</summary>
    internal sealed class Depot
    {
        internal int TileId;
        internal int[] Footprint;
        internal Vector3 Position;
    }

    internal enum TruckPhase : byte { Parked, ToWork, Working, ToHome }

    /// <summary>
    /// A log truck of the fleet. Parked at its depot it is no vehicle on the map; with an order it drives to its source
    /// stack (<see cref="TruckPhase.ToWork"/>), shuttles source → destination (<see cref="TruckPhase.Working"/>) and
    /// returns home when the source is cleared or the player calls it back.
    /// </summary>
    internal sealed class FleetTruck
    {
        internal int Id;
        internal Depot Home;
        internal TruckPhase Phase;
        private Vehicle vehicle;
        internal Vehicle Vehicle {
            get => vehicle;
            set {
                if (vehicle?.FleetOwner == this) vehicle.FleetOwner = null;
                vehicle = value;
                if (value != null) value.FleetOwner = this;
            }
        }
        internal TimberStack Source;
        /// <summary>Destination tile: a sawmill tile, or a stack site.</summary>
        internal int Destination = -1;
        internal TimberStack Target;
        /// <summary>Value of the wood on the truck, thousand forints.</summary>
        internal double CargoValue;
        internal TimberGrades Grades;
        internal bool HomeRequested;
        internal bool YieldingBay;
        internal double BayPriority;
        internal bool OnHaul => Phase is TruckPhase.ToWork or TruckPhase.Working || YieldingBay;
        internal bool RepeatHaul;
        internal float PlannedLoad;
        internal double DeliveredOnOrder;
        /// <summary>Fuel already charged to the running costs, litres (the vehicle counts what it burns).</summary>
        internal double FuelCharged;
        internal VehicleUpkeep Upkeep = new(0);
        internal HaulLedger Ledger;
        internal BehaviorAction Control;
    }

    internal sealed partial class ForestryLogistics
    {
        internal readonly List<Depot> Depots = new();
        internal readonly List<FleetTruck> Trucks = new();
        private int nextTruckId = 1;
        /// <summary>The road vehicles the trucks of the fleet run as; set by the world.</summary>
        private VehicleSystem vehicles;
        internal VehicleSystem Vehicles
        {
            get => vehicles;
            set {
                vehicles = value;
                if (value == null) return;
                value.CountsDestinationReceipts = true;
                value.BehaviorPause = v => { var truck = TruckOf(v); return truck != null && TruckWait(truck); };
                value.BehaviorRule = TruckRule;
                value.BehaviorDepart = null; // Departure is entirely evaluated by loading.depart, including controller requests.
                value.ForwarderAt = ForwarderAt;
                value.Machines = Machines;
                value.ServiceCars = ServiceCarPoints;
                value.SourceStock = v => AvailableFor(TruckOf(v));
            }
        }

        /// <summary>Synchronous adapter for fixtures; interactive commands and scene generation consume the iterator.</summary>
        internal bool PlaceDepot(int id)
        {
            var result = new WorkResult<bool>(); SimulationWork.Complete(PlaceDepotWork(id, result)); return result.Value;
        }

        /// <summary>Why a depot cannot stand here, or null. The editor and the build command ask the same question.</summary>
        internal string DepotProblem(int tile)
        {
            var site = new WorkResult<DepotSite>(); SimulationWork.Complete(CheckDepotWork(tile, site)); return site.Value.Problem;
        }
        private readonly record struct DepotSite(string Problem, bool Trees = false, LogisticsInputs Inputs = default);
        private IEnumerable<int> CheckDepotWork(int id, WorkResult<DepotSite> site)
        {
            if (!terrain.TryGetSawmillFootprint(id, out var footprint, out _)) {
                site.Value = new("A telephelyhez 2×2 sík, száraz, szabad épülethely kell."); yield break;
            }
            bool trees = false, harvest = false;
            foreach (int tile in footprint) {
                if (StackAt(tile) != null) { site.Value = new("A területet sarang foglalja. Előbb szállítsd el a fát és szüntesd meg a sarangot."); yield break; }
                if (forest.HasPhysicalObjects(tile)) { site.Value = new("A telephely helyét fa, tuskó vagy faanyag foglalja."); yield break; }
                trees |= forest.TryGetStand(tile, out _); yield return 1;
            }
            foreach (var harvestSite in Sites) {
                foreach (int tile in harvestSite.Tiles) {
                    harvest |= Array.IndexOf(footprint, tile) >= 0; yield return 1;
                    if (harvest) break;
                }
                if (harvest) break;
            }
            var inputs = new LogisticsInputs(SiteForest: trees ? 1 : 0, SiteHarvest: harvest ? 1 : 0,
                SiteRoadAccess: terrain.FindRoadDocks(footprint).Count > 0 ? 1 : 0, DepotCount: Depots.Count);
            bool allowed = rules.Evaluate(Behaviors, "depot.allow", "depot", (ulong)id, inputs) >= .5;
            site.Value = new(allowed ? null : inputs.SiteRoadAccess < .5 ? "A telephelynek közvetlenül út mellé kell kerülnie."
                : harvest ? "Kijelölt kitermelési területre nem épülhet telephely." : trees ? "Erdővel borított helyre nem épülhet telephely."
                : "A telephely építését a pálya szabálya nem engedélyezi.", trees, inputs);
        }

        internal IEnumerable<int> PlaceDepotWork(int id, WorkResult<bool> result)
        {
            var site = new WorkResult<DepotSite>();
            foreach (int unit in CheckDepotWork(id, site)) yield return unit;
            if (site.Value.Problem != null) { Status = site.Value.Problem; yield break; }
            terrain.TryGetSawmillFootprint(id, out var footprint, out var position);
            bool trees = site.Value.Trees;
            double Read(string hook) => rules.Evaluate(Behaviors, hook, "depot", (ulong)id, site.Value.Inputs);
            int Count(string hook) { double value = Read(hook); return double.IsFinite(value) ? (int)Math.Clamp(Math.Floor(value), 0, 1024) : 0; }
            int processors = Count("depot.processors"), forwarders = Count("depot.forwarders"), trucks = Count("depot.trucks");
            yield return 1;
            if (trees) foreach (int unit in forest.ClearTerrainTilesWork(footprint)) yield return unit;
            var depot = new Depot { TileId = id, Footprint = footprint, Position = position };
            Depots.Add(depot); terrain.SetBuildingFootprint(footprint); yield return 1;
            foreach (var (type, count) in new[] { (FleetVehicleType.Processor, processors), (FleetVehicleType.Forwarder, forwarders), (FleetVehicleType.Truck, trucks) })
                for (int i = 0; i < count; i++) { AddFleetVehicle(depot, type); yield return 1; }
            Status = $"Telephely kész: {processors} processzor, {forwarders} forwarder, {trucks} rönkszállító.";
            result.Value = true;
        }

        internal void AddFleetVehicle(Depot depot, FleetVehicleType type)
        {
            if (type == FleetVehicleType.Truck) {
                int id = nextTruckId++;
                Trucks.Add(new FleetTruck { Id = id, Home = depot, Upkeep = new VehicleUpkeep((uint)id * 2246822519u + 1) });
            } else {
                int id = nextMachineId++;
                Machines.Add(new ForestMachine { Id = id, Kind = type == FleetVehicleType.Processor ? ForestMachineKind.Harvester : ForestMachineKind.Forwarder, Skidder = type == FleetVehicleType.Skidder,
                    Home = depot, Path = new[] { depot.TileId }, Upkeep = new VehicleUpkeep((uint)id * 2654435761u), TuningSource = this });
            }
        }

        internal double PurchasePrice(FleetVehicleType type) => type == FleetVehicleType.FireTruck ? Tuning[Tune.FireTruckPrice] :
            type == FleetVehicleType.Skidder ? Tuning[Tune.SkidderPrice] : Gameplay.Evaluate(type switch {
            FleetVehicleType.Processor => "fleet.processorPrice", FleetVehicleType.Forwarder => "fleet.forwarderPrice",
            FleetVehicleType.Truck => "fleet.truckPrice", _ => throw new ArgumentOutOfRangeException(nameof(type)) });

        /// <summary>The cheapest network route between any dock of the source and any dock of the destination.</summary>
        private int[] TruckRoute(FleetTruck truck, int sourceTile, int destination)
        {
            var result = new WorkResult<int[]>();
            SimulationWork.Complete(TruckRouteWork(truck, sourceTile, destination, result));
            return result.Value;
        }

        private IEnumerable<int> TruckRouteWork(FleetTruck truck, int sourceTile, int destination, WorkResult<int[]> result, int fixedSource = -1)
        {
            var plan = new WorkResult<TruckJourney>();
            foreach (int unit in TruckJourneyWork(truck, sourceTile, destination, plan, fixedSource)) yield return unit;
            result.Value = plan.Value.Route;
        }

        /// <summary>Gives a parked truck its order: load at <paramref name="source"/>, unload at <paramref name="destination"/> (a mill or a stack site).</summary>
        internal bool AssignTruck(FleetTruck truck, TimberStack source, int destination) { var result = new WorkResult<bool>(); SimulationWork.Complete(AssignTruckWork(truck, source, destination, result)); return result.Value; }

        internal IEnumerable<int> AssignTruckWork(FleetTruck truck, TimberStack source, int destination, WorkResult<bool> result)
        {
            destination = MillAt(destination)?.TileId ?? destination;
            bool mill = MillAt(destination) != null;
            var plan = new TimberHaulPreview();
            foreach (int unit in PreviewTruckOrderWork(truck, source.Tile, destination, plan)) yield return unit;
            if (plan.Problem != null) { Status = plan.Problem; yield break; }
            foreach (int unit in StartTruckOrderWork(truck, source, destination, mill, plan.Delivery, plan.TruckApproach)) yield return unit;
            Status = (mill ? "A rönkszállító a sarangtól a malomba fuvaroz." : "A rönkszállító áthordja a sarangot.") +
                (IsForestPile(source) ? " Közelítőnyomon a teherautó lassú és rongálja a nyomot: forwarderrel a felső rakodóig olcsóbb." : "");
            result.Value = true;
        }

        private IEnumerable<int> StartTruckOrderWork(FleetTruck truck, TimberStack source, int destination, bool mill, int[] route, int[] approach)
        {
            truck.DeliveredOnOrder = 0;
            truck.Source = source; truck.Destination = destination; truck.Target = mill ? null : StackAt(destination); truck.HomeRequested = false;
            if (truck.Target == null && !mill) { truck.Target = new TimberStack { Id = nextStackId++, Tile = destination }; Stacks.Add(truck.Target); InvalidateOrderPreviews(); }
            if (approach.Length >= 2) {
                foreach (int unit in TransitWork(truck, approach, TruckPhase.ToWork)) yield return unit;
            } else foreach (int unit in StartShuttleWork(truck, route)) yield return unit;
        }
        private IEnumerable<int> StartShuttleWork(FleetTruck truck, int[] route)
        {
            ChargeTruckFuel(truck);
            bool arrived = truck.Vehicle?.TransitArrived == true;
            if (truck.Vehicle != null) Vehicles.Remove(truck.Vehicle);
            var result = new WorkResult<Vehicle>();
            foreach (int unit in Vehicles.SpawnFleetWork(route, new[] { truck.Source.Tile }, truck.Destination, false, result)) yield return unit;
            truck.Vehicle = result.Value;
            if (arrived && AvailableFor(truck) <= 0) truck.Vehicle.TransportState = VehicleTransportState.Waiting;
            truck.Vehicle.TrafficWait = truck.BayPriority;
            truck.BayPriority = 0;
            truck.PlannedLoad = 0;
            truck.FuelCharged = 0;
            truck.Phase = TruckPhase.Working;
        }

        internal void SendHome(FleetTruck truck)
        {
            if (truck.Phase == TruckPhase.Parked || truck.Phase == TruckPhase.ToHome && !truck.YieldingBay) return;
            truck.BayPriority = 0;
            truck.YieldingBay = false;
            truck.RepeatHaul = false;
            truck.HomeRequested = true;
            Status = "A rönkszállító leadja a rakományt, és visszamegy a telephelyre.";
        }

        private bool WorkshopAvailable(Depot home, VehicleUpkeep upkeep) => upkeep.ServiceBooked ||
            !Machines.Exists(m => m.Home == home && m.Upkeep.ServiceBooked) && !Trucks.Exists(t => t.Home == home && t.Upkeep.ServiceBooked);

        private static FleetTruck TruckOf(Vehicle vehicle) => vehicle?.FleetOwner;

        private void TruckCost(FleetTruck truck, double cost)
        {
            BookFleetCost(null, cost);
            truck.Ledger.Cost += cost;
        }

        private void ChargeTruckFuel(FleetTruck truck)
        {
            if (truck.Vehicle == null) return;
            double used = truck.Vehicle.FuelUsed;
            double burnt = (used - truck.FuelCharged) * truck.Upkeep.Fuel(Tuning);
            if (burnt > 0) TruckCost(truck, Gameplay.Evaluate("economy.fuelCost", burnt, Tuning[Tune.DieselPrice]));
            truck.FuelCharged = used;
        }

        private System.Collections.Generic.IEnumerable<int> UpdateTrucksWork(double seconds, Dictionary<int, List<SupplyEdge>> supply)
        {
            foreach (var truck in Trucks)
            {
                yield return 1;
                truck.Control = Controllers?.Step("truck", (ulong)truck.Id, new(seconds, truck.Vehicle?.CargoAmount ?? 0,
                    TruckState(truck), truck.OnHaul, truck.Upkeep.Broken)) ?? BehaviorAction.Autonomous;
                if (rules.Evaluate(Behaviors, "control.home", "truck", (ulong)truck.Id, TruckInputs(truck, seconds)) >= .5) SendHome(truck);
                bool wait = TruckWait(truck);
                int upkeep = (int)rules.Evaluate(Behaviors, "control.upkeep", "truck", (ulong)truck.Id,
                    TruckInputs(truck, seconds) with { DecisionAllow = wait ? 0 : 1 });
                if (upkeep == 1 && WorkshopAvailable(truck.Home, truck.Upkeep)) TruckCost(truck, truck.Upkeep.Service(seconds, Tuning));
                if (truck.Vehicle is { TransportState: not VehicleTransportState.Waiting } && !truck.Upkeep.Broken) TruckCost(truck, seconds * Tuning[Tune.TruckHourCost]);
                if (truck.Vehicle != null)
                {
                    ChargeTruckFuel(truck);
                    // Wear while on the move; a broken truck stands where it is until the mechanic is done.
                    if (upkeep == 2)
                    {
                        var road = truck.Vehicle;
                        road.GetSegment(road.RoutePosition, out int from, out _, out _);
                        float strain = (float)Tuning.VehicleRules.Evaluate(ForesTycoon.Rules.VehicleResponse.Strain, [0, road.CargoFill, 0, RoughForUpkeep(from)]);
                        bool running = truck.Upkeep.Operate(seconds, strain, out double repair, Tuning);
                        if (repair > 0) { TruckCost(truck, repair); Status = $"A rönkszállító #{truck.Id} megjavítva ({repair:N0} eFt)."; }
                        if (!running && !road.Broken) Status = $"A rönkszállító #{truck.Id} elromlott: a szerelő úton van.";
                        road.Broken = !running;
                    }
                }
                // The road under it was removed: the truck is taken back to its yard.
                if (truck.Vehicle != null && !Vehicles.Contains(truck.Vehicle)) { Park(truck); continue; }
                if (wait) continue;
                var v = truck.Vehicle;
                if (v == null) continue;
                if (v.SteeringBlockedReason != null) Status = v.SteeringBlockedReason;
                foreach (int unit in RefreshTruckNavigationWork(truck)) yield return unit;
                if (!v.Broken && !truck.HomeRequested && truck.Phase == TruckPhase.Working &&
                    v.TransportState is VehicleTransportState.Waiting or VehicleTransportState.Loading &&
                    v.CargoAmount == 0 && AvailableFor(truck) <= 0 && SupplyApproaching(truck.Source, v.Route[0])) {
                    foreach (int unit in ReturnWork(truck, v.Route[0], yieldBay: true)) yield return unit;
                    continue;
                }
                if (truck.YieldingBay && v.TransitArrived) {
                    if (AvailableFor(truck) > 0 && !v.Broken && !Machines.Exists(m => m.Destination == truck.Source.Tile && m.State == ForestMachineState.Unloading)) {
                        var path = new WorkResult<(int[] Path, float Cost)>();
                        foreach (int unit in BestTruckPathWork(truck, v.Route[^1], DestinationDocks(truck.Source.Tile), path)) yield return unit;
                        if (path.Value.Path.Length > 0) {
                            foreach (int unit in TransitWork(truck, path.Value.Path, TruckPhase.ToWork)) yield return unit;
                            truck.YieldingBay = false;
                        }
                    }
                    continue;
                }
                var fed = new WorkResult<bool>();
                if (truck.Phase == TruckPhase.Working) foreach (int unit in BeingFedWork(truck.Source, fed, supply)) yield return unit;
                var input = new LogisticsInputs(StepSeconds: seconds, MachineKind: 2, MachineState: (int)truck.Phase,
                    MachineCargo: v.CargoAmount, MachineCapacity: v.CargoCapacity, MachineWear: truck.Upkeep.Wear,
                    MachineHomeRequested: truck.HomeRequested ? 1 : 0, SourceStock: AvailableFor(truck), SourceFed: fed.Value || truck.RepeatHaul ? 1 : 0,
                    WorkflowArrived: v.TransitArrived ? 1 : 0,
                    WorkflowAtSource: v.TransportState is VehicleTransportState.Loading or VehicleTransportState.Waiting ? 1 : 0);
                input = input with { DecisionReturn = rules.Evaluate(Behaviors, "truck.return", "truck", (ulong)truck.Id, input) };
                int operation = (int)rules.Evaluate(Behaviors, "truck.workflow", "truck", (ulong)truck.Id, input);
                switch (operation)
                {
                    case 1 when truck.Source != null && v.Transit && v.TransitArrived && v.CargoAmount <= .0001f:
                    {
                        var result = new WorkResult<int[]>();
                        foreach (int unit in TruckRouteWork(truck, truck.Source.Tile, truck.Destination, result, v.Route[^1])) yield return unit;
                        int[] route = result.Value;
                        if (route == null) { v.RouteBlocked = true; break; }
                        if (route[0] != v.Route[^1]) break; // A new route must begin where the physical truck actually stands.
                        foreach (int unit in StartShuttleWork(truck, route)) yield return unit;
                        break;
                    }
                    case 2:
                        foreach (int unit in ReturnWork(truck, truck.Phase == TruckPhase.Working ? v.Route[0] : v.Route[^1])) yield return unit;
                        break;
                    case 3 when v.TransitArrived && v.CargoAmount <= .0001f && terrain.IsNetworkDock(v.Route[^1], truck.Home.Footprint):
                        Park(truck); // Releasing a physical vehicle cannot discard timber or teleport it.
                        break;
                }
            }
        }

        private bool SupplyApproaching(TimberStack source, int bay) =>
            Trucks.Exists(t => t.Target == source && t.Vehicle is { CargoAmount: > 0 } v && v.Route[^1] == bay) ||
            Machines.Exists(m => m.Kind == ForestMachineKind.Forwarder && m.Destination == source.Tile &&
                m.Cargo > 0 && m.Path[^1] == bay);

        private IEnumerable<int> ReturnWork(FleetTruck truck, int from, bool yieldBay = false)
        {
            if (truck.Vehicle is { } loaded && (loaded.CargoAmount > .0001f || loaded.Transit && !loaded.TransitArrived ||
                truck.Phase == TruckPhase.Working && loaded.TransportState is not (VehicleTransportState.Loading or VehicleTransportState.Waiting))) yield break;
            ChargeTruckFuel(truck);
            var result = new WorkResult<(int[] Path, float Cost)>();
            foreach (int unit in BestTruckPathWork(truck, from, terrain.FindNetworkDocks(truck.Home.Footprint), result)) yield return unit;
            int[] path = result.Value.Path;
            if (path.Length == 0) {
                if (yieldBay) truck.Vehicle.RouteBlocked = true;
                Status = "A teherautó nem talál engedélyezett hazautat.";
                yield break;
            }
            if (yieldBay) truck.BayPriority = truck.Vehicle.TrafficWait;
            if (path.Length < 2 && !yieldBay) { Park(truck); yield break; }
            foreach (int unit in TransitWork(truck, path, TruckPhase.ToHome)) yield return unit;
            truck.YieldingBay = yieldBay;
        }

        private IEnumerable<int> TransitWork(FleetTruck truck, int[] path, TruckPhase phase)
        {
            if (truck.Vehicle != null) Vehicles.Remove(truck.Vehicle);
            truck.FuelCharged = 0;
            var spawned = new WorkResult<Vehicle>();
            foreach (int unit in Vehicles.SpawnFleetWork(path, null, -1, true, spawned)) yield return unit;
            truck.Vehicle = spawned.Value;
            truck.Phase = phase;
        }

        private void Park(FleetTruck truck)
        {
            truck.PlannedLoad = 0;
            truck.DeliveredOnOrder = 0;
            ChargeTruckFuel(truck);
            if (truck.Vehicle != null && Vehicles.Contains(truck.Vehicle)) Vehicles.Remove(truck.Vehicle);
            truck.Vehicle = null; truck.FuelCharged = 0; truck.Phase = TruckPhase.Parked;
            truck.BayPriority = 0;
            truck.YieldingBay = false;
            truck.RepeatHaul = false; truck.Source = null; truck.Target = null; truck.Destination = -1; truck.HomeRequested = false;
        }

        /// <summary>The harvest site a tile belongs to, or null.</summary>
        internal HarvestSite SiteAt(int tile)
        {
            foreach (var site in Sites) if (Array.IndexOf(site.Tiles, tile) >= 0) return site;
            return null;
        }
    }
}
