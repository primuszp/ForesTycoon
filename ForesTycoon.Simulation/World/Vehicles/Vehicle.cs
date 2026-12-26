using System;

namespace ForesTycoon
{
    enum VehicleTransportState { Waiting, Loading, Hauling, Unloading, Returning }

    sealed partial class Vehicle
    {
        internal const int StandardCapacity = 25;
        internal IndustryFreight Freight;
        internal ulong? FreightNavigationVersion;
        internal GameplayProgram FreightRules;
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
        internal TruckSpec Spec { get => SpecSource?.Spec ?? spec; set => spec = value; }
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
        internal double DetourCooldown;
        internal int RouteChanges;
        internal PassingMove Passing;
        internal int TrafficTile = -1, BlockingVehicle = -1;
        internal string TrafficReason;
        internal bool DockQueued;
        // A departure has a route before it has physically entered the road.
        internal bool AtDepotGate => FleetOwner?.Phase == TruckPhase.ToWork && Transit && !TransitArrived && RoutePosition == 0;
        internal bool RoadDelay => TrafficWait >= 5 && Passing == null && TrafficTile >= 0 && !DockQueued &&
            (!LocalCargo || TrafficTile != Route[0] && TrafficTile != Route[^1]);

        internal void BeginTrafficStep()
        {
            TrafficLimit = double.PositiveInfinity;
            TrafficTile = BlockingVehicle = -1;
            TrafficReason = null;
            DockQueued = YardBlocked = false;
        }
        /// <summary>A one-way drive (depot → landing, back home): no loading stops, it just arrives.</summary>
        internal bool Transit;
        internal bool TransitArrived;
        /// <summary>Broken down: it stands still until repaired.</summary>
        internal bool Broken;
        public VehicleTransportState TransportState { get; internal set; } = VehicleTransportState.Hauling;
        public float TransferProgress { get; private set; }
        public float VisualCargoFill => LocalCargo?CargoFill:TransportState == VehicleTransportState.Loading ? CargoFill * TransferProgress :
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
            Route = route; RoadRoute = geometry;
            Passing = null;
            // Another leg number makes a rig in its bay turn to the new way out before it departs.
            SteeringDriver?.NewLeg((long)Math.Floor(position / Math.Max(1, route.Length - 1)) + (inBay ? 1 : 0));
            RoutePosition = PreviousRoutePosition = position;
            RouteBlocked = false; wornTile = -1; Hold();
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
            double before = RoutePosition, distanceBefore = Distance;
            EnsureSteeringDriver();
            PreviousRigPose = Kinematics.CapturePresentation();
            UpdateLongitudinal(deltaSeconds);
            double planned = RoutePosition;
            RoutePosition = before; // Guide samples must use the current leg even at its final point.
            double end = (Math.Floor(before / (Route.Length - 1)) + 1) * (Route.Length - 1);
            RoutePosition = SteeringDriver.Advance(GuidePoint, before, end, MetresPerTile,
                (planned - before) * MetresPerTile, deltaSeconds, TrafficLimit);
            PreviousRoutePosition = before;
            Distance = distanceBefore + SteeringDriver.TravelledDistance;
            CurrentSpeed = SteeringBlockedReason != null || RoutePosition == end || RoutePosition >= TrafficLimit - 1e-5 ? 0 : SteeringDriver.AppliedSpeed / MetresPerTile;
        }

        private PlanPoint GuidePoint(double position)
        {
            double directed = VehicleRoadRoute.Directed(position, RoadRoute.Last, out _);
            var p = LocalCargo || Transit ? RoadRoute.LaneSample(directed, (long)(RoutePosition / RoadRoute.Last), AsideAt(position), Meeting)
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
            var model = SpecSource?.TruckModel ?? TruckGeometry.Standard;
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

        /// <summary>Heading of a drawn trailer, world units long, whose axle rolls along the lane behind the truck.</summary>
        internal double TrailerYaw(double position, PlanPoint hitch, double length, double yaw)
        {
            // In reverse the trailer leads. A point behind the route now lies in front of the cab.
            if (RoadRoute == null || RoadRoute.Last == 0 || SteeringDriver?.Reversing == true) return yaw;
            double behind = length / RoadRoute.TileLength;
            PlanPoint way = default;
            for (int i = 0; i < 6; i++) {
                var p = RoadRoute.LaneBehind(position, behind, AsideAt(position - behind), Meeting);
                way = hitch - new PlanPoint(p.X, p.Y);
                behind = Math.Max(.1, behind + (length - way.Length) / RoadRoute.TileLength);
            }
            if (way.Length < 1e-6) return yaw;
            // The way a rig came to the start of its leg is unknown: there the simulated heading fades into the road's.
            double known = Math.Clamp(position % RoadRoute.Last / behind, 0, 1);
            return yaw + VehicleKinematics.Wrap(Math.Atan2(way.Y, way.X) - yaw) * known;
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
            if (SteeringDriver != null && !LocalCargo) { SteeringDriver.NewLeg(leg); return; }
            // A loading bay is a leg boundary. Start facing the outgoing road rather
            // than backing an articulated trailer through the entire return route.
            if (SteeringDriver != null) Presentation.Reset();
            double d = VehicleRoadRoute.Directed(RoutePosition, RoadRoute.Last, out int sign);
            var a = RoadRoute.Sample(d - sign * .001); var b = RoadRoute.Sample(d + sign * .001);
            SteeringDriver = new(new VehicleKinematics(Spec.Geometry, GuidePoint(RoutePosition), Math.Atan2(b.Y - a.Y, b.X - a.X)));
            SteeringDriver.NewLeg(leg);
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
                var (speed, fuel) = VehicleDynamics.Step(Spec, Mass, (float)(CurrentSpeed * metres), (float)(target * metres),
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
