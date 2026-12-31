using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;
using ForesTycoon.Effects;
using OpenTK.Mathematics;

namespace ForesTycoon.Editor;

internal enum TrialMotion { Curve, SCurve, Slope, Loading, Unloading, Felling, Switch, Meeting,
    Following, Braking, SingleTrack, PassingPlace, BlockedExit, MixedConvoy, Crossing, Breakdown, Parking, Bulk, Tank }

/// <summary>Rules compiled once for any number of trials: compiling takes far longer than running a trial.</summary>
internal sealed class MotionRules : IDisposable
{
    private readonly SimulationWorld compiled;
    internal GameTuning Tuning => compiled.Tuning;
    private TruckGeometry truck;
    internal TruckGeometry TruckModel {
        get {
            if (truck != null) return truck;
            using var model = VehicleRenderer.LoadModel(TruckParts.From(compiled.Presentation));
            return truck = model.Geometry;
        }
    }

    internal MotionRules(RuleProject project)
    {
        var rules = project.Clone(); rules.World = null;
        compiled = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 42), (_, _) => 4), EcologyTime.DefaultGameSecondsPerYear,
            SoilLandscapeDefinition.Default, ClimateDefinition.Default, deferRules: true);
        try { compiled.QueueRuleProject(rules); compiled.ExecutePendingCommands(); }
        catch { compiled.Dispose(); throw; }
    }

    internal SimulationWorld World(TerrainMap map, GameTuning tuning) => compiled.Restarted(map, tuning);
    public void Dispose() => compiled.Dispose();
}

/// <summary>
/// A small real estate where one machine shows one motion under the given rules. It runs the game's own simulation, so
/// what it shows is what the game does; going back in time runs the same steps again.
/// </summary>
internal sealed class MotionTrial : IDisposable
{
    internal const int Truck = 0, Forwarder = 1, Harvester = 2, FireEngine = 3, Train = 4, Car = 5, Skidder = 6, Dozer = 7, Tipper = 8;
    internal const double Step = 1d / 30, Longest = 60;
    /// <summary>A crew saws up a stem in more than a minute.</summary>
    internal static double LongestOf(int kind) => kind == Skidder ? 2 * Longest : Longest;
    // Tiles are u * 16 + v. The road runs along v = 2 from the yard, then turns up towards the mill.
    private const int DepotTile = 35, NearStack = 99, FarStack = 172, MillTile = 203;
    private static readonly int[] Stand = [131, 132, 147, 148];
    private readonly MotionRules rules;
    private readonly GameTuning tuning;
    private readonly bool loaded;
    private SimulationWorld world;
    private int tick;
    private ServiceCar car;
    private RoadWork road;
    private VehicleKinematics builder;
    private double workTime;
    private Vehicle driver, other;
    internal Vehicle Driver => driver;
    internal Vehicle Other => other;

