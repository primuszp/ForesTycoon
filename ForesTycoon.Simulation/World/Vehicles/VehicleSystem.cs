using System.Collections.Generic;
using System;

namespace ForesTycoon
{
    sealed partial class VehicleSystem : IWorldSystem
    {
        private readonly List<Vehicle> vehicles = new List<Vehicle>();
        private readonly Dictionary<int, Vehicle> membership = new();
        internal ulong MembershipVersion { get; private set; }
        private void AddVehicle(Vehicle vehicle) { vehicles.Add(vehicle); membership.Add(vehicle.Id, vehicle); MembershipVersion++; }
        private readonly TimberCargoSystem timberCargo;
        private int nextId = 1;
        internal Func<int[], VehicleRoadRoute> RoadRouteFactory { get; set; }
        internal Func<int[], WorkResult<VehicleRoadRoute>, IEnumerable<int>> RoadRouteWorkFactory { get; set; }
        public bool UseRoadPhysics { get; set; } = true;
        /// <summary>Vehicle seconds per world second (the world's vehicle clock runs faster than its calendar).</summary>
        internal double TimeScale { get; set; } = 1;
        public bool UseCargoStops { get; set; } = true;
        internal Func<Vehicle,float,float> SourceLoader;
        internal Action<Vehicle,float> DestinationReceiver;
        // An attached logistics system counts mill receipts at its shared receiving boundary.
        internal bool CountsDestinationReceipts { get; set; }
        internal void ReceiveAtMill(float amount) => timberCargo.Deliver(amount);
        internal Func<int, int, bool> AreConnected;
        internal Func<Vehicle, bool> BehaviorPause, BehaviorDepart;
        internal Func<Vehicle, float> SourceStock;
        internal Func<Vehicle, string, double, double, double, double> BehaviorRule;
        private readonly LogisticsRuleEvaluator transferRules = new();
        private double TransferRule(Vehicle v, string hook, double dt, double requested = 0, double loaded = 0) =>
            BehaviorRule?.Invoke(v, hook, dt, requested, loaded) ?? transferRules.Evaluate(null, hook, "truck", (ulong)v.Id,
                new(StepSeconds: dt, MachineKind: 2, MachineCargo: v.CargoAmount, MachineCapacity: v.CargoCapacity,
                    SourceStock: SourceStock?.Invoke(v) ?? 0, TransferRequested: requested, TransferLoaded: loaded));
        /// <summary>Surface and condition (1 new … 0 ruined) of a road tile.</summary>
        internal Func<int,float> GroundTrafficability;
        internal Func<int,(RoadSurface Surface,float Condition)> RoadState;
        /// <summary>Reports raw passage data; only the world rule book changes roads and tracks.</summary>
        internal Action<TrafficPassage> Passage;
        /// <summary>Truck physics and road load every vehicle uses (the world's tuning).</summary>
        internal TruckSpec Spec = TruckSpec.Default;
        internal Vehicle SpawnLogistics(int[] route, int[] sources, int mill)
        {
            var result = new WorkResult<Vehicle>();
            SimulationWork.Complete(SpawnFleetWork(route, sources, mill, false, result));
            return result.Value;
        }

        internal Vehicle SpawnTransit(int[] route)
        {
            var result = new WorkResult<Vehicle>();
            SimulationWork.Complete(SpawnFleetWork(route, null, -1, true, result));
            return result.Value;
        }

        internal IEnumerable<int> ReplaceRouteWork(Vehicle vehicle, int[] path, double position)
        {
            var geometry = new WorkResult<VehicleRoadRoute>();
            foreach (int unit in GeometryWork(path, geometry)) yield return unit;
            vehicle.ReplaceRoute(path, geometry.Value, position);
        }

        private IEnumerable<int> GeometryWork(int[] route, WorkResult<VehicleRoadRoute> geometry)
        {
            if (RoadRouteWorkFactory != null) {
                foreach (int unit in RoadRouteWorkFactory(route, geometry)) yield return unit;
            } else geometry.Value = RoadRouteFactory?.Invoke(route);
        }

