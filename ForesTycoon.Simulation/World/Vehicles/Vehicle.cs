using System;
using System.Collections.Generic;

namespace ForesTycoon
{
    enum VehicleTransportState { Waiting, Loading, Hauling, Unloading, Returning }

    internal readonly record struct LeaderSample(int Id, double Gap, double Speed, double DesiredGap);

    sealed partial class Vehicle
    {
        internal const int StandardCapacity = 25;
        internal IndustryFreight Freight;
        internal ulong? FreightNavigationVersion;
        internal GameplayProgram FreightRules;
        /// <summary>A freight lorry that has done its work at a plant's stand, like a log truck in its bay: until its way is clear it stands off the lane.</summary>
        internal bool LeavesStand => Freight is { Leg: FreightLeg.Leave } && SpecSource?.Terrain?.IsLaneTile(Route[0]) == true;
        /// <summary>A contract lorry on its way to a stand of a receiving lane, where it will load or unload.</summary>
        internal bool HeadsForStand => Freight is { Leg: not FreightLeg.Leave } && SpecSource?.Terrain?.IsLaneTile(Route[^1]) == true;
        public Vehicle(int id, int[] route, double speedTilesPerSecond, float cargoCapacity = StandardCapacity,
            VehicleRoadRoute roadRoute = null, bool roadPhysics = true, bool stationary = false)
        {
            if (route == null || route.Length < (stationary ? 1 : 2)) throw new ArgumentException("A vehicle route needs at least two tiles.", nameof(route));
            if (!double.IsFinite(speedTilesPerSecond) || speedTilesPerSecond <= 0.0) throw new ArgumentOutOfRangeException(nameof(speedTilesPerSecond));
            if (!float.IsFinite(cargoCapacity) || cargoCapacity <= 0f) throw new ArgumentOutOfRangeException(nameof(cargoCapacity));
            if (roadRoute != null && roadRoute.Last != route.Length - 1) throw new ArgumentException("Road geometry does not match the route.", nameof(roadRoute));
            Id = id;
            Route = (int[])route.Clone();
            SpeedTilesPerSecond = speedTilesPerSecond;
            CargoCapacity = cargoCapacity;
            RoadRoute = roadRoute;
            useRoadPhysics = roadPhysics && roadRoute != null;
            CurrentSpeed = useRoadPhysics ? 0 : speedTilesPerSecond;
        }

        private readonly bool useRoadPhysics;
        public VehicleRoadRoute RoadRoute { get; private set; }
        public double CurrentSpeed { get; private set; }
        private TruckSpec spec = TruckSpec.Default;
        internal VehicleSystem SpecSource { get; set; }
        internal FleetTruck FleetOwner { get; set; }
        internal double DrivingSpeed => FleetOwner?.Manoeuvring == true
            ? Broken || DockQueued || RouteBlocked || YardBlocked ? 0 : FleetOwner.Home.Move.Speed
            : CurrentSpeed;
        internal TruckSpec Spec {
            get {
                var fleet = SpecSource?.Spec ?? spec;
                if (rigid == null) return fleet;
                if (fitted.Fleet != fleet) fitted = (fleet, rigid.Fit(fleet));
                return fitted.Own;
            }
            set => spec = value;
        }
        private RigidTruck rigid;
        private (TruckSpec Fleet, TruckSpec Own) fitted;
        /// <summary>Set for a truck without a trailer, which has a body and axles of its own.</summary>
        internal RigidTruck Rigid { get => rigid; set { rigid = value; if (value != null) SavedBody = value.Body; } }
        internal Func<int, (RoadSurface Surface, float Condition)> RoadState;
        internal Action<TrafficPassage> Passage;
        /// <summary>Wear of the road under the truck (0 new … 1 ruined): it slows the truck and shakes it.</summary>
        public float RoadDamage { get; private set; }
        private int wornTile = -1;
        internal RigPathFollower SteeringDriver;
        internal VehicleKinematics Kinematics => SteeringDriver?.Rig;
        internal string SteeringBlockedReason => SteeringDriver?.BlockedReason;
        internal RigState PreviousRigPose;
        internal RigPresentation Presentation = new();
        /// <summary>Diesel burnt so far, litres.</summary>
        public double FuelUsed { get; private set; }
        /// <summary>Distance driven so far, metres.</summary>
        public double Distance { get; private set; }
        /// <summary>Gross mass: truck plus timber, kg.</summary>
        internal float Mass => VehicleDynamics.Mass(Spec, CargoAmount);
        /// <summary>Average consumption, litres per 100 km (0 before the first kilometre).</summary>
        public double FuelPer100Km => Distance > 1000 ? FuelUsed / Distance * 100000 : 0;
        /// <summary>Metres of road per tile of route position.</summary>
        internal double MetresPerTile => RoadRoute == null ? 1 : RoadRoute.TileLength / Engine.WorldScale.MetresToWorld;