    internal static string Name(TrialMotion motion) => motion switch {
        TrialMotion.Curve => "Kanyar", TrialMotion.SCurve => "S-kanyar", TrialMotion.Slope => "Emelkedő", TrialMotion.Loading => "Felrakodás",
        TrialMotion.Following => "Követés", TrialMotion.Braking => "Hirtelen fékezés", TrialMotion.SingleTrack => "Találkozás kitérő nélkül",
        TrialMotion.PassingPlace => "Találkozás kitérővel", TrialMotion.BlockedExit => "Foglalt kijárat", TrialMotion.MixedConvoy => "Vegyes géposzlop",
        TrialMotion.Crossing => "Vasúti átjáró", TrialMotion.Breakdown => "Lerobbanás", TrialMotion.Parking => "Telephelyi tolatás",
        TrialMotion.Bulk => "Ömlesztett áru", TrialMotion.Tank => "Tartálykocsi",
        TrialMotion.Meeting => "Szembeforgalom", TrialMotion.Unloading => "Lerakodás", TrialMotion.Felling => "Döntés és feldolgozás", _ => "Váltó" };
    internal static TrialMotion[] Motions(int kind) => kind switch {
        Truck => [TrialMotion.Curve, TrialMotion.SCurve, TrialMotion.Meeting, TrialMotion.Slope, TrialMotion.Loading, TrialMotion.Unloading,
            TrialMotion.Following, TrialMotion.Braking, TrialMotion.SingleTrack, TrialMotion.PassingPlace, TrialMotion.BlockedExit,
            TrialMotion.MixedConvoy, TrialMotion.Crossing, TrialMotion.Breakdown, TrialMotion.Parking],
        Forwarder or Skidder => [TrialMotion.Curve, TrialMotion.SCurve, TrialMotion.Slope, TrialMotion.Loading, TrialMotion.Unloading],
        Harvester => [TrialMotion.Curve, TrialMotion.SCurve, TrialMotion.Slope, TrialMotion.Felling, TrialMotion.Unloading],
        Train => [TrialMotion.Curve, TrialMotion.Switch, TrialMotion.Bulk, TrialMotion.Tank],
        FireEngine or Car or Dozer or Tipper => [TrialMotion.Curve, TrialMotion.SCurve, TrialMotion.Slope],
        _ => [] };

    internal int Kind { get; }
    internal TrialMotion Motion { get; }
    internal SimulationWorld World => world;
    internal double Time => tick * Step;
    internal double Duration { get; }
    /// <summary>Steering or joint angle at every step, degrees; empty for a train.</summary>
    internal IReadOnlyList<float> Steering { get; }
    internal double SteeringLimit { get; private set; }
    /// <summary>What a person should notice, with the first moment it happens.</summary>
    internal IReadOnlyList<(double Time, string Text)> Warnings { get; }
    internal int Generation { get; private set; }

    internal MotionTrial(int kind, TrialMotion motion, MotionRules rules, bool loaded = true, GameTuning tuning = null)
    {
        if (!Motions(kind).Contains(motion)) throw new ArgumentOutOfRangeException(nameof(motion));
        Kind = kind; Motion = motion; this.rules = rules; this.loaded = loaded; this.tuning = tuning;
        Build();
        var steering = new List<float>(); var warnings = new List<(double, string)>();
        void Note(string text) { if (!warnings.Exists(w => w.Item2 == text)) warnings.Add((Time, text)); }
        void CheckTurn(VehicleKinematics rig) {
            if (rig.JointLimited || Math.Abs(rig.Steer) > rig.Profile.EquivalentSteerLimit * .999) Note("A kormány vagy a csukló a végállásán van: nagyobb szög vagy nagyobb ív kell.");
            if (!OnRoad(rig)) Note("Egy kerék lefut a pályáról: rövidebb tengelytáv vagy nagyobb kormányszög kell.");
        }
        while (true) {
            if (Rig is { } rig) {
                SteeringLimit = rig.Profile.EquivalentSteerLimit * 180 / Math.PI;
                steering.Add((float)(rig.Steer * 180 / Math.PI));
                // Full lock while parking at the pile is a normal manoeuvre.
                if (driver != null || Motion is TrialMotion.Curve or TrialMotion.SCurve or TrialMotion.Slope) CheckTurn(rig);
                if (other?.Kinematics is { } second) CheckTurn(second);
            }
            if (Machine is { PathBlocked: true } || Vehicle?.SteeringBlockedReason != null || other?.SteeringBlockedReason != null) Note("A jármű elakadt, nem fér be a kanyarba.");
            if (Time >= LongestOf(Kind) || tick > 0 && Done) break;
            Run();
        }
        Duration = Math.Max(Step, Time); Steering = steering; Warnings = warnings;
        Seek(0);
    }