        internal IEnumerable<int> SpawnFleetWork(int[] route, int[] sources, int mill, bool transit, WorkResult<Vehicle> result, RigidTruck rigid = null)
        {
            var geometry = new WorkResult<VehicleRoadRoute>();
            foreach (int unit in GeometryWork(route, geometry)) yield return unit;
            var vehicle = new Vehicle(nextId++, route, 1.5, rigid?.Capacity ?? Vehicle.StandardCapacity, geometry.Value, UseRoadPhysics, stationary: true) { Transit = transit, SpecSource = this, Rigid = rigid };
            if (!transit) {
                vehicle.SourceTiles = (int[])sources.Clone(); vehicle.SawmillTileId = mill; vehicle.CargoStopsEnabled = true;
                vehicle.TransportState = VehicleTransportState.Loading; vehicle.Hold();
            }
            AddVehicle(vehicle); result.Value = vehicle;
        }
        internal void Remove(Vehicle vehicle) { if (Contains(vehicle)) { membership.Remove(vehicle.Id); vehicles.Remove(vehicle); MembershipVersion++; } }
        internal bool Contains(Vehicle vehicle) => vehicle != null && membership.GetValueOrDefault(vehicle.Id) == vehicle;
        internal Vehicle Find(int id) => membership.GetValueOrDefault(id);

        public VehicleSystem(TimberCargoSystem timberCargo = null, Func<int[], VehicleRoadRoute> roadRouteFactory = null)
        {
            this.timberCargo = timberCargo ?? new TimberCargoSystem();
            RoadRouteFactory = roadRouteFactory;
        }

        public IReadOnlyList<Vehicle> Vehicles => vehicles;
        public int Count => vehicles.Count;

        public Vehicle Spawn(int[] route, double speedTilesPerSecond = 1.5)
        {
            Vehicle vehicle = new Vehicle(nextId++, route, speedTilesPerSecond,
                roadRoute: RoadRouteFactory?.Invoke(route), roadPhysics: UseRoadPhysics) { SpecSource = this };
            vehicle.CargoStopsEnabled = UseCargoStops && vehicle.RoadRoute != null && UseRoadPhysics;
            float initialCargo = timberCargo.Load(vehicle.CargoCapacity);
            if (vehicle.CargoStopsEnabled) vehicle.BeginLoading(initialCargo);
            else vehicle.Load(initialCargo);
            AddVehicle(vehicle);
            return vehicle;
        }

        public void Update(double deltaSeconds) => SimulationWork.Complete(UpdateWork(deltaSeconds));
        public IEnumerable<int> UpdateWork(double deltaSeconds)
        {
            if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            deltaSeconds *= TimeScale;
            if (!sharedPrepared || sharedVersion != Terrain?.NavigationVersion) PrepareSharedRoad();
            if (UseRoadPhysics && (vehicles.Count > 1 || vehicles.Count == 1 && (vehicles[0].FleetOwner?.Target?.Capacity > 0 || ForwarderAt != null || Machines != null || CrossingClosed != null))) {
                foreach (int unit in PlanTraffic(deltaSeconds)) yield return unit;
            } else foreach (var vehicle in vehicles) vehicle.BeginTrafficStep();
            sharedPrepared = false;
            for (int i = 0; i < vehicles.Count; i++)
            {
                yield return 1;
                Vehicle vehicle = vehicles[i];
                // A tick runs in several substeps; drawing interpolates across the whole tick, not just the last substep.
                double before = vehicle.RoutePosition;
                var previousRig = vehicle.Kinematics;
                var rigBefore = previousRig?.CapturePresentation();
                UpdateVehicle(vehicle, deltaSeconds);
                if (vehicle.SteeringBlockedReason != null && Terrain != null && !vehicle.Broken && !vehicle.RouteBlocked) {
                    foreach (int unit in vehicle.PlanCorrection(Terrain)) yield return unit;
                    if (Settling(vehicle)) vehicle.SettleOnLane(deltaSeconds);
                }
                if (Terrain != null && vehicle.Kinematics is { } rig) {
                    var start = rig == previousRig ? rigBefore.Units[0] : rig.Units[0];
                    rig.UpdateSuspension(Terrain, start, deltaSeconds, vehicle.Spec.EmptyMass, vehicle.Mass, GroundTrafficability, .65);
                }
                vehicle.DetourCooldown = Math.Max(0, vehicle.DetourCooldown - deltaSeconds);
                if (vehicle.Passing is {} pass && vehicle.RoutePosition >= pass.Centre + PassingMove.HalfLength)
                    vehicle.Passing = null;
                vehicle.TrafficWait = (vehicle.TrafficReason ?? vehicle.SteeringBlockedReason) != null && vehicle.RoutePosition <= before + 1e-5
                    ? vehicle.TrafficWait + deltaSeconds : 0;
                ObserveRoadDelay(vehicle, before, deltaSeconds);
                if (rigBefore != null && previousRig == vehicle.Kinematics) vehicle.PreviousRigPose = rigBefore;
                vehicle.PreviousRoutePosition = Math.Min(before, vehicle.RoutePosition);
            }
            SmoothRoadDelays(deltaSeconds);
        }