        public int Id { get; }
        public int[] Route { get; private set; }
        public double SpeedTilesPerSecond { get; }
        public double PreviousRoutePosition { get; internal set; }
        public double RoutePosition { get; private set; }
        public float CargoCapacity { get; }
        public float CargoAmount { get; private set; }
        /// <summary>Mean trunk diameter of the logs on board, metres; 0 when unknown. Only drawn.</summary>
        internal float LogDiameter;
        public float CargoFill => CargoAmount / CargoCapacity;
        internal bool CargoStopsEnabled;
        internal int[] SourceTiles;
        internal int SawmillTileId=-1;
        internal bool LocalCargo=>SourceTiles!=null;
        internal bool RouteBlocked;
        internal double TrafficLimit = double.PositiveInfinity;
        internal double TrafficWait;
        internal double SqueezeUntil;   // route position up to which it drives past machines that block it, and the trucks
        internal readonly HashSet<int> SqueezePast = new();
        internal int WaitsFor = -1;     // the truck that held it in the last step, and whether it stood in line behind it
        internal bool WaitsInLine, StandsInLine;
        internal string HeldFor;
        internal double DetourCooldown;
        internal int RouteChanges;
        internal PassingMove Passing;
        internal int TrafficTile = -1, BlockingVehicle = -1, Ahead = -1;
        internal string TrafficReason;
        internal LeaderSample? Leader;
        internal (double Front, double Rear)? TrafficExtents;
        private double followingSeconds, followingStart;
        internal bool DockQueued;
        /// <summary>Whether it was kept in its bay in the last step. Whoever is on the road goes first: it may be what is in the way.</summary>
        internal bool DepartureHeld;
        // A departure has a route before it has physically entered the road.
        // A contract lorry that starts at a stand is there already, any other one comes in at a gate.
        internal bool AtDepotGate => (FleetOwner?.Phase == TruckPhase.ToWork || Freight != null && SpecSource?.Terrain?.IsLaneTile(Route[0]) != true) && Transit && !TransitArrived && RoutePosition == 0;
        internal bool RoadDelay => TrafficWait >= 5 && Passing == null && TrafficTile >= 0 && !DockQueued &&
            (!LocalCargo || TrafficTile != Route[0] && TrafficTile != Route[^1]);

        private TrafficView? shownTraffic;
        private TrafficView LiveTraffic => new(TrafficReason, TrafficTile, TrafficWait, DockQueued, YardBlocked, RoadDelay);
        /// <summary>The traffic state of the last complete tick: the only one drawing and the panels may read.</summary>
        internal TrafficView Traffic => shownTraffic ?? LiveTraffic;
        // Time already waited in the yard is no road delay: the label flashed up just as the truck pulled out.
        private double yardWait;
        internal void PublishTraffic()
        {
            if (DockQueued || AtDepotGate) yardWait = TrafficWait;
            else if (TrafficWait < yardWait) yardWait = 0;
            shownTraffic = LiveTraffic with { RoadDelay = RoadDelay && TrafficWait - yardWait >= 5 };
        }

