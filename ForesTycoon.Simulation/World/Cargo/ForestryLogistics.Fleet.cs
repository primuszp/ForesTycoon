using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    internal readonly record struct DepotMove(int Truck, int Machine, bool Parking, double Progress, bool Align = false)
    {
        internal const double Stop = .28, Reverse = .36;
        // Retain normalized progress in saves. Each moving leg gets at least
        // its original time, with more time for long pulls and slow reversing.
        internal double Advance(double seconds, double forwardMetres, double reverseMetres)
        {
            const double forwardSpeed = 4, reverseSpeed = 2.5; // mean m/s before easing
            if (!Parking && !Align) return Progress + seconds / Math.Max(9, forwardMetres / forwardSpeed);
            double stop = Parking ? Stop : 1 - Reverse, reverse = Parking ? Reverse : 1 - Stop;
            double first = Math.Max(16 * stop, forwardMetres / forwardSpeed);
            double pause = 16 * (reverse - stop);
            double last = Math.Max(16 * (1 - reverse), reverseMetres / reverseSpeed);
            double elapsed = Progress < stop ? first * Progress / stop :
                Progress < reverse ? first + 16 * (Progress - stop) :
                first + pause + last * (Progress - reverse) / (1 - reverse);
            elapsed += seconds;
            return elapsed < first ? stop * elapsed / first :
                elapsed < first + pause ? stop + (elapsed - first) / 16 :
                reverse + (elapsed - first - pause) * (1 - reverse) / last;
        }

        // Nominal tiles/s, following the derivative of the same easing as the rendered axle.
        internal double Speed
        {
            get
            {
                if (Align) {
                    if (Progress >= 1 - Reverse && Progress <= 1 - Stop) return 0;
                    double part = Progress < 1 - Reverse ? Progress / (1 - Reverse) : (1 - Progress) / Stop;
                    return .08 * 6 * part * (1 - part);
                }
                if (Parking && Progress is >= Stop and <= Reverse) return 0;
                bool reversing = Parking && Progress > Reverse;
                double t = !Parking ? Progress : reversing ? (Progress - Reverse) / (1 - Reverse) : Progress / Stop;
                return (reversing ? .08 : .13) * 6 * t * (1 - t);
            }
        }
        internal string Status => Align && Progress >= 1 - Reverse ? Progress <= 1 - Stop ? "irányt vált" : "visszatolat" :
            !Parking ? "kiáll" : Progress < Stop ? "előregurul" :
            Progress < Reverse ? "irányt vált" : "betolat";
    }

    /// <summary>The forestry depot: the machine yard where the fleet is kept and from where every vehicle sets out.</summary>
    internal sealed partial class Depot
    {
        internal int TileId;
        internal int[] Footprint;
        internal Vector3 Position;
        internal int Estate;
        internal DepotMove Move, PreviousMove;
        internal readonly Presented<DepotMove> ShownMove = new();

        // The apron is shared. Keep the vehicle on its current job until all axles are in place.
        internal bool Manoeuvre(double seconds, bool parking, FleetTruck truck = null, int machine = 0, bool align = false)
        {
            if (Footprint == null) return true;
            int id = truck?.Id ?? 0;
            if (Move != default && (Move.Truck != id || Move.Machine != machine)) return false;
            var move = new DepotMove(id, machine, parking, Move.Progress, align);
            double progress;
            if (truck == null) progress = Move.Progress + seconds / (parking ? 8 : 5);
            else {
                double forward = 0, reverse = 0;
                var v = truck.Vehicle;
                if (v?.RoadRoute != null && v.SpecSource?.TruckBay?.Invoke(truck) is { } bay) {
                    var path = TruckPath(v, v.BodyGeometry, bay.Centre, bay.Yaw, bay.Tile, parking);
                    float finish = path(1).Travel;
                    float stop = parking || align ? path(align ? 1 - (float)DepotMove.Reverse : (float)DepotMove.Stop).Travel : finish;
                    forward = stop / WorldScale.MetresToWorld;
                    reverse = (stop - finish) / WorldScale.MetresToWorld;
                }
                progress = move.Advance(seconds, forward, reverse);
            }
            Move = progress >= 1 ? default : move with { Progress = progress };
            return Move == default;
        }

        internal float Sample(float alpha)
        {
            var (from, to, amount) = ShownMove.Published ? ShownMove.At(alpha) : (PreviousMove, Move, Math.Clamp(alpha, 0, 1));
            double Progress(DepotMove move) => move.Truck == Move.Truck && move.Machine == Move.Machine && move.Parking == Move.Parking ? move.Progress : 0;
            double before = Progress(from);
            return (float)(before + (Progress(to) - before) * amount);
        }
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
        internal int Estate => Home?.Estate ?? 0;
        internal TruckKind Kind;
        internal FleetVehicleType Type => Kind switch { TruckKind.Crane => FleetVehicleType.Truck, TruckKind.Semi => FleetVehicleType.Semi, TruckKind.Old => FleetVehicleType.OldTruck,
            TruckKind.CraneRear => FleetVehicleType.CraneRear, _ => throw new InvalidOperationException($"Ismeretlen teherautó: {Kind}.") };
        /// <summary>A truck without a crane of its own: cheaper, but it needs a loader at the landing.</summary>
        internal bool Craneless { get => Kind is TruckKind.Semi or TruckKind.Old; set => Kind = value ? TruckKind.Semi : TruckKind.Crane; }
        internal RigidTruck Rigid => RigidTruck.Of(Kind);
        internal float Capacity => Rigid?.Capacity ?? ForesTycoon.Vehicle.StandardCapacity;
        internal string Name => Kind switch { TruckKind.Semi => "Nyerges szerelvény", TruckKind.Old => "Régi teherautó", TruckKind.CraneRear => "Hátsódarus kocsi", _ => "Rönkszállító" };
        internal bool Manoeuvring => Id > 0 && Home?.Move.Truck == Id;
        internal bool Parking => Manoeuvring && Home.Move.Parking;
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
        /// <summary>The source holds less than a worthwhile load and is still being fed: an empty truck does not start on it.</summary>
        internal bool AwaitsLoad;
        internal double BayPriority;
        internal bool OnHaul => Phase is TruckPhase.ToWork or TruckPhase.Working || YieldingBay;
        internal bool RepeatHaul;
        /// <summary>A crew order sent it and chose the plant: with the wood at the landing that choice may change.</summary>
        internal bool Dispatched;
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
        // Fleet order reserves a bay for the whole trip. Machines fill the row from the left and trucks from the right,
        // so a purchase never moves a parked vehicle. What an older save has beyond the places dispatches from the hall.
        internal int ParkingBay(FleetTruck truck)
        {
            int bay = Depot.Places - 1 - Order(Trucks, truck, static t => t.Home);
            return truck.Home?.Compact == true || bay < MachinesAt(truck.Home) ? -1 : bay;
        }
        internal int ParkingBay(ForestMachine machine)
        {
            int bay = Order(Machines, machine, static m => m.Home);
            return machine.Home?.Compact == true || bay >= Depot.Places ? -1 : bay; // Landlocked legacy sites have no bays.
        }

        private static int Order<T>(List<T> fleet, T vehicle, Func<T, Depot> home) where T : class
        {
            int before = 0;
            foreach (var other in fleet) {
                if (other == vehicle) return before;
                if (home(other) == home(vehicle)) before++;
            }
            return Depot.Places;
        }

        private int MachinesAt(Depot yard)
        {
            int count = 0;
            foreach (var machine in Machines) if (machine.Home == yard) count++;
            return count;
        }

        /// <summary>Fire engines kept in the hall on a tile; the world owning them sets it. Each takes a place of its site.</summary>
        internal Func<int, int> EnginesAt = _ => 0;
        internal int Lots(Depot hall) => Depots.Count(d => d.Hall == hall);
        internal int Places(Depot hall) => Depot.Places * (1 + Lots(hall));
        internal int Occupied(Depot hall) => Depots.Where(d => d.Site == hall).Sum(Kept) + EnginesAt(hall.TileId);
        internal int FreePlaces(Depot hall) => Math.Max(0, Places(hall) - Occupied(hall));
        private int Kept(Depot yard) => MachinesAt(yard) + Trucks.Count(t => t.Home == yard);
        /// <summary>The hall or lot of a site where the next vehicle parks, or null when the site is full.</summary>
        internal Depot FreeYard(Depot hall) => FreePlaces(hall) == 0 ? null : Depots.Find(d => d.Site == hall && Kept(d) < Depot.Places);

        /// <summary>What to build when a site has no place left.</summary>
        internal string FullSite(Depot hall) => $"Nincs szabad férőhely ({Occupied(hall)} / {Places(hall)}). " +
            (Lots(hall) < Depot.MaxLots ? "Építs parkolót a csarnok mellé, vagy új telephelyet." : "Építs új telephelyet.");

        /// <summary>The hall beside this lot that can still take one, or null.</summary>
        internal Depot HallBeside(int[] lot) => Depots.Find(d => Mine(d.Estate) && d.Hall == null && Lots(d) < Depot.MaxLots && Beside(d, lot));
        private bool Beside(Depot hall, int[] lot)
        {
            Span<int> next = stackalloc int[4];
            foreach (int id in lot) {
                int count = terrain.GetTileNeighbours(id, next);
                foreach (int tile in next[..count]) if (Array.IndexOf(hall.Footprint, tile) >= 0) return true;
            }
            return false;
        }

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
                value.BehaviorPause = v => { var truck = TruckOf(v); return truck != null && (TruckWait(truck) || AwaitsLoader(truck)); };
                value.BehaviorRule = TruckRule;
                value.BehaviorDepart = null; // Departure is entirely evaluated by loading.depart, including controller requests.
                value.ForwarderAt = ForwarderAt;
                value.Machines = Machines;
                value.TruckBay = truck => {
                    int bay = ParkingBay(truck);
                    return bay < 0 ? null : (truck.Home.ParkingBay(terrain, bay), truck.Home.YardAngle(terrain) - MathF.PI / 2, terrain.TileWidth);
                };
                value.ServiceCars = ServiceCarPoints;
                value.CarsOnRoad = ServiceCars;
                value.SourceStock = v => TruckOf(v) is { } truck ? AvailableFor(truck) : v.CargoAmount;
            }
        }

        /// <summary>Synchronous adapter for fixtures; interactive commands and scene generation consume the iterator.</summary>
        internal bool PlaceDepot(int id, bool lot = false)
        {
            var result = new WorkResult<bool>(); SimulationWork.Complete(PlaceDepotWork(id, result, lot)); return result.Value;
        }

        /// <summary>Why a depot cannot stand here, or null. The editor and the build command ask the same question.</summary>
        internal string DepotProblem(int tile)
        {
            var site = new WorkResult<DepotSite>(); SimulationWork.Complete(CheckDepotWork(tile, site)); return site.Value.Problem;
        }
        internal const string DepotNeedsClearing = "A telephely helyét fa, tuskó vagy faanyag foglalja. A buldózer (B) megtisztítja.";
        private readonly record struct DepotSite(string Problem, bool Trees = false, LogisticsInputs Inputs = default, int[] Footprint = null, Vector3 Position = default, Depot Hall = null);
        private IEnumerable<int> CheckDepotWork(int id, WorkResult<DepotSite> site, bool lot = false)
        {
            if (!terrain.TryGetBuildingFootprint(id, lot ? Depot.LotSide : Depot.Side, out var footprint, out var position)) {
                site.Value = new(lot ? "A parkolóhoz 2×2 sík, száraz, szabad hely kell." : "A telephelyhez 3×3 sík, száraz, szabad épülethely kell."); yield break;
            }
            var hall = lot ? HallBeside(footprint) : null;
            if (lot && hall == null) {
                site.Value = new(Depots.Exists(d => Mine(d.Estate) && d.Hall == null && Beside(d, footprint))
                    ? $"Ennek a csarnoknak már {Depot.MaxLots} parkolója van. Több járműhöz építs új telephelyet." : "A parkolónak közvetlenül egy csarnok mellé kell kerülnie."); yield break;
            }
            bool trees = false, harvest = false;
            foreach (int tile in footprint) {
                if (StackAt(tile) != null) { site.Value = new("A területet sarang foglalja. Előbb szállítsd el a fát és szüntesd meg a sarangot."); yield break; }
                if (forest.HasPhysicalObjects(tile)) { site.Value = new(DepotNeedsClearing); yield break; }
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
                SiteRoadAccess: terrain.FindRoadDocks(footprint).Count > 0 ? 1 : 0, DepotCount: Depots.Count(d => Mine(d.Estate) && d.Hall == null));
            bool allowed = rules.Evaluate(Behaviors, "depot.allow", "depot", (ulong)id, inputs) >= .5;
            site.Value = new(allowed ? null : inputs.SiteRoadAccess < .5 ? lot ? "A parkolónak közvetlenül út mellé is kell kerülnie." : "A telephelynek közvetlenül út mellé kell kerülnie."
                : harvest ? "Kijelölt kitermelési területre nem épülhet telephely." : trees ? "Erdővel borított helyre nem épülhet telephely."
                : "A telephely építését a pálya szabálya nem engedélyezi.", trees, inputs, footprint, position, hall);
        }

        /// <param name="fleet">The vehicles it brings instead of the rule's; a scene gives them.</param>
        internal IEnumerable<int> PlaceDepotWork(int id, WorkResult<bool> result, bool lot = false, int front = 0, FleetVehicleType[] fleet = null)
        {
            var site = new WorkResult<DepotSite>();
            foreach (int unit in CheckDepotWork(id, site, lot)) yield return unit;
            if (site.Value.Problem != null) { Status = site.Value.Problem; yield break; }
            var footprint = site.Value.Footprint;
            bool trees = site.Value.Trees;
            double Read(string hook) => rules.Evaluate(Behaviors, hook, "depot", (ulong)id, site.Value.Inputs);
            int Count(string hook) { double value = Read(hook); return double.IsFinite(value) ? (int)Math.Clamp(Math.Floor(value), 0, 1024) : 0; }
            int processors = lot ? 0 : Count("depot.processors"), forwarders = lot ? 0 : Count("depot.forwarders"), trucks = lot ? 0 : Count("depot.trucks");
            yield return 1;
            if (trees) foreach (int unit in forest.ClearTerrainTilesWork(footprint)) yield return unit;
            var depot = new Depot { Estate = Acting.Number, TileId = id, Footprint = footprint, Position = site.Value.Position, Hall = site.Value.Hall, Front = terrain.FrontSide(footprint, front is >= 1 and <= 4 ? front : 0) + 1 };
            Depots.Add(depot); SetGates(depot); terrain.SetBuildingFootprint(footprint); yield return 1;
            if (!lot && fleet != null) {
                processors = forwarders = trucks = 0;
                foreach (var type in fleet) { AddFleetVehicle(depot, type); yield return 1; }
            }
            foreach (var (type, count) in new[] { (FleetVehicleType.Processor, processors), (FleetVehicleType.Forwarder, forwarders), (FleetVehicleType.Truck, trucks) })
                for (int i = 0; i < count; i++) { AddFleetVehicle(depot, type); yield return 1; }
            Status = lot ? $"Parkoló kész: {Places(depot.Hall)} férőhely a telephelyen." : $"Telephely kész: {processors} processzor, {forwarders} forwarder, {trucks} rönkszállító.";
            result.Value = true;
        }

        private void SetGates(Depot depot) => terrain.SetBuildingGates(depot.Footprint, depot.Front, depot.Hall?.Footprint);

        internal void AddFleetVehicle(Depot depot, FleetVehicleType type)
        {
            if (KindOf(type) is { } kind) {
                int id = nextTruckId++;
                Trucks.Add(new FleetTruck { Id = id, Kind = kind, Home = depot, Upkeep = new VehicleUpkeep((uint)id * 2246822519u + 1) });
            } else {
                int id = nextMachineId++;
                Machines.Add(new ForestMachine { Id = id, Kind = type == FleetVehicleType.Processor ? ForestMachineKind.Harvester : ForestMachineKind.Forwarder, Skidder = type == FleetVehicleType.Skidder, Crew = type == FleetVehicleType.Skidder ? new() : null,
                    Home = depot, Path = new[] { depot.TileId }, Upkeep = new VehicleUpkeep((uint)id * 2654435761u), TuningSource = this });
            }
        }

        internal static TruckKind? KindOf(FleetVehicleType type) => type switch {
            FleetVehicleType.Truck => TruckKind.Crane, FleetVehicleType.Semi => TruckKind.Semi, FleetVehicleType.OldTruck => TruckKind.Old,
            FleetVehicleType.CraneRear => TruckKind.CraneRear, _ => null };

        // All follow the project's truck price: the crane is about a quarter of a timber truck, a used loader costs half of one.
        internal double LoaderPrice => .5 * PurchasePrice(FleetVehicleType.Truck);
        internal double PurchasePrice(FleetVehicleType type) => type switch {
            FleetVehicleType.Semi => .75, FleetVehicleType.CraneRear => .7, FleetVehicleType.OldTruck => .375, _ => 0 } is > 0 and var share ? share * PurchasePrice(FleetVehicleType.Truck) : type == FleetVehicleType.FireTruck ? Tuning[Tune.FireTruckPrice] :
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
            truck.DeliveredOnOrder = 0; truck.Dispatched = false;
            truck.Source = source; truck.Destination = destination; truck.Target = mill ? null : StackAt(destination); truck.HomeRequested = false;
            if (truck.Target == null && !mill) { truck.Target = NewStack(destination); InvalidateOrderPreviews(); }
            if (approach.Length >= 2) {
                foreach (int unit in TransitWork(truck, approach, TruckPhase.ToWork)) yield return unit;
            } else foreach (int unit in StartShuttleWork(truck, route)) yield return unit;
        }
        private IEnumerable<int> StartShuttleWork(FleetTruck truck, int[] route)
        {
            if (route.Length >= 3 && CabClearsCrossing(route[0], route[1]) &&
                route[2] - route[1] == route[1] - route[0]) route = route[1..];
            ChargeTruckFuel(truck);
            bool arrived = truck.Vehicle?.TransitArrived == true;
            if (truck.Vehicle != null) Vehicles.Remove(truck.Vehicle);
            var result = new WorkResult<Vehicle>();
            foreach (int unit in Vehicles.SpawnFleetWork(route, new[] { truck.Source.Tile }, truck.Destination, false, result, truck.Rigid)) yield return unit;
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
            truck.YieldingBay = truck.AwaitsLoad = false;
            truck.RepeatHaul = false;
            truck.HomeRequested = true;
            Status = "A rönkszállító leadja a rakományt, és visszamegy a telephelyre.";
        }

        private bool WorkshopAvailable(Depot home, VehicleUpkeep upkeep) => upkeep.ServiceBooked ||
            !ServiceBooked(home);
        /// <summary>One workshop serves the hall and its lots.</summary>
        internal bool ServiceBooked(Depot home) => Machines.Exists(m => m.Home?.Site == home?.Site && m.Upkeep.ServiceBooked) || Trucks.Exists(t => t.Home?.Site == home?.Site && t.Upkeep.ServiceBooked);

        /// <summary>One loader serves one truck at a time: the one it has got furthest with, then the lower number.</summary>
        internal bool AwaitsLoader(FleetTruck truck)
        {
            int site = truck.Craneless ? Bay(truck) : -1;
            if (site < 0) return false;
            float done = Done(truck);
            return Trucks.Exists(t => t != truck && t.Craneless && Bay(t) == site && t.Vehicle.Broken == false &&
                (Done(t) > done || Done(t) == done && t.Id < truck.Id));

            static int Bay(FleetTruck t) => t.Phase != TruckPhase.Working || t.Vehicle == null ? -1 : t.Vehicle.TransportState switch {
                VehicleTransportState.Loading => t.Source.Tile, VehicleTransportState.Unloading => t.Destination, _ => -1 };
            static float Done(FleetTruck t) => t.Vehicle.TransportState == VehicleTransportState.Loading ? t.Vehicle.CargoFill : 1 - t.Vehicle.CargoFill;
        }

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
                Act(truck.Estate);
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
                if (truck.Parking) {
                    if (!v.Broken && !v.YardBlocked && truck.Home.Manoeuvre(seconds, true, truck)) Park(truck);
                    continue;
                }
                if (v.SteeringBlockedReason != null) Status = v.SteeringBlockedReason;
                truck.AwaitsLoad = false;
                foreach (int unit in RedirectTruckWork(truck)) yield return unit;
                float stock = StockFor(truck);
                // Less room than a log pile needs stops the feeder, so what is there has to go.
                if (truck.OnHaul && !truck.HomeRequested && v.CargoAmount <= .0001f && truck.Source.FreeSpace > FeederRoom) {
                    float worthwhile = v.CargoCapacity * WorthwhileLoad;
                    truck.AwaitsLoad = stock > 0 && stock < worthwhile && stock + CutWoodComing(truck) >= worthwhile;
                }
                foreach (int unit in RefreshTruckNavigationWork(truck)) yield return unit;
                if (!v.Broken && !truck.HomeRequested && truck.Phase == TruckPhase.Working &&
                    v.TransportState is VehicleTransportState.Waiting or VehicleTransportState.Loading &&
                    v.CargoAmount == 0 && AvailableFor(truck) <= 0 && (SupplyApproaching(truck.Source, v.Route[0]) || HoldsUp(v))) {
                    foreach (int unit in ReturnWork(truck, v.Route[0], yieldBay: true)) yield return unit;
                    continue;
                }
                if (truck.YieldingBay && v.TransitArrived) {
                    // Start the return journey as soon as a worthwhile load is ready.
                    // The existing bay reservation stops the truck short of an unloading forwarder.
                    if (AvailableFor(truck) > 0 && !v.Broken) {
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
                if (truck.Phase == TruckPhase.Working) foreach (int unit in BeingFedWork(truck.Source, fed, supply, v.CargoAmount > .0001f || AvailableFor(truck) > 0)) yield return unit;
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
                        BeginParking(truck);
                        break;
                }
            }
        }

        // 10 m³ of the standard 25.
        internal const float WorthwhileLoad = .4f;
        private const float FeederRoom = 2;

        // Only cut wood a forwarder is working on counts. A processor may take months over its next batch,
        // and so may a parked forwarder that waits for its own pile: the truck must not wait for those.
        private float CutWoodComing(FleetTruck truck) => Machines
            .Where(m => m.Kind == ForestMachineKind.Forwarder && m.Source != null && m.Destination == truck.Source.Tile && !m.HomeRequested && m.State != ForestMachineState.Parked)
            .Sum(m => m.Cargo + m.Source.Available(DestinationGrade(truck.Destination)));

        // Without a load to wait beside, it only stands in the way of one that has to get past.
        private bool HoldsUp(Vehicle waiting) => Vehicles.Vehicles.Any(v => v.WaitsFor == waiting.Id && v.TrafficWait > VehicleSystem.KnotSeconds / 4);

        private bool SupplyApproaching(TimberStack source, int bay) =>
            Trucks.Exists(t => t.Target == source && t.Vehicle is { CargoAmount: > 0 } v && v.Route[^1] == bay) ||
            Machines.Exists(m => m.Kind == ForestMachineKind.Forwarder && m.Destination == source.Tile &&
                m.Cargo > 0 && m.Path[^1] == bay) ||
            // A processor that brings its load along the road turns off to the pile right where the truck stands.
            Machines.Exists(m => m.Kind == ForestMachineKind.Harvester && m.Target == source && m.Cargo > 0 && m.State == ForestMachineState.Driving &&
                m.Goal == ForestMachineState.Unloading && Array.IndexOf(m.Path, bay, (int)m.PathPosition) >= 0);

        private IEnumerable<int> ReturnWork(FleetTruck truck, int from, bool yieldBay = false)
        {
            if (truck.Vehicle is { } loaded && (loaded.CargoAmount > .0001f || loaded.Transit && !loaded.TransitArrived ||
                truck.Phase == TruckPhase.Working && loaded.TransportState is not (VehicleTransportState.Loading or VehicleTransportState.Waiting))) yield break;
            ChargeTruckFuel(truck);
            var result = new WorkResult<(int[] Path, float Cost)>();
            foreach (int unit in BestTruckPathWork(truck, from, truck.Home.TruckDocks(terrain), result)) yield return unit;
            int[] path = result.Value.Path;
            if (path.Length == 0) {
                if (yieldBay) truck.Vehicle.RouteBlocked = true;
                Status = "A teherautó nem talál engedélyezett hazautat.";
                yield break;
            }
            if (yieldBay) truck.BayPriority = truck.Vehicle.TrafficWait;
            if (path.Length < 2 && !yieldBay) { BeginParking(truck); yield break; }
            foreach (int unit in TransitWork(truck, path, TruckPhase.ToHome)) yield return unit;
            truck.YieldingBay = yieldBay;
        }

        private IEnumerable<int> TransitWork(FleetTruck truck, int[] path, TruckPhase phase)
        {
            if (truck.Vehicle != null) Vehicles.Remove(truck.Vehicle);
            truck.FuelCharged = 0;
            var spawned = new WorkResult<Vehicle>();
            foreach (int unit in Vehicles.SpawnFleetWork(path, null, -1, true, spawned, truck.Rigid)) yield return unit;
            truck.Vehicle = spawned.Value;
            truck.Phase = phase;
        }

        private void BeginParking(FleetTruck truck)
        {
            if (ParkingBay(truck) < 0) Park(truck);
            else truck.Home.Manoeuvre(0, true, truck);
        }

        private void Park(FleetTruck truck)
        {
            if (truck.Manoeuvring) truck.Home.Move = default;
            truck.PlannedLoad = 0;
            truck.DeliveredOnOrder = 0;
            ChargeTruckFuel(truck);
            if (truck.Vehicle != null && Vehicles.Contains(truck.Vehicle)) Vehicles.Remove(truck.Vehicle);
            truck.Vehicle = null; truck.FuelCharged = 0; truck.Phase = TruckPhase.Parked;
            truck.BayPriority = 0;
            truck.YieldingBay = truck.AwaitsLoad = false;
            truck.RepeatHaul = truck.Dispatched = false; truck.Source = null; truck.Target = null; truck.Destination = -1; truck.HomeRequested = false;
        }

        /// <summary>The harvest site a tile belongs to, or null.</summary>
        internal HarvestSite SiteAt(int tile)
        {
            foreach (var site in Sites) if (Array.IndexOf(site.Tiles, tile) >= 0) return site;
            return null;
        }
    }
}