        // shortcut: one time for every load at every stand, make it a rule when loading needs balancing.
        internal const double FreightTransferSeconds = 16;

        // Until it stands on its lane again: driving off half way, it would leave the road once more.
        private static bool Settling(Vehicle v) => v.SteeringBlockedReason != null && v.Correction == null && v.TrafficWait > KnotSeconds;

        private void UpdateVehicle(Vehicle vehicle, double deltaSeconds)
        {
            {
                vehicle.RoadState = RoadState; vehicle.Passage = Passage;
                if (vehicle.Freight != null && vehicle.LocalCargo) { vehicle.AdvanceTransfer(deltaSeconds, FreightTransferSeconds); return; }
                if (vehicle.FleetOwner?.Parking == true) { vehicle.Hold(); return; }
                if(vehicle.RouteBlocked || vehicle.DockQueued || vehicle.Broken || Settling(vehicle) || BehaviorPause?.Invoke(vehicle)==true){vehicle.Hold();return;}
                if (vehicle.AtDepotGate && vehicle.TrafficLimit > 0 && vehicle.FleetOwner?.Home is {} depot) {
                    bool align = vehicle.RoadRoute != null && TruckBay?.Invoke(vehicle.FleetOwner) is {} bay &&
                        Depot.RequiresReverse(vehicle, bay.Centre, bay.Yaw, bay.Tile);
                    if (!depot.Manoeuvre(deltaSeconds, false, truck: vehicle.FleetOwner, align: align)) {
                        vehicle.Hold();
                        return;
                    }
                }
                if (vehicle.Freight != null && vehicle.RoutePosition == 0 && !vehicle.TransitArrived &&
                    vehicles.Exists(other => other.Id < vehicle.Id && other.Freight != null && other.Route[0] == vehicle.Route[0]
                        && other.RoutePosition < 1 && !other.TransitArrived && !(other.LeavesStand && other.DockQueued))) {   // that one stands off the lane and lets this one go
                    vehicle.Hold();
                    return;
                }
                if(vehicle.Transit){
                    if(!vehicle.TransitArrived){if (vehicle.Route.Length > 1) vehicle.Update(deltaSeconds);if(vehicle.RoutePosition>=vehicle.Route.Length-1-1e-6){vehicle.TransitArrived=true;vehicle.Hold();}}
                    else vehicle.Hold();
                    return;
                }
                if(vehicle.LocalCargo){UpdateLogistics(vehicle,deltaSeconds);return;}
                if (!vehicle.CargoStopsEnabled)
                {
                    vehicle.Update(deltaSeconds); ProcessRouteEndpoints(vehicle);
                    return;
                }
                double remaining = deltaSeconds;
                while (remaining > 0)
                {
                    double dt = Math.Min(remaining, 1.0 / 30); remaining -= dt;
                    switch (vehicle.TransportState)
                    {
                        case VehicleTransportState.Waiting:
                            vehicle.Hold();
                            if (timberCargo.Available > 0) vehicle.BeginLoading(timberCargo.Load(vehicle.CargoCapacity));
                            break;
                        case VehicleTransportState.Loading:
                            if (vehicle.AdvanceTransfer(dt, TransferRule(vehicle, "transfer.duration", dt))) vehicle.TransportState = VehicleTransportState.Hauling;
                            break;
                        case VehicleTransportState.Unloading:
                            if (vehicle.AdvanceTransfer(dt, TransferRule(vehicle, "transfer.duration", dt)))
                            {
                                timberCargo.Deliver(vehicle.Unload());
                                vehicle.TransportState = VehicleTransportState.Returning;
                            }
                            break;
                        default:
                            vehicle.Update(dt); ProcessRouteEndpoints(vehicle);
                            break;
                    }
                }
            }
        }