        internal void BeginTrafficStep()
        {
            DepartureHeld = DockQueued && TrafficReason != null;
            TrafficLimit = double.PositiveInfinity;
            (WaitsFor, WaitsInLine, HeldFor) = (Ahead, StandsInLine, TrafficReason);
            TrafficTile = BlockingVehicle = Ahead = -1;
            TrafficReason = null;
            Leader = null;
            TrafficExtents = null;
            reachRadius = null;
            followingStart = RoutePosition;
            followingSeconds = 0;
            DockQueued = YardBlocked = false;
        }
        /// <summary>A one-way drive (depot → landing, back home): no loading stops, it just arrives.</summary>
        internal bool Transit;
        internal bool TransitArrived;
        /// <summary>Broken down: it stands still until repaired.</summary>
        internal bool Broken;
        private VehicleTransportState transportState = VehicleTransportState.Hauling;
        internal float UnloadFill { get; private set; }
        public VehicleTransportState TransportState {
            get => transportState;
            internal set {
                if (value == VehicleTransportState.Unloading && transportState != value) UnloadFill = CargoFill;
                transportState = value;
            }
        }
        public float TransferProgress { get; private set; }
        public float VisualCargoFill => LocalCargo && Freight == null?CargoFill:TransportState == VehicleTransportState.Loading ? CargoFill * TransferProgress :
            TransportState == VehicleTransportState.Unloading ? CargoFill * (1 - TransferProgress) : CargoFill;
        internal void Hold()
        {
            PreviousRoutePosition = RoutePosition;
            CurrentSpeed = 0;
        }

        internal void ReplaceRoute(int[] route, VehicleRoadRoute geometry, double position)
        {
            if (route == null || route.Length < (LocalCargo || Transit ? 1 : 2) || geometry != null && geometry.Last != route.Length - 1)
                throw new ArgumentException("Replacement route geometry does not match.");
            bool inBay = LocalCargo && RoutePosition % Math.Max(1, Route.Length - 1) == 0;
            long leg = (long)Math.Floor(position / Math.Max(1, route.Length - 1));
            // One that is turning round goes on with it when it still leaves the same way: across the road it could not start again.
            bool turns = inBay && Kinematics?.Turning == true && WayOut(Route, RoutePosition) == WayOut(route, position);
            Route = route; RoadRoute = geometry;
            Passing = null; Correction = null; failedOn = null;
            // Another leg number makes a rig in its bay turn to the new way out before it departs.
            if (turns) SteeringDriver.KeepTurning(leg); else SteeringDriver?.NewLeg(leg + (inBay ? 1 : 0));
            RoutePosition = PreviousRoutePosition = position;
            RouteBlocked = false; wornTile = -1; Hold();
        }
        private static int WayOut(int[] route, double position)
        {
            if (route.Length < 2) return -1;
            int at = (int)Math.Round(VehicleRoadRoute.Directed(position, route.Length - 1, out int sign));
            return route[Math.Clamp(at + sign, 0, route.Length - 1)];
        }
        internal void BeginLoading(float amount)
        {
            Load(amount); TransferProgress = 0;
            TransportState = amount > 0 ? VehicleTransportState.Loading : VehicleTransportState.Waiting;
            Hold();
        }
        internal void BeginUnloading()
        {
            TransferProgress = 0;
            TransportState = VehicleTransportState.Unloading;
            Hold();
        }
        /// <summary>The contract lorry has stopped at a stand and is loaded or unloaded there; <see cref="DriveOn"/> ends it.</summary>
        internal void StandAt(VehicleTransportState state)
        {
            SourceTiles = [Route[0]]; SawmillTileId = Freight.Mill; CargoStopsEnabled = true;
            Transit = TransitArrived = false;
            TransferProgress = 0; TransportState = state;
            // One that starts its round here has not steered yet, and the others have to see it.
            if (SteeringDriver == null && Spec.Geometry != null && RoadRoute != null) EnsureSteeringDriver();
            Hold();
        }
        internal void DriveOn(VehicleTransportState state)
        {
            SourceTiles = null; SawmillTileId = -1; CargoStopsEnabled = false;
            Transit = true; TransitArrived = false; TransportState = state;
        }
        internal bool AdvanceTransfer(double delta, double duration)
        {
            Hold();
            TransferProgress = Math.Min(1, TransferProgress + (float)(delta / duration));
            return TransferProgress >= 1;
        }