    private ForestMachine Machine => Kind == Skidder ? world.Logistics.Machines.Find(m => m.Skidder) :
        Kind is Forwarder or Harvester
        ? world.Logistics.Machines.Find(m => m.Kind == (Kind == Forwarder ? ForestMachineKind.Forwarder : ForestMachineKind.Harvester)) : null;
    private Vehicle Vehicle => driver ?? (Kind == Truck ? world.Logistics.Trucks[0].Vehicle : null);
    private RailLine Rails => world.Logistics.Railways.LastOrDefault();
    internal VehicleKinematics Rig => builder ?? car?.Ride ?? Machine?.Kinematics ?? Vehicle?.Kinematics;

    internal Vector3 Focus
    {
        get {
            Vector2 at;
            if (Motion == TrialMotion.Parking) {
                var truck = world.Logistics.Trucks[0];
                at = truck.Home.ParkingBay(world.Map, world.Logistics.ParkingBay(truck)).Xy;
                if (truck.Vehicle is { } vehicle && world.VehicleState.TruckBay(truck) is { } bay)
                    at = Depot.TruckPath(vehicle, world.VehicleState.TruckModel, bay.Centre, bay.Yaw, bay.Tile, true)((float)truck.Home.Move.Progress).Position.Xy;
            } else if (Rig is { } rig) {
                var middle = rig.Units.Aggregate(default(PlanPoint), (sum, unit) => sum + unit.Axle) * (1d / rig.Units.Count);
                if (Motion is TrialMotion.Following or TrialMotion.Braking && other?.Kinematics is { } leader)
                    middle = (middle + leader.Units[0].Axle) * .5;
                at = new((float)(middle.X * WorldScale.MetresToWorld), (float)(middle.Y * WorldScale.MetresToWorld));
                // The work happens between the machine and its pile or tree.
                if (Machine?.ProcessorStem is { } stem) at = (at + stem.Point.Xy) * .5f;
                else if (Machine is { State: ForestMachineState.Loading or ForestMachineState.Unloading } m) {
                    // The bundle can be lowered before the first log cycle has a StackTile. Tile zero is a valid site.
                    int? pile = m.Kind == ForestMachineKind.Harvester ? m.Target?.Tile :
                        m.State == ForestMachineState.Loading ? m.Source?.Tile : m.Destination;
                    if (pile is int tile && world.Map.TryGetTileCenter(tile, out var centre)) at = (at + centre.Xy) * .5f;
                }
            } else if (Rails is { } line) {
                int from = Math.Min((int)line.Position, line.Tiles.Length - 2);
                world.Map.TryGetTileCenter(line.Tiles[from], out var a); world.Map.TryGetTileCenter(line.Tiles[from + 1], out var b);
                at = Vector2.Lerp(a.Xy, b.Xy, (float)(line.Position - from));
            } else { world.Map.TryGetTileCenter(Kind != Truck ? DepotTile : Vehicle is { } v ? v.Route[(int)v.RoutePosition] : NearStack, out var centre); at = centre.Xy; }
            if (Kind == Truck && Motion == TrialMotion.Loading && !rules.TruckModel.Articulated)
                at = Vector2.Lerp(at, TimberFrames.Stack(world.Map, world.Logistics.Trucks[0].Source.Tile).Row3.Xy, .39f);
            world.Map.TryGetSurfaceZ(at.X, at.Y, out float z);
            return new(at.X, at.Y, z + .5f);
        }
    }

    internal void Advance(double seconds)
    {
        for (int steps = (int)Math.Round(seconds / Step); steps > 0 && Time < Duration; steps--) Run();
    }

    /// <summary>Any moment of the trial; an earlier one is reached by running it again from the start.</summary>
    internal void Seek(double time)
    {
        time = Math.Clamp(time, 0, Duration > 0 ? Duration : 0);
        if (time < Time - Step * .5) Build();
        while (Time < time - Step * .5) Run();
    }

    private void Run() { Tick(); tick++; Publish(); }

    /// <summary>The renderer animates what a finished tick published, as in the game.</summary>
    private void Publish() => SimulationWork.Complete(world.PublishPresentationWork());