        private void UpdateLogistics(Vehicle vehicle,double seconds)
        {
            while(seconds>1e-9){double dt=Math.Min(seconds,1.0/30);seconds-=dt;
                if (BehaviorPause?.Invoke(vehicle) == true) { vehicle.Hold(); return; }
                switch(vehicle.TransportState){
                    case VehicleTransportState.Waiting:
                    case VehicleTransportState.Loading:
                        vehicle.Hold();
                        if (BehaviorDepart?.Invoke(vehicle) == true && vehicle.CargoAmount > 0) { vehicle.TransportState = VehicleTransportState.Hauling; break; }
                        float request = Math.Min(vehicle.CargoCapacity-vehicle.CargoAmount, (float)TransferRule(vehicle, "loading.amount", dt));
                        float amount=SourceLoader?.Invoke(vehicle,request)??0;
                        vehicle.Load(amount);
                        bool depart = TransferRule(vehicle, "loading.depart", dt, request, amount) >= .5;
                        if (vehicle.CargoAmount > 0 && depart) {
                            vehicle.TransportState = VehicleTransportState.Hauling;
                            if (vehicle.FleetOwner != null) { vehicle.FleetOwner.PlannedLoad = 0; return; }
                        }
                        else vehicle.TransportState=amount>0?VehicleTransportState.Loading:VehicleTransportState.Waiting;
                        break;
                    case VehicleTransportState.Unloading:
                        vehicle.Hold();float delivered=vehicle.TakeCargo((float)TransferRule(vehicle, "unloading.amount", dt));
                        DestinationReceiver?.Invoke(vehicle,delivered);
                        if (!CountsDestinationReceipts) timberCargo.Deliver(delivered);
                        // A landing filled to the brim leaves a rounding crumb: the truck keeps it and clears the bay.
                        if (vehicle.CargoAmount <= .0001f) {
                            vehicle.TransportState = VehicleTransportState.Returning;
                            if (vehicle.FleetOwner != null) return;
                        }
                        break;
                    default:
                        if (vehicle.Route.Length == 1) {
                            vehicle.Hold(); vehicle.TransportState = vehicle.TransportState == VehicleTransportState.Hauling
                                ? VehicleTransportState.Unloading : VehicleTransportState.Loading;
                            break;
                        }
                        bool turning = vehicle.Kinematics?.Turning == true;
                        vehicle.Update(dt);
                        if (turning && vehicle.Kinematics?.Turning != true) return;
                        int last=vehicle.Route.Length-1;
                        long before=(long)Math.Floor(vehicle.PreviousRoutePosition/last),after=(long)Math.Floor(vehicle.RoutePosition/last);
                        if (after > before) {
                            vehicle.Hold();
                            vehicle.TransportState = (after & 1) == 1 ? VehicleTransportState.Unloading : VehicleTransportState.Loading;
                            if (vehicle.FleetOwner != null) return;
                        }
                        break;
                }
            }
        }

        private void ProcessRouteEndpoints(Vehicle vehicle)
        {
            int last = vehicle.Route.Length - 1;
            long previousBoundary = (long)Math.Floor(vehicle.PreviousRoutePosition / last);
            long currentBoundary = (long)Math.Floor(vehicle.RoutePosition / last);
            for (long boundary = previousBoundary + 1; boundary <= currentBoundary; boundary++)
            {
                if (vehicle.CargoStopsEnabled)
                {
                    if ((boundary & 1L) != 0L) vehicle.BeginUnloading();
                    else vehicle.BeginLoading(timberCargo.Load(vehicle.CargoCapacity - vehicle.CargoAmount));
                }
                else if ((boundary & 1L) != 0L) timberCargo.Deliver(vehicle.Unload());
                else vehicle.Load(timberCargo.Load(vehicle.CargoCapacity - vehicle.CargoAmount));
            }
        }

        public void Clear()
        {
            vehicles.Clear();
            membership.Clear(); MembershipVersion++;
            nextId = 1;
        }

        internal IEnumerable<int> RemoveInvalidRoutesWork(Func<int, bool> isNetworkTile)
        {
            // Stable compaction preserves cargo accounting and fleet iteration order.
            int keep = 0, count = vehicles.Count;
            for (int i = 0; i < count; i++) {
                var vehicle = vehicles[i];
                bool valid = true;
                for (int r = 0; r < vehicle.Route.Length; r++) {
                    yield return 1;
                    if (!isNetworkTile(vehicle.Route[r]) || r > 0 && AreConnected?.Invoke(vehicle.Route[r - 1], vehicle.Route[r]) == false) { valid = false; break; }
                }
                if (vehicle.LocalCargo || vehicle.Transit) {
                    vehicle.RouteBlocked = !valid;
                    if (!valid) vehicle.Hold();
                } else if (!valid) {
                    timberCargo.AddHarvested(vehicle.Unload());
                    membership.Remove(vehicle.Id); MembershipVersion++;
                    continue;
                }
                vehicles[keep++] = vehicle;
            }
            if (keep < count) vehicles.RemoveRange(keep, count - keep);
        }

        public int RemoveInvalidRoutes(Func<int, bool> isRoadTile)
        {
            ArgumentNullException.ThrowIfNull(isRoadTile);
            int before = Count;
            SimulationWork.Complete(RemoveInvalidRoutesWork(isRoadTile));
            return before - Count;
        }
    }
}