        internal void Load(float amount)
        {
            if (!float.IsFinite(amount) || amount < 0f || CargoAmount + amount > CargoCapacity + 0.0001f)
                throw new ArgumentOutOfRangeException(nameof(amount));
            CargoAmount = Math.Min(CargoCapacity, CargoAmount + amount);
        }

        internal float Unload()
        {
            float amount = CargoAmount;
            CargoAmount = 0f;
            return amount;
        }
        internal float TakeCargo(float requested)
        {
            // Credit the change in the stored load, including the rounding of each partial transfer.
            float before = CargoAmount;
            CargoAmount = Math.Max(0, before - requested);
            return before - CargoAmount;
        }

        public void Update(double deltaSeconds)
        {
            if (RoadRoute == null || Spec.Geometry == null || Route.Length < 2) { UpdateLongitudinal(deltaSeconds); return; }
            if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            if (TrafficLimit <= RoutePosition + 1e-5) { Hold(); return; }
            TrafficExtents = null; // The rig bends as it moves, and service cars measure it before the next traffic step.
            double before = RoutePosition, distanceBefore = Distance;
            EnsureSteeringDriver();
            var model = BodyGeometry;
            Kinematics.WheelFit = model.Articulated
                ? model.Fit(Spec.ModelBinding ?? GameTuning.Default.Truck.ModelBinding, model.RoadScale, model.WheelTrack, model.WheelRadius)
                : null;
            PreviousRigPose = Kinematics.CapturePresentation();
            if (Correction != null && SpecSource?.Terrain is { } map) { CorrectPose(map, deltaSeconds); return; }
            UpdateLongitudinal(deltaSeconds);
            double planned = RoutePosition;
            RoutePosition = before; // Guide samples must use the current leg even at its final point.
            double end = (Math.Floor(before / (Route.Length - 1)) + 1) * (Route.Length - 1);
            RoutePosition = SteeringDriver.Advance(GuidePoint, before, end, MetresPerTile,
                (planned - before) * MetresPerTile, deltaSeconds, TrafficLimit, apron: TurnApron(before));
            PreviousRoutePosition = before;
            Distance = distanceBefore + SteeringDriver.TravelledDistance;
            // The steering solver receives the mean speed for the distance travelled.
            // Carrying it into the next braking step would halve the deceleration.
            double applied = SteeringDriver.AppliedSpeed / MetresPerTile;
            if (SteeringBlockedReason != null || RoutePosition == end || RoutePosition >= TrafficLimit - 1e-5)
                CurrentSpeed = 0;
            else if (TrafficLimit < end)
                CurrentSpeed = Math.Min(CurrentSpeed, applied);
            else CurrentSpeed = applied;
        }

        // A dead-end uses its own turning head. Only a through bay
        // has two alternative roadside loops, as in ProtectTurn.
        private TerrainMap TurnApron(double position)
        {
            if (!LocalCargo || SpecSource == null || position % (Route.Length - 1) != 0) return null;
            int dock = (int)VehicleRoadRoute.Directed(position, Route.Length - 1, out _);
            return SpecSource.ThroughBay(Route[dock]) ? SpecSource.Terrain : null;
        }

        internal PlanPoint GuidePoint(double position)
        {
            double directed = VehicleRoadRoute.Directed(position, RoadRoute.Last, out _);
            var p = LocalCargo || Transit
                ? RoadRoute.LaneSample(directed, (long)(RoutePosition / RoadRoute.Last), AsideAt(position), Meeting,
                    (SteeringDriver?.CornerRadius ?? Spec.Geometry?.CornerRadius ?? 0) * Engine.WorldScale.MetresToWorld,
                    SteeringDriver?.BendSwing ?? 0)
                : RoadRoute.Sample(directed);
            return new(p.X / Engine.WorldScale.MetresToWorld, p.Y / Engine.WorldScale.MetresToWorld);
        }
        /// <summary>The way round a forest machine standing in the lane. Decided anew in every tick, so it is not saved.</summary>
        internal PassingMove Aside;
        /// <summary>How far other traffic nearby has moved the truck from the middle of a single lane to its own side, 0..1. Decided anew in every tick, so it is not saved.</summary>
        internal double Meeting;
        private double AsideAt(double position) => Math.Max(Passing?.Offset(position) ?? 0, Aside?.Offset(position) ?? 0);