    private void Tick()
    {
        if (car != null) {
            car.Motion.Begin();
            world.Logistics.DriveCar(car, world.Tuning[Kind == Car ? Tune.ForesterSpeed : Tune.FireTruckSpeed],
                Step, world.Map.AreNetworkNeighbours);
        } else if (road != null) {
            workTime += Step;
            world.PresentedEffects.Update(Step);
            builder = road.Rig(Kind == Dozer, (float)(workTime / road.Duration));
        } else {
            if (Motion == TrialMotion.Breakdown) other.Broken = !driver.TransitArrived;
            if (Motion == TrialMotion.BlockedExit) other.Broken = Time < 7;
            world.Logistics.Update(Step);
            world.Logistics.Vehicles.Update(Step);
        }
    }

    private bool Done => Motion switch {
        _ when driver != null => driver.TransitArrived && other?.TransitArrived != false,
        TrialMotion.Parking => world.Logistics.Trucks[0].Phase == TruckPhase.Parked,
        TrialMotion.Loading when Kind == Truck => Vehicle is { CargoAmount: > 0 } v && v.TransportState != VehicleTransportState.Loading,
        TrialMotion.Unloading when Kind == Truck => Vehicle is { CargoAmount: <= 0 },
        // Hooking and winching in; letting go and sawing up.
        TrialMotion.Loading when Kind == Skidder => Machine.Crew.Phase == SkidderPhase.ToLanding,
        TrialMotion.Unloading when Kind == Skidder => Machine.Crew.Phase != SkidderPhase.Unhook && Machine.Crew.Landed.Count == 0,
        TrialMotion.Loading => Machine.State != ForestMachineState.Loading,
        TrialMotion.Unloading => Machine.State != ForestMachineState.Unloading,
        TrialMotion.Felling => Machine.State != ForestMachineState.Felling,
        _ when car != null => car.AtEnd,
        // Stop on the last visible frame so seeking to the end keeps the machine in view.
        _ when road != null => workTime + Step >= road.Duration * road.Progress(Kind == Dozer, 1),
        _ when Kind == Train => Rails.Returning == loaded,
        _ when Kind == Truck => Vehicle == null || Vehicle.TransportState is VehicleTransportState.Loading or VehicleTransportState.Unloading,
        _ => Machine.State != ForestMachineState.Driving };

    private bool OnRoad(VehicleKinematics rig)
    {
        foreach (var axle in rig.Profile.Axles) {
            var unit = rig.Units[axle.Unit];
            var at = unit.Axle + PlanPoint.Forward(unit.Yaw) * axle.X;
            if (!world.Map.TryGetTileCoordinates(at.X * WorldScale.MetresToWorld, at.Y * WorldScale.MetresToWorld, out int u, out int v, out _, out _) ||
                !world.Map.IsNetworkTile(u * world.Map.TilesPerSide + v)) return false;
        }
        return true;
    }