        /// <summary>The middle of the truck's body <paramref name="behind"/> tiles behind its reference axle, metres.</summary>
        internal PlanPoint BodyPoint(double behind)
        {
            var p = RoadRoute.LaneBehind(RoutePosition, behind, AsideAt(RoutePosition - behind), Meeting);
            return new(p.X / Engine.WorldScale.MetresToWorld, p.Y / Engine.WorldScale.MetresToWorld);
        }

        // Sample from bumper to tail along the lane for a machine deciding whether to yield.
        internal PlanPoint BodySample(double fraction)
        {
            var model = BodyGeometry;
            float tail = model.Articulated ? model.Trailer.Min.X : model.Cab.Min.X;
            double x = model.Cab.Max.X + fraction * (tail - model.Cab.Max.X);
            return BodyPoint((model.Rear - x) * model.RoadScale / RoadRoute.TileLength);
        }

        /// <summary>The same on its plain lane, without any swing.</summary>
        internal PlanPoint LanePoint(double behind)
        {
            var p = RoadRoute.LaneBehind(RoutePosition, behind, meeting: Meeting);
            return new(p.X / Engine.WorldScale.MetresToWorld, p.Y / Engine.WorldScale.MetresToWorld);
        }

        /// <summary>The surface and wear under the truck, for its body motion.</summary>
        internal float RoadShake => Shake(roadSurface, RoadDamage);
        internal static float Shake(RoadSurface surface, float damage) => Math.Clamp(
            (surface switch { ForesTycoon.RoadSurface.Asphalt => 0, ForesTycoon.RoadSurface.Dirt => .35f, _ => .12f }) + damage * .65f, 0, 1);
        private RoadSurface roadSurface = ForesTycoon.RoadSurface.Gravel;
        private void EnsureSteeringDriver()
        {
            long leg = (long)Math.Floor(RoutePosition / (Route.Length - 1));
            if (SteeringDriver != null && SteeringDriver.Leg == leg) return;
            if (SteeringDriver != null) { SteeringDriver.NewLeg(leg); return; }
            SteeringDriver = new(Straight());
            SteeringDriver.NewLeg(leg);
        }
        /// <summary>The rig in line with its lane, as it stands before its first metre.</summary>
        internal VehicleKinematics Straight()
        {
            double d = VehicleRoadRoute.Directed(RoutePosition, RoadRoute.Last, out int sign);
            var a = RoadRoute.Sample(d - sign * .001); var b = RoadRoute.Sample(d + sign * .001);
            return new VehicleKinematics(Spec.Geometry, GuidePoint(RoutePosition), Math.Atan2(b.Y - a.Y, b.X - a.X));
        }

        private void UpdateLongitudinal(double deltaSeconds)
        {
            if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            PreviousRoutePosition = RoutePosition;
            if (Route.Length == 1) { Hold(); return; }
            if (!useRoadPhysics)
            {
                double travel = SpeedTilesPerSecond * deltaSeconds;
                if (CargoStopsEnabled || Transit) {
                    double last = Route.Length - 1;
                    double boundary = (Math.Floor(RoutePosition / last) + 1) * last;
                    RoutePosition = Math.Min(boundary, RoutePosition + travel);
                } else RoutePosition += travel;
                return;
            }
            // Bounded integration steps keep acceleration stable at different tick rates.
            while (deltaSeconds > 0)
            {
                double dt = Math.Min(deltaSeconds, 1.0 / 30);
                deltaSeconds -= dt;
                double last = Route.Length - 1;
                double boundary = (Math.Floor(RoutePosition / last) + 1) * last;
                double remaining = Math.Min(boundary, TrafficLimit) - RoutePosition;
                if (remaining <= 1e-5) { CurrentSpeed = 0; break; }
                // Physical dynamics in metres: tractive force against rolling, grade and air resistance.
                double metres = MetresPerTile;
                var (surface, damage) = RoadUnderTruck();
                // A worn road is driven slower and rolls heavier: potholes add to the geometric roughness.
                double target = Spec.Responses.Evaluate(ForesTycoon.Rules.VehicleResponse.TargetSpeed,
                    [RoadRoute.TargetSpeed(RoutePosition, SpeedTilesPerSecond, CargoFill, Spec.Responses) * VehicleDynamics.SurfacePace(surface), damage, Spec.Braking, metres, remaining]);
                float grip = surface == RoadSurface.Dirt ? 1 - (float)(Kinematics?.DriveSlip ?? 0) : 1;
                target *= grip;
                double before = CurrentSpeed;
                double speedMetres = before * metres, targetMetres = RoadRoute.BendLimit(RoutePosition, target * metres, Spec);
                if (TrafficLimit < boundary) {
                    // Evaluate the traffic stop at the end of this substep.
                    targetMetres = Math.Min(targetMetres, Engine.RouteMotion.SpeedFor(0, remaining * metres - speedMetres * dt,
                        Math.Min(Spec.Braking, Spec.ComfortableBraking)));
                }
                if (Leader is { } lead && lead.Id == BlockingVehicle) {
                    double gap = lead.Gap + lead.Speed * followingSeconds - (RoutePosition - followingStart) * metres;
                    targetMetres = VehicleDynamics.FollowingTarget(Spec, speedMetres, targetMetres, gap, lead.Speed, dt);
                    followingSeconds += dt;
                }
                var (speed, fuel) = VehicleDynamics.Step(Spec, Mass, (float)speedMetres, (float)targetMetres,
                    RoadRoute.Grade(RoutePosition), surface, Math.Max(RoadRoute.Roughness(RoutePosition, 1f), damage), (float)dt, grip);
                CurrentSpeed = speed / metres;
                FuelUsed += fuel;
                double travel = (before + CurrentSpeed) * 0.5 * dt;
                Distance += Math.Min(travel, remaining) * metres;
                if (travel >= remaining || remaining < 0.001)
                {
                    RoutePosition = Math.Min(boundary, TrafficLimit);
                    CurrentSpeed = 0;
                    break; // Loading/unloading occurs at this boundary before restarting.
                }
                RoutePosition += travel;
            }
        }

        private (RoadSurface Surface, float Damage) RoadUnderTruck()
        {
            GetSegment(RoutePosition, out int from, out int to, out float amount);
            int tile = amount < 0.5f ? from : to;
            if (tile != wornTile)
            {
                // Each tile entered is one pass: heavier trucks wear the road more.
                if (wornTile >= 0) Passage?.Invoke(new(tile, TrafficVehicleKind.Truck, Id, Mass, CargoFill));
                wornTile = tile;
            }
            if (RoadState == null) { RoadDamage = 0; return (RoadRoute.Surface, 0); }
            var (surface, condition) = RoadState(tile);
            RoadDamage = Math.Clamp(1 - condition, 0, 1);
            roadSurface = surface;
            return (surface, RoadDamage);
        }

        public double InterpolatedRoutePosition(float alpha) =>
            PreviousRoutePosition + (RoutePosition - PreviousRoutePosition) * Math.Clamp(alpha, 0f, 1f);

        public void GetSegment(double position, out int fromTileId, out int toTileId, out float amount)
        {
            int last = Route.Length - 1;
            if (last == 0) { fromTileId = toTileId = Route[0]; amount = 0; return; }
            double cycleLength = last * 2.0;
            position = ((position % cycleLength) + cycleLength) % cycleLength;
            double directed = position <= last ? position : cycleLength - position;
            int from = Math.Min((int)Math.Floor(directed), last - 1);
            amount = (float)(directed - from);
            if (position > last) { fromTileId = Route[from + 1]; toTileId = Route[from]; amount = 1f - amount; }
            else { fromTileId = Route[from]; toTileId = Route[from + 1]; }
        }
    }
}