    private void Build()
    {
        world?.Dispose(); world = null; tick = 0; Generation++;
        bool slope = Motion == TrialMotion.Slope;
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, v) => 4 + (slope ? Math.Clamp(v - 6, 0, 5) : 0));
        world = rules.World(map, tuning);
        try {
            if (Kind == Truck) world.VehicleState.TruckModel = rules.TruckModel;
            world.Forest.Clear();
            Arrange(map, world.Logistics);
            driver?.Update(0); other?.Update(0); // A stationary obstacle needs its axles before its first driving tick.
            Publish(); Publish();
        } catch { Dispose(); throw; }
    }

    private void Arrange(TerrainMap map, ForestryLogistics logistics)
    {
        void Need(bool done) { if (!done) throw new InvalidOperationException("Mozgáspróba: " + logistics.Status); }
        void Until(Func<bool> reached) {
            for (int i = 0; i < 9000; i++) { if (reached()) return; Tick(); }
            throw new InvalidOperationException("A gép ezekkel a szabályokkal nem jut el a kiválasztott mozdulatig. " + logistics.Status);
        }
        void Fill(TimberStack stack, float volume) => stack.Add(volume, volume * 80, new(new(volume, volume * 80, volume * .36), default, default));
        if (Kind == Train) { ArrangeTrain(map, logistics, Need, Fill); return; }
        if (Motion is TrialMotion.Crossing or TrialMotion.Braking) {
            ArrangeTrain(map, logistics, Need, Fill);
            map.BuildRoadTilePath(114, 127, RoadPaving.Asphalt);
            int[] path = Line([126, 114]);
            if (Motion == TrialMotion.Crossing) Until(() => logistics.CrossingClosed(118));
            else Until(() => Rails.Position > .3);
            driver = logistics.Vehicles.SpawnTransit(Motion == TrialMotion.Braking ? path[3..^2] : path[5..]);
            if (loaded) driver.Load(driver.CargoCapacity);
            if (Motion == TrialMotion.Braking) other = logistics.Vehicles.SpawnTransit(path[5..]);
            return;
        }
        if (Motion is TrialMotion.SingleTrack or TrialMotion.PassingPlace or TrialMotion.BlockedExit or
            TrialMotion.Following or TrialMotion.MixedConvoy or TrialMotion.Breakdown) {
            int[] roadTiles = Line([2, 242]);
            map.BuildRoadTilePath(2, 242, RoadPaving.Asphalt);
            if (Motion is TrialMotion.SingleTrack or TrialMotion.PassingPlace or TrialMotion.BlockedExit)
                map.BuildRoadTilePath(roadTiles[3], roadTiles[Motion == TrialMotion.BlockedExit ? 8 : 12], RoadPaving.Dirt);
            if (Motion == TrialMotion.PassingPlace)
                foreach (int tile in roadTiles[4..12]) Need(map.SetPassingPlace(tile, true));
            var path = roadTiles[1..^1];
            driver = logistics.Vehicles.SpawnTransit(Motion switch {
                TrialMotion.Following => path[..^2],
                TrialMotion.MixedConvoy or TrialMotion.BlockedExit => path[..^3],
                _ => path
            });
            if (loaded) driver.Load(driver.CargoCapacity);
            if (Motion == TrialMotion.MixedConvoy) {
                Need(logistics.PlaceDepot(DepotTile));
                var machine = logistics.Machines.First(m => m.Kind == ForestMachineKind.Forwarder);
                machine.Path = path[3..]; machine.State = ForestMachineState.Driving; machine.Goal = ForestMachineState.Parked;
                Load(machine);
            } else {
                // Approach the departing leader at road speed. The broken truck stops short of the through truck's destination.
                if (Motion == TrialMotion.Following) Until(() => driver.RoutePosition >= 4);
                other = logistics.Vehicles.SpawnTransit(Motion switch {
                    TrialMotion.Following => path[7..],
                    TrialMotion.Breakdown => path[5..^3],
                    TrialMotion.BlockedExit => path[8..],
                    _ => path.Reverse().ToArray()
                });
                if (Motion == TrialMotion.Following) other.Load(other.CargoCapacity);
                if (Motion is TrialMotion.Breakdown or TrialMotion.BlockedExit) other.Broken = true;
            }
            return;
        }

        int[] corners = Motion switch {
            TrialMotion.SCurve => [18, 130, 134, 182, 189],
            TrialMotion.Meeting => [18, 130, 132, 244],
            _ => [18, 178, 189] };
        bool trail = Kind is (Forwarder or Harvester or Skidder) && Motion is (TrialMotion.Curve or TrialMotion.SCurve or TrialMotion.Slope);
        // The yard opens on a road; machines leave it for a skid trail.
        if (trail) map.BuildRoadTilePath(corners[0], 50, RoadPaving.Macadam);
        for (int i = 1; i < corners.Length; i++)
            if (trail) map.MarkSkidTrailPath(i == 1 ? 50 : corners[i - 1], corners[i]); else map.BuildRoadTilePath(corners[i - 1], corners[i], RoadPaving.Macadam);
        if (Motion == TrialMotion.Meeting) {
            // Leave a paved tile behind each cab for the trailer at departure.
            var route = Line(corners)[1..^1];
            driver = logistics.Vehicles.SpawnTransit(route);
            if (loaded) driver.Load(driver.CargoCapacity);
            other = logistics.Vehicles.SpawnTransit(route.Reverse().ToArray());
            return;
        }
        if (Kind is Dozer or Tipper) {
            var tiles = Line(corners);
            road = new(tiles, Enumerable.Range(0, tiles.Length).ToArray());
            world.PresentedEffects.Spawn(WorldEffectKind.RoadWorks, Vector3.Zero, road.Duration, road: road);
            workTime = road.Duration * road.Progress(Kind == Dozer, 0);
            world.PresentedEffects.Update(workTime);
            builder = road.Rig(Kind == Dozer, (float)(workTime / road.Duration));
            return;
        }
        if (Kind == Car) {
            var placed = new WorkResult<bool>();
            SimulationWork.Complete(logistics.PlaceOfficeWork(DepotTile, placed));
            Need(placed.Value);
            var forester = logistics.Foresters.FirstOrDefault() ?? logistics.AddForester(logistics.Offices[0]);
            forester.Phase = ForesterPhase.Driving;
            car = forester;
        } else Need(logistics.PlaceDepot(DepotTile));
        if (Kind == FireEngine) {
            var truck = world.Disasters.AddTruck(logistics.Depots[0]);
            if (!loaded) truck.Water = 0;
            truck.Phase = FireTruckPhase.Driving;
            car = truck;
        }
        if (car != null) {
            car.Follow(Line(corners)[4..^2]);
            car.Tile = car.Path[0];
            world.Logistics.DriveCar(car, 0, Step, map.AreNetworkNeighbours);
            return;
        }
        if (Kind == Skidder) logistics.AddFleetVehicle(logistics.Depots[0], FleetVehicleType.Skidder);
        if (trail) {
            var m = Machine; m.Path = Line(corners)[5..^3]; m.State = ForestMachineState.Driving; m.Goal = ForestMachineState.Parked;
            if (loaded) Load(m);
            return;
        }
        Need(logistics.PlaceStack(NearStack));
        var near = logistics.StackAt(NearStack);
        if (Kind == Truck) {
            Need(logistics.PlaceMill(MillTile)); Need(logistics.PlaceStack(FarStack));
            bool full = loaded || Motion is TrialMotion.Loading or TrialMotion.Unloading or TrialMotion.Parking;
            var source = full ? near : logistics.StackAt(FarStack);
            Fill(source, Motion == TrialMotion.Parking ? 3 : 45);
            Need(logistics.AssignTruck(logistics.Trucks[0], source, MillTile));
            if (Motion == TrialMotion.Parking) Until(() => logistics.Trucks[0].Parking);
            else if (Motion == TrialMotion.Loading) Until(() => Vehicle?.TransportState == VehicleTransportState.Loading);
            else if (Motion == TrialMotion.Unloading) Until(() => Vehicle?.TransportState == VehicleTransportState.Unloading);
            else if (full) Until(() => Vehicle is { CargoAmount: > 0 } v && v.TransportState != VehicleTransportState.Loading);
            else Until(() => Vehicle?.Kinematics != null);
        } else if (Kind == Forwarder) {
            Need(logistics.PlaceStack(FarStack));
            Fill(near, 3 * ForwarderLoading.LogVolume);
            if (Motion == TrialMotion.Loading) Fill(logistics.StackAt(FarStack), ForwarderLoading.LogVolume);
            Need(logistics.AssignForwarder(Machine, near, FarStack));
            Until(() => Machine.State == (Motion == TrialMotion.Loading ? ForestMachineState.Loading : ForestMachineState.Unloading));
        } else {
            world.Forest.PaintInitialForest(Stand.ToDictionary(id => id, _ => ForestSpecies.Spruce));
            // One grown tree is enough to show the work; more crowns would hide the machine. A skidder hooks three.
            foreach (int id in Stand)
                if (world.Forest.IndividualTrees.TryGet(id, out var patch)) {
                    Array.Sort(patch.Trees, 0, patch.Count, Comparer<ForestTree>.Create((a, b) => b.Dimensions.Diameter.CompareTo(a.Dimensions.Diameter)));
                    patch.Count = id == Stand[0] ? Math.Min(patch.Count, Kind == Skidder && Motion == TrialMotion.Loading ? 3 : 1) : 0; patch.Revision++;
                }
            world.Forest.NotifyIndividualVisualEdit();
            logistics.Designate(Stand);
            if (Kind == Skidder) {
                var sent = new WorkResult<bool>();
                SimulationWork.Complete(logistics.AssignSkidderWork(Machine, Stand[0], sent));
                Need(sent.Value);
                Until(() => Machine.Crew.Phase == (Motion == TrialMotion.Loading ? SkidderPhase.Choke : SkidderPhase.Unhook));
                return;
            }
            Need(logistics.AssignProcessor(Machine, near));
            Until(() => Machine.State == ForestMachineState.Felling);
            if (Motion == TrialMotion.Unloading) { Load(Machine); Until(() => Machine.State == ForestMachineState.Unloading); }
        }
    }

    private static void Load(ForestMachine machine)
    {
        machine.Cargo = MathF.Floor(machine.Capacity / ForwarderLoading.LogVolume) * ForwarderLoading.LogVolume;
        machine.CargoValue = machine.Cargo * 80;
    }

    private static int[] Line(int[] corners)
    {
        var tiles = new List<int> { corners[0] };
        for (int i = 1; i < corners.Length; i++) {
            int step = Math.Abs(corners[i] - corners[i - 1]) >= 16 && (corners[i] - corners[i - 1]) % 16 == 0 ? 16 : 1;
            step *= Math.Sign(corners[i] - corners[i - 1]);
            while (tiles[^1] != corners[i]) tiles.Add(tiles[^1] + step);
        }
        return tiles.ToArray();
    }

    private void ArrangeTrain(TerrainMap map, ForestryLogistics logistics, Action<bool> need, Action<TimberStack, float> fill)
    {
        const int landing = 83, branch = 131, mill = 195;
        map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);

        void Rail(RailPlan plan) {
            if (plan.Problem != null) throw new InvalidOperationException("Mozgáspróba: " + plan.Problem);
            logistics.AddRailway(plan);
        }
        if (Motion is TrialMotion.Bulk or TrialMotion.Tank) {
            need(logistics.PlaceDepot(51));
            var placed = new WorkResult<bool>();
            SimulationWork.Complete(logistics.PlaceMillWork(mill, placed, ForestIndustry.PaperMill));
            need(placed.Value);
            Rail(logistics.PlanTrack(100, 180)); Rail(logistics.PlanStation(180, mill)); Rail(logistics.PlanStation(100, 84));
            var plant = logistics.Mills[0];
            plant.Labour = 50;
            plant.Kaolin = Motion == TrialMotion.Bulk ? 5 : 40;
            plant.Chemicals = Motion == TrialMotion.Tank ? 5 : 40;
        } else {
            need(logistics.PlaceMill(mill)); need(logistics.PlaceStack(landing)); need(logistics.PlaceStack(branch));
            Rail(logistics.PlanTrack(84, 198, RoadBend.VFirst)); Rail(logistics.PlanTrack(198, 197));
            Rail(logistics.PlanStation(84, landing)); Rail(logistics.PlanStation(197, mill));
            if (Motion == TrialMotion.Switch) { Rail(logistics.PlanTrack(150, 147)); Rail(logistics.PlanStation(147, branch)); }
            if (loaded || Kind == Truck) fill(logistics.StackAt(Rails.From), logistics.TrainCapacity(Rails));
        }
        if (!loaded && Kind == Train) { Rails.Position = Rails.Tiles.Length - 1; Rails.Returning = true; }
        Rails.Running = true;
    }

    public void Dispose() { world?.Dispose(); world = null; }
}
