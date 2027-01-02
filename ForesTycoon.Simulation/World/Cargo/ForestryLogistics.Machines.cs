using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon
{
    internal enum ForestMachineKind : byte { Harvester, Forwarder }

    internal enum ForestMachineState : byte { Parked, Driving, Felling, Loading, Unloading }

    /// <summary>
    /// A processor (harvester) or a forwarder of the fleet. It moves tile by tile along a path over the network, its
    /// felling site and stack sites; <see cref="PathPosition"/> runs from 0 (first tile) to the last path index.
    /// </summary>
    internal sealed class ForestMachine
    {
        internal const float ForwarderCapacity = 14f, SkidderCapacity = 7f;
        /// <summary>What the processor carries in its grapple and bunk between felling and the stack, m³.</summary>
        internal const float ProcessorCapacity = 3f;
        internal int Id;
        internal ForestMachineKind Kind;
        /// <summary>A cable skidder: its crew fells in a marked stand, and it winches whole stems in and drags them to the landing.</summary>
        internal bool Skidder;
        /// <summary>What it was bought as. <see cref="Kind"/> tells the chassis only: a skidder drives like a forwarder.</summary>
        internal FleetVehicleType Type => Skidder ? FleetVehicleType.Skidder : Kind == ForestMachineKind.Harvester ? FleetVehicleType.Processor : FleetVehicleType.Forwarder;
        private double HandlingPace => Skidder ? Tuning[Tune.SkidderHandling] : 1;
        internal string Name => Kind == ForestMachineKind.Harvester ? "Processzor" : Skidder ? "Vonszoló" : "Forwarder";
        /// <summary>Processor: the site it fells. Null while at (or on the way to) its depot.</summary>
        internal HarvestSite Site;
        internal int Estate => Home?.Estate ?? 0;
        /// <summary>The people of a skidder; null on the other machines.</summary>
        internal SkidderCrew Crew;
        // Zero retains the original stack-only order, which can use any designated timber.
        internal TimberHaulOrder Haul;
        internal int SourceCompartment => Target != null && Target.Id == Haul?.StackId ? Haul.Compartment : 0;
        /// <summary>Forwarder: the stack it fetches from.</summary>
        internal TimberStack Source;
        /// <summary>Processor: the stack it carries to (the nearest one).</summary>
        internal TimberStack Target;
        /// <summary>Forwarder: where it takes the wood — any tile (a stack is started there) or a sawmill.</summary>
        internal int Destination = -1;
        internal Depot Home;
        internal bool HomeRequested, WaitWhenEmpty;
        internal int[] Path;
        internal double PathPosition, PreviousPathPosition;
        // Depth ahead of the wheels immediately before this vehicle's own passage event.
        internal float? EnteredRut;
        internal ForwarderRouteDecision LastLoadedRoute;
        internal LoadedHaulActual? LastHaulActual;
        internal RigPathFollower SteeringDriver;
        internal PlanPoint? WorkDeparture;
        internal VehicleKinematics Kinematics => SteeringDriver?.Rig;
        internal RigState PreviousRigPose;
        internal readonly RigPresentation Presentation = new();
        internal readonly WorkAnimationPresentation WorkPresentation = new();
        internal ForestMachineState State;
        /// <summary>What the machine does on reaching the end of its path.</summary>
        internal ForestMachineState Goal;
        internal ProcessorStem? ProcessorStem;
        internal bool ApproachingStem => State == ForestMachineState.Felling && ProcessorStem is { HeldAfterCut: false } target &&
            Kinematics != null && (target.Metres - Kinematics.Units[0].Axle).Length is > ForestryLogistics.ProcessorReach + .00001 or < ForestryLogistics.ProcessorStandOff - .00001;
        internal ulong FollowedTreeInLoad;
        // Only old checkpoints predate measured crosscuts.
        internal float[] LegacyDiameters = [];
        internal GroundBundle? Bundle;
        internal CutLog[] Pieces = [];
        internal CutLog? GrapplePiece;
        internal int PickIndex = -1;
        internal CutLog? LastPiece => Pieces.Length > 0 ? Pieces[^1] : null;
        internal float TopVolume => Pieces.Length > 0 ? Pieces[^1].Volume : ForwarderLoading.TopPiece(Cargo);
        internal CutLog? TakePiece(float amount) => Pieces.Length > 0 && amount > 0 ? CutLog.Take(ref Pieces, Pieces.Length - 1, amount) : null;
        internal float Cargo;
        internal double CargoValue;
        internal TimberGrades Grades, GrappleGrades;
        internal ForestIndustry? DestinationGrade;
        /// <summary>Seconds spent in the present work state; drives crane and saw animation.</summary>
        internal double WorkTime;
        // Presentation-only counter. A restored machine begins a new sound history.
        internal long LogContacts;
        // Keep the remaining stems grounded between successive picks at a landing.
        internal bool BundleOnGround;
        internal float LogTransferVolume;
        internal double LogTransferValue, LogCycleDuration;
        internal double LogGripPhase = ForwarderLoading.Grip, LogReleasePhase = ForwarderLoading.Release;
        internal IBehaviorPolicy Behaviors;
        internal readonly LogisticsRuleEvaluator Rules = new();
        internal bool SourceFed;
        internal LogisticsInputs RuleInputs(double dt = 0, double availableTimber = 0, bool reachable = false) => new(
            StepSeconds: dt, MachineKind: (int)Kind, MachineState: (int)State, MachineCargo: Cargo, MachineCapacity: Capacity,
            MachineWear: Upkeep.Wear, MachinePace: Upkeep.Pace(Tuning), MachineHomeRequested: HomeRequested ? 1 : 0,
            SourceStock: Source?.Available(DestinationGrade) ?? 0, SourceFed: SourceFed ? 1 : 0, SourceAvailableTimber: availableTimber, SourceReachable: reachable ? 1 : 0,
            SpecFellingRate: ProcessorStem is { Standing: false, Diameter: > 0 } wood
                ? Math.Min(Tuning[Tune.FellingRate], ForestryLogistics.ProcessorFeedSpeed * ForestTree.Volume(new(wood.Diameter, 1, 0)))
                : Tuning[Tune.FellingRate], SpecUnloadRate: Tuning[Kind == ForestMachineKind.Harvester ? Tune.ProcessorUnloadRate : Tune.ForwarderUnloadRate] * HandlingPace,
            SpecLoadRate: Tuning[Tune.ForwarderLoadRate] * HandlingPace, SpecSpeed: Tuning[Kind == ForestMachineKind.Harvester ? Tune.HarvesterSpeed : Tune.ForwarderSpeed],
            SpecLoadedSpeed: Tuning[Kind == ForestMachineKind.Harvester ? Tune.HarvesterSpeed : Tune.ForwarderLoadedSpeed],
            SpecFuelDriving: Tuning[Tune.FuelDriving], SpecFuelLoaded: Tuning[Tune.FuelDrivingLoaded], SpecFuelCrane: Tuning[Tune.FuelCrane], SpecFuelFelling: Tuning[Tune.FuelFelling],
            SpecEmptyMass: Tuning[Kind == ForestMachineKind.Harvester ? Tune.ProcessorMass : Tune.ForwarderMass], SpecTimberDensity: Tuning[Tune.TimberDensity],
            LogVolume: ForwarderLoading.LogVolume, LogLastVolume: TopVolume,
            TransferUnloading: State == ForestMachineState.Unloading ? 1 : 0,
            MachineControl: (int)Control, MachineWorking: Working ? 1 : 0, MachineBroken: Upkeep.Broken ? 1 : 0, MachineHasVehicle: 1,
            TransferHeld: LogTransferVolume);
        internal double Rule(string hook, double dt = 0, double availableTimber = 0, bool reachable = false)
        {
            var inputs = RuleInputs(dt, availableTimber, reachable);
            // Even a short offcut needs a complete swing. Only the quantity rule uses its measured volume.
            if (hook == "loading.amount" && Source?.Top(DestinationGrade) is { } piece)
                inputs = inputs with { LogVolume = piece.Volume };
            return Rules.Evaluate(Behaviors, hook, Kind == ForestMachineKind.Harvester ? "processor" : "forwarder", (ulong)Id, inputs);
        }
        internal MachineWorkflowOperation Workflow(MachineWorkflowStage stage, double dt, double availableTimber = 0, bool reachable = false) => (MachineWorkflowOperation)(int)Rules.Evaluate(Behaviors,
            "machine.workflow", Kind == ForestMachineKind.Harvester ? "processor" : "forwarder", (ulong)Id,
            RuleInputs(dt, availableTimber, reachable) with {
                WorkflowStage = (int)stage,
                DecisionContinue = Kind == ForestMachineKind.Harvester ? Rule("machine.continueFelling", dt, availableTimber) : 0,
                DecisionDeliver = Rule("machine.deliver", dt, reachable: reachable),
                DecisionFetch = Kind == ForestMachineKind.Forwarder ? Rule("machine.fetch", dt) : 0,
                DecisionReturn = Kind == ForestMachineKind.Forwarder ? Rule("machine.return", dt) : 0 });
        internal BehaviorAction Control;
        /// <summary>Diesel burnt so far, litres.</summary>
        internal double FuelUsed;
        /// <summary>Processor: price of the wood it is felling (kept when the last standing tree of a tile is gone).</summary>
        internal double UnitPrice;
        internal VehicleUpkeep Upkeep = new(0);
        private GameTuning tuning = GameTuning.Default;
        /// <summary>Owned machines read the published world parameters without a fleet-wide update.</summary>
        internal ForestryLogistics TuningSource { get; set; }
        internal GameTuning Tuning { get => TuningSource?.Tuning ?? tuning; set => tuning = value ?? GameTuning.Default; }
        internal int Tile => Path[Math.Clamp((int)Math.Round(PathPosition), 0, Path.Length - 1)];
        internal bool Arrived => PathPosition >= Path.Length - 1 - 1e-9;
        internal float Capacity => Tuning.F(Skidder ? Tune.SkidderCapacity : Kind == ForestMachineKind.Forwarder ? Tune.ForwarderCapacity : Tune.ProcessorCapacity);
        // Existing loads survive capacity reductions; no new timber may be loaded until there is room.
        internal float CargoFill => Math.Clamp(Cargo / Capacity, 0, 1);
        /// <summary>Processor: whether designated timber is still reachable from its stack (set at each decision).</summary>
        internal bool HasWork;
        /// <summary>Substeps the processor has waited for a free move with the stem <see cref="StemWaitStem"/>.</summary>
        internal int StemWait;
        internal ulong StemWaitStem;
        /// <summary>The last route search or the segment ahead found no passable way; cleared once it drives on. Not saved: the next step finds it again.</summary>
        internal bool PathBlocked;
        /// <summary>Stands on its way: waits for a bay or a missing road. Like <see cref="YieldsTo"/> found again in every tick, so not saved.</summary>
        internal bool Standing;
        /// <summary>Stands one way short of its bay until that is free.</summary>
        internal bool AwaitsBay;
        /// <summary>The truck it lets through, or -1.</summary>
        internal int YieldsTo = -1;
        internal double Blocked, SqueezeUntil;   // seconds without room ahead, and how far it then drives past what blocks it
        // Stay in the passing lane until the rear clears, even after a repair or reload.
        internal PassingMove Passing;
        private float cargoAtTickStart;
        internal void BeginTrafficStep() { Standing = AwaitsBay = false; YieldsTo = -1; cargoAtTickStart = Cargo; }
        /// <summary>Handles wood right now, rather than waiting beside a full or an empty stack.</summary>
        internal bool Transferring => State is ForestMachineState.Loading or ForestMachineState.Unloading &&
            (Kind == ForestMachineKind.Forwarder ? LogCycleDuration > 0 : Cargo != cargoAtTickStart);
        internal HaulLedger Ledger;
        internal const double FollowingGap = 1.1;

        // A skidder's second unit guides the bundle, it is not a permanent trailer.
        internal IEnumerable<PlanPoint> RoadContacts()
        {
            var rig = Kinematics;
            yield return rig.Units[0].Axle;
            if (!Skidder) {
                for (int i = 1; i < rig.Units.Count; i++) yield return rig.Units[i].Axle;
            } else if (Cargo > 0) {
                var rear = rig.Units[1];
                var along = PlanPoint.Forward(rear.Yaw);
                var centre = rear.Axle + along * (rig.Profile.FrontLength + rig.Profile.RearLength + ForwarderLoading.Slot(2, true).X);
                // The stems trail behind their butts at the plate, however long they are.
                double length = Pieces.Length > 0 ? ForestryLogistics.Stems(Pieces).Max(s => s.Sum(p => (double)p.Length)) : CutLog.Metres;
                var butts = centre + along * (CutLog.Metres * .5);
                for (double at = 0; at < length; at += 2.5) yield return butts - along * at;
                yield return butts - along * length;
            }
        }
        internal bool InYard => AtHome || Home != null && State == ForestMachineState.Driving && PathPosition == 0 && Path[0] == Home.TileId;
        internal bool AtHome => Home != null && State == ForestMachineState.Parked && Tile == Home.TileId;
        internal bool Working => Source != null || Skidder && Site != null || (Kind == ForestMachineKind.Harvester && (Target != null || Destination >= 0));
    }

    /// <summary>
    /// Cut-to-length harvesting: the processor fells in its site and carries the logs to the nearest stack site the
    /// player marked — the farther, the more driving, diesel and lost output. Forwarders move stacks on (stack → any
    /// tile or a mill); the machines drive on the network, along skid trails and inside the felling.
    /// </summary>
    internal sealed partial class ForestryLogistics
    {
        internal ulong FollowedTreeId;
        internal const float FellingRate = 4.8f, ForwarderLoadRate = ForwarderLoading.LogVolume / 4, ForwarderUnloadRate = ForwarderLoading.LogVolume / 4, ProcessorUnloadRate = 8f;
        internal const float HarvesterSpeed = 0.45f, ForwarderSpeed = 0.6f, ForwarderLoadedSpeed = 0.4f;
        /// <summary>Diesel use by activity, litres per second of game time.</summary>
        internal const double FuelFelling = 0.5, FuelDriving = 0.25, FuelDrivingLoaded = 0.4, FuelCrane = 0.18;
        internal readonly List<ForestMachine> Machines = new();
        private GameTuning tuning = GameTuning.Default;
        /// <summary>The world's tunable numbers; the machines read their capacities from it.</summary>
        internal GameTuning Tuning
        {
            get => tuning;
            set => tuning = value ?? GameTuning.Default;
        }
        private int nextMachineId = 1;

        // Where machines may drive: the network, their felling, stack sites, depot and mill yards.
        private bool Passable(HarvestSite site, int tile) =>
            WorkPassable(tile) || InOverland(tile) && OverlandGround(tile);

        private bool WorkPassable(int tile) =>
            terrain.IsNetworkTile(tile) || ContainsTile(tile) ||
            CompartmentAt(tile) is { } parcel && Sites.Exists(s => s.CompartmentNumber == parcel.Number) && terrain.IsDryForestFloor(tile) || StackAt(tile) != null
            || Depots.Exists(d => Array.IndexOf(d.Footprint, tile) >= 0) || Mills.Exists(m => Array.IndexOf(m.Footprint, tile) >= 0);

        // Network-to-network travel follows its actual arms. Worksites and yards still allow manoeuvring.
        private int[] ForwarderPath(ForestMachine machine, int from, int target)
        {
            var docks = DestinationDocks(target);
            return FindPath(null, from, t => terrain.IsNetworkTile(t) && docks.Contains(t), networkOnly: true, agent: machine);
        }

        private IEnumerable<int> ForwarderPathWork(ForestMachine machine, int from, int target, WorkResult<int[]> result)
        {
            var docks = DestinationDocks(target);
            foreach (int unit in FindPathWork(null, from, t => terrain.IsNetworkTile(t) && docks.Contains(t), result, networkOnly: true, agent: machine)) yield return unit;
        }

        /// <summary>A fire truck's route from its tile over the road and trail network to the first tile that satisfies <paramref name="goal"/>.</summary>
        internal IEnumerable<int> FireRouteWork(int from, Func<int, bool> goal, WorkResult<int[]> route) =>
            FindPathWork(null, from, goal, route, networkOnly: true, service: true);

        internal bool FireLinkOpen(int from, int to)
        {
            // Older saves can contain a direct jump to the depot when no return path existed.
            if (!terrain.IsNetworkTile(from) && !IsDepotTile(from)) return false;
            if (terrain.IsNetworkTile(to)) {
                if (ForestAccess.Condition(terrain, to) < Tuning[Tune.MinimumServiceCondition]) return false;
                if (terrain.IsNetworkTile(from)) return terrain.AreNetworkNeighbours(from, to);
            } else if (!IsDepotTile(to)) return false;
            Span<int> neighbours = stackalloc int[4];
            int count = terrain.GetTileNeighbours(from, neighbours);
            return neighbours.Slice(0, count).Contains(to);
        }

        private bool CanDriveBetween(int from, int to)
        {
            bool road = terrain.IsNetworkTile(from), nextRoad = terrain.IsNetworkTile(to);
            if (road && nextRoad) return terrain.AreNetworkNeighbours(from, to);
            if (road || nextRoad) return true;
            // Access the yard from a road or trail to keep the route clear of sheds and stacks.
            return DepotAt(from) == DepotAt(to);
        }

        // A yard is for those who start or end in it: dragging stems through it from a trail behind it is worth a long way round.
        private const float ForeignYardCost = 60;
        private bool LeavesForeignYard(int start, int tile, int next) => !terrain.IsNetworkTile(tile) && terrain.IsNetworkTile(next) &&
            DepotAt(tile) is { } yard && yard != DepotAt(start);

        /// <summary>
        /// Shortest path over passable tiles from <paramref name="from"/> to the first tile that satisfies
        /// <paramref name="goal"/>; <paramref name="extra"/> is one more tile allowed (a new stack site).
        /// </summary>
        private int[] FindPath(HarvestSite site, int from, Func<int, bool> goal, int extra = -1, bool networkOnly = false, ForestMachine agent = null)
        {
            var result = new WorkResult<int[]>();
            SimulationWork.Complete(FindPathWork(site, from, goal, result, extra, networkOnly, agent));
            return result.Value;
        }

        private IEnumerable<int> FindPathWork(HarvestSite site, int from, Func<int, bool> goal, WorkResult<int[]> result,
            int extra = -1, bool networkOnly = false, ForestMachine agent = null, int? maxSegments = null, bool service = false)
        {
            result.Value = null;
            if (!terrain.IsValidTileId(from) || !Passable(site, from) && from != extra) yield break;
            if (networkOnly && !terrain.IsNetworkTile(from) && !IsDepotTile(from) && StackAt(from) == null) yield break;
            var previous = new Dictionary<int, int> { [from] = -1 };
            var costs = new Dictionary<int, float> { [from] = 0 }; long sequence = 0;
            var queue = new PriorityQueue<int, (float Cost, long Order)>(); queue.Enqueue(from, (0, sequence++));
            int[] next = new int[4];
            while (queue.Count > 0)
            {
                yield return 1;
                queue.TryDequeue(out int tile, out var priority);
                if (priority.Cost > costs[tile]) continue;
                if (goal(tile))
                {
                    var path = new List<int>();
                    for (int t = tile; t >= 0; t = previous[t]) { path.Add(t); yield return 1; }
                    var ordered = new int[path.Count];
                    for (int i = 0; i < ordered.Length; i++) { yield return 1; ordered[i] = path[path.Count - 1 - i]; }
                    result.Value = ordered; yield break;
                }
                if (maxSegments.HasValue && priority.Cost >= maxSegments.Value) continue;
                int count = terrain.GetTileNeighbours(tile, next);
                for (int i = 0; i < count; i++)
                    if ((!networkOnly || terrain.IsNetworkTile(next[i]) || IsDepotTile(next[i])) && (next[i] == extra || Passable(site, next[i])) && !Wet(next[i]) && CanDriveBetween(tile, next[i])) {
                        if (service && !FireLinkOpen(tile, next[i])) continue;
                        float step = agent == null ? 1 : RouteCost(agent.Kind == ForestMachineKind.Harvester ? "processor" : "forwarder", agent.Id, agent.Cargo, agent.Capacity, tile, next[i], 1);
                        if (float.IsPositiveInfinity(step)) continue;
                        if (LeavesForeignYard(from, tile, next[i])) step += ForeignYardCost;
                        float cost = costs[tile] + (maxSegments.HasValue ? 1 : step);
                        if (costs.TryGetValue(next[i], out float known) && known <= cost) continue;
                        costs[next[i]] = cost; previous[next[i]] = tile; queue.Enqueue(next[i], (cost, sequence++));
                    }
            }
            yield break;
        }

        /// <summary>
        /// The processor's work: <paramref name="stack"/> is its receiving stack. It drives there, then fells the nearest
        /// reachable designated trees (any harvest site) and carries every load back to that stack.
        /// </summary>
        internal bool AssignProcessor(ForestMachine machine, TimberStack stack) { var result = new WorkResult<bool>(); SimulationWork.Complete(AssignProcessorWork(machine, stack, result)); return result.Value; }

        /// <summary>Without a stack the processor carries every load to <paramref name="mill"/> itself: allowed, and the dearest way.</summary>
        internal IEnumerable<int> AssignProcessorWork(ForestMachine machine, TimberStack stack, WorkResult<bool> result, int mill = -1, int? source = null)
        {
            var check = new WorkResult<(string Problem, bool HasTimber)>();
            foreach (int unit in CheckProcessorOrderWork(machine, stack, mill, check, source)) yield return unit;
            yield return 1;
            if (check.Value.Problem != null) { Status = check.Value.Problem; yield break; }
            StartProcessorOrder(machine, stack, check.Value.HasTimber, null, stack == null ? MillAt(mill).TileId : -1);
            machine.Site = source.HasValue ? SiteAt(source.Value) : null;
            Status = machine.Site != null ? $"A processzor a kiválasztott vágásterületre indul. Lerakás: #{stack?.Tile ?? machine.Destination}."
                : stack != null ? $"A processzor a #{stack.Id} saranghoz indult, onnan termel."
                : "A processzor maga hordja a fát az üzembe. Kis rakománnyal ez a legdrágább út: rakás, forwarder és teherautó olcsóbb.";
            result.Value = true;
        }

        // The one test of a processor order, for the preview under the cursor and for the order itself.
        private IEnumerable<int> CheckProcessorOrderWork(ForestMachine machine, TimberStack stack, int mill, WorkResult<(string Problem, bool HasTimber)> result, int? source = null)
        {
            if (stack == null && MillAt(mill) is not { AcceptsWood: true }) {
                result.Value = (MillAt(mill) == null ? "Ez nem sarang. A processzort egy sarang helyére vagy egy üzemre küldd: oda hordja a fát." : WoodRejected, false);
                yield break;
            }
            var drop = ProcessorDrop(stack, stack == null ? MillAt(mill).TileId : mill);
            var path = new WorkResult<int[]>();
            if (source is int tile) {
                var reason = new WorkResult<string>();
                foreach (int unit in CheckSourceWork(tile, false, OrderOrigin(machine), machine, reason)) yield return unit;
                if (reason.Value != null) { result.Value = (reason.Value, false); yield break; }
                foreach (int unit in FindPathWork(null, tile, drop.Contains, path, agent: machine)) yield return unit;
                result.Value = (path.Value == null ? ProcessorAccessHint : MachineOrderRejection(machine, stack, stack == null, true), true);
                yield break;
            }
            foreach (int unit in FindPathWork(null, OrderOrigin(machine), drop.Contains, path, agent: machine)) yield return unit;
            if (path.Value == null) { result.Value = (ProcessorAccessHint, false); yield break; }
            foreach (int unit in FindPathWork(null, path.Value[^1], t => DesignatedTimber(t) > 0, path, agent: machine)) yield return unit;
            result.Value = (MachineOrderRejection(machine, stack, stack == null, path.Value != null), path.Value != null);
        }

        // The load came the length of the machine's last drive: its path still holds it while it unloads.
        private static void BookCarry(ForestMachine machine, float amount)
        {
            machine.Ledger.Moved += amount;
            machine.Ledger.Work += amount * (machine.Path.Length - 1);
        }

        /// <summary>The processor and the forwarder give way to each other only this close to their shared pile, in tiles:
        /// over a long forwarding leg neither stands idle while the other is still far off.</summary>
        private const int PileClearance = 3;
        private static Predicate<ForestMachine> DeliversTo(TimberStack pile) => other =>
            other.Kind == ForestMachineKind.Harvester && other.Target == pile && other.Cargo > .0001f &&
            (other.State == ForestMachineState.Unloading || other.State == ForestMachineState.Driving && other.Goal == ForestMachineState.Unloading);
        private static bool NearPathEnd(ForestMachine machine) => machine.Path.Length - 1 - machine.PathPosition <= PileClearance;
        private int TilesApart(int a, int b) => terrain.TryGetTileCenter(a, out var from) && terrain.TryGetTileCenter(b, out var to)
            ? (int)Math.Round((to - from).Length / terrain.TileWidth) : int.MaxValue;

        /// <summary>Where the processor puts its load down: on its stack, or at the road-side docks of its mill.</summary>
        private List<int> ProcessorDrop(TimberStack stack, int mill) => stack != null ? [stack.Tile] : DestinationDocks(mill);

        private static void StartProcessorOrder(ForestMachine machine, TimberStack stack, bool hasTimber, TimberHaulOrder haul, int mill = -1)
        {
            Release(machine);
            machine.Target = stack; machine.Destination = mill; machine.HasWork = hasTimber; machine.Haul = haul;
            Restart(machine);
        }

        private bool InTimberSource(int tile, int compartment) => compartment == 0 || CompartmentAt(tile)?.Number == compartment;
        private float SourceTimber(int tile, int compartment) => InTimberSource(tile, compartment) ? DesignatedTimber(tile) : 0;

        internal IEnumerable<int> FindHaulSourceWork(ForestMachine processor, HashSet<int> sources, WorkResult<int[]> path) =>
            FindPathWork(null, OrderOrigin(processor), sources.Contains, path, agent: processor);
        private bool IsDepotTile(int tile) => Depots.Exists(d => Array.IndexOf(d.Footprint, tile) >= 0);

        /// <summary>The forwarder's work: carry <paramref name="source"/> to <paramref name="destination"/> until it is empty.</summary>
        internal bool AssignForwarder(ForestMachine machine, TimberStack source, int destination) { var result = new WorkResult<bool>(); SimulationWork.Complete(AssignForwarderWork(machine, source, destination, result)); return result.Value; }

        internal IEnumerable<int> AssignForwarderWork(ForestMachine machine, TimberStack source, int destination, WorkResult<bool> result)
        {
            if (destination == source.Tile) { Status = "A cél nem lehet maga a forrás sarang."; yield break; }
            var industry = MillAt(destination);
            if (industry is { AcceptsWood: false }) { Status = WoodRejected; yield break; }
            bool mill = industry != null;
            if (!mill && StackAt(destination) == null && !CanPlaceStack(destination)) { Status = "Ide nem rakható sarang."; yield break; }
            var path = new WorkResult<int[]>();
            foreach (int unit in ForwarderPathWork(machine, OrderOrigin(machine), source.Tile, path)) yield return unit;
            if (path.Value == null) { Status = "A forwarder nem talál utat a forrás saranghoz."; yield break; }
            foreach (int unit in ForwarderPathWork(machine, path.Value[^1], destination, path)) yield return unit;
            if (path.Value == null) { Status = "A forrás sarangtól nem vezet út a célig."; yield break; }
            string rejection = MachineOrderRejection(machine, source, mill);
            yield return 1;
            if (rejection != null) { Status = rejection; yield break; }
            if (!mill && StackAt(destination) == null && !PlaceStack(destination)) yield break;
            StartForwarderOrder(machine, source, destination);
            Status = mill ? "A forwarder a malomba hordja a sarangot." : "A forwarder áthordja a sarangot.";
            result.Value = true;
        }

        private static void StartForwarderOrder(ForestMachine machine, TimberStack source, int destination)
        {
            Release(machine);
            machine.Source = source; machine.Destination = destination;
            Restart(machine);
        }

        private static void StowGrapple(ForestMachine machine)
        {
            if (machine.GrapplePiece is { } held) machine.Pieces = [..machine.Pieces, held];
            machine.GrapplePiece = null;
            machine.Grades += machine.GrappleGrades; machine.GrappleGrades = default;
            machine.Cargo += machine.LogTransferVolume; machine.CargoValue += machine.LogTransferValue;
            machine.BundleOnGround = false;
            machine.LogTransferVolume = 0; machine.LogTransferValue = 0; machine.LogCycleDuration = 0; machine.WorkTime = 0;
        }

        private static void Release(ForestMachine machine)
        {
            StowGrapple(machine);
            machine.ProcessorStem = null;
            machine.Site = null; machine.Source = null; machine.Target = null; machine.Destination = -1; machine.HomeRequested = false;
            machine.Crew?.Clear();
        }

        private static int OrderOrigin(ForestMachine machine) => machine.Path[Math.Clamp((int)Math.Ceiling(machine.PathPosition), 0, machine.Path.Length - 1)];

        private static void Restart(ForestMachine machine)
        {
            if (machine.Home?.Move.Machine == machine.Id) machine.Home.Move = default;
            if (machine.State == ForestMachineState.Parked && machine.Home != null && machine.Tile == machine.Home.TileId) {
                machine.SteeringDriver = null; machine.PreviousRigPose = null; machine.Presentation.Reset();
            }
            if (machine.State != ForestMachineState.Driving) machine.State = ForestMachineState.Parked;
            else {
                // Finish only the current segment, then plan the new job from its physical endpoint.
                int last = Math.Clamp((int)Math.Ceiling(machine.PathPosition), 0, machine.Path.Length - 1);
                Array.Resize(ref machine.Path, last + 1);
                machine.Goal = ForestMachineState.Parked;
            }
        }

        /// <summary>Is wood still on its way to this stack (a processor, forwarder or truck will bring more)?</summary>
        private readonly record struct SupplyEdge(ForestMachine Machine = null, FleetTruck Truck = null);
        private IEnumerable<int> BuildSupplyIndexWork(Dictionary<int, List<SupplyEdge>> index)
        {
            void Add(int tile, SupplyEdge edge) {
                if (!index.TryGetValue(tile, out var list)) index.Add(tile, list = new());
                list.Add(edge);
            }
            foreach (var machine in Machines) {
                yield return 1;
                int tile = machine.Kind == ForestMachineKind.Harvester ? machine.Target?.Tile ?? -1 : machine.Source != null || machine.Skidder ? machine.Destination : -1;
                if (tile >= 0) Add(tile, new(Machine: machine));
            }
            foreach (var truck in Trucks) {
                yield return 1;
                if (truck.Target != null && truck.Source != null) Add(truck.Target.Tile, new(Truck: truck));
            }
        }
        internal bool BeingFed(TimberStack stack)
        {
            var index = new Dictionary<int, List<SupplyEdge>>(); SimulationWork.Complete(BuildSupplyIndexWork(index));
            var result = new WorkResult<bool>(); SimulationWork.Complete(BeingFedWork(stack, result, index)); return result.Value;
        }
        // A processor resting until the season reopens keeps its order, but wood already cut must not wait months for it.
        private bool OutOfSeason(ForestMachine machine) =>
            Tuning[Tune.SeasonalForestry] >= .5 && machine.State == ForestMachineState.Parked && machine.Cargo <= .0001f &&
            Sites.TrueForAll(site => site.Estate != machine.Estate || machine.Site != null && machine.Site != site ||
                !InSeason(site));
        /// <param name="holdsWood">The carrier has wood to take now; with none it keeps waiting through a closed season.</param>
        private IEnumerable<int> BeingFedWork(TimberStack stack, WorkResult<bool> result, Dictionary<int, List<SupplyEdge>> index, bool holdsWood = false)
        {
            result.Value = false;
            if (stack == null) yield break;
            var pending = new Queue<TimberStack>(); var visited = new HashSet<TimberStack> { stack }; pending.Enqueue(stack);
            while (pending.Count > 0) {
                yield return 1;
                var current = pending.Dequeue();
                if (!index.TryGetValue(current.Tile, out var suppliers)) continue;
                foreach (var edge in suppliers) {
                    yield return 1;
                    TimberStack source;
                    if (edge.Machine is { } machine) {
                        if (machine.Kind == ForestMachineKind.Harvester) {
                            if (machine.Target == current && !(holdsWood && OutOfSeason(machine)) && machine.Rule("supply.active", reachable: machine.HasWork) >= .5) { result.Value = true; yield break; }
                            continue;
                        }
                        if (machine.Skidder && machine.Site != null && machine.Destination == current.Tile) { result.Value = true; yield break; }
                        if (machine.Destination != current.Tile || machine.Source == null) continue;
                        source = machine.Source;
                        if (machine.Rule("supply.active", reachable: machine.HasWork) >= .5) { result.Value = true; yield break; }
                    } else {
                        var truck = edge.Truck;
                        if (truck.Target != current || truck.Source == null) continue;
                        source = truck.Source;
                        if (rules.Evaluate(Behaviors, "supply.active", "truck", (ulong)truck.Id, TruckInputs(truck)) >= .5) { result.Value = true; yield break; }
                    }
                    if (visited.Add(source)) pending.Enqueue(source);
                }
            }
        }

        /// <summary>Calls a machine back to its depot: it puts down what it carries, then drives home.</summary>
        internal void SendHome(ForestMachine machine)
        {
            if (!machine.Working) return;
            machine.HomeRequested = true;
            Status = "Hazahívva: leteszi, ami nála van, és visszamegy a telephelyre.";
        }

        private IEnumerable<int> GoHomeWork(ForestMachine machine)
        {
            // Releasing a job must never discard a load or a log held by the crane, regardless of the authored decision.
            if (machine.Cargo > .0001f || machine.LogTransferVolume > .0001f) { machine.State = ForestMachineState.Parked; yield break; }
            var site = machine.Site;
            var result = new WorkResult<int[]>();
            if (machine.Home != null) foreach (int unit in FindPathWork(site, machine.Tile, t => t == machine.Home.TileId, result, networkOnly: machine.Kind == ForestMachineKind.Forwarder, agent: machine)) yield return unit;
            int[] path = result.Value;
            if (machine.Home != null && path == null) { machine.State = ForestMachineState.Parked; machine.HomeRequested = true; yield break; }
            Release(machine);
            if (path != null) Drive(machine, path, ForestMachineState.Parked);
            else machine.State = ForestMachineState.Parked;
        }

        private System.Collections.Generic.IEnumerable<int> UpdateMachinesWork(double seconds, Dictionary<int, List<SupplyEdge>> supply)
        {
            // Share the current road survey across an estate's processors and their substeps in this update.
            var surveys = new ForestAccess[Estates.Count];
            // Drawing interpolates across the whole tick (all substeps); a new path resets the start to 0.
            foreach (var machine in Machines) { machine.BeginTrafficStep(); machine.PreviousPathPosition = machine.PathPosition; machine.PreviousRigPose = machine.Kinematics?.CapturePresentation(); yield return 1; }
            while (seconds > 1e-9)
            {
                double dt = Math.Min(seconds, 1.0 / 30); seconds -= dt;
                for (int i = 0; i < Machines.Count; i++)
                {
                    yield return 1;
                    var machine = Machines[i];
                    Act(machine.Estate);
                    var actual = machine.State == ForestMachineState.Driving && machine.Goal == ForestMachineState.Unloading
                        ? machine.LastHaulActual : null;
                    if (actual is { Arrived: false } leg)
                        machine.LastHaulActual = leg with { Seconds = leg.Seconds + dt / Tuning[Tune.VehicleTimeScale] };
                    var before = machine.Kinematics?.Units[0];
                    bool running = PrepareMachineStep(machine, dt);
                    double pace = running ? machine.Rule("machine.pace", dt) : 0;
                    if (running && machine.State == ForestMachineState.Driving) {
                        double fuel = machine.FuelUsed;
                        foreach (int unit in AdvanceWork(machine, pace)) yield return unit;
                        if (actual is { Arrived: false } && machine.LastHaulActual is { } underway)
                            machine.LastHaulActual = underway with {
                                Litres = underway.Litres + (machine.FuelUsed - fuel),
                                Arrived = machine.State == ForestMachineState.Unloading
                            };
                    }
                    else if (running && machine.Working && machine.Kind == ForestMachineKind.Harvester) {
                        var access = surveys[machine.Estate];
                        if (access == null && Tuning[Tune.ForestWorkReach] > 0) {
                            access = surveys[machine.Estate] = new ForestAccess(terrain, this);
                            foreach (int unit in access.SurveyWork()) yield return unit;
                        }
                        foreach (int unit in UpdateProcessorWork(machine, pace, access)) yield return unit;
                    }
                    else if (running && machine.Skidder && machine.Site != null) {
                        foreach (int unit in UpdateSkidderWork(machine, dt, pace)) yield return unit;
                    }
                    else if (running && machine.Working) {
                        foreach (int unit in UpdateForwarderWork(machine, pace, supply)) yield return unit;
                    }
                    if (machine.Crew != null && machine.Site != null && (running || machine.Upkeep.Broken))
                        foreach (int unit in UpdateCrewWork(machine, dt)) yield return unit;
                    if (!machine.AtHome && machine.Kinematics is { } rig) {
                        if (!running || machine.Standing || machine.State != ForestMachineState.Driving) machine.SteeringDriver.Stop();
                        double mass = machine.Rule("machine.mass", dt) + machine.LogTransferVolume * Tuning[Tune.TimberDensity];
                        if (machine.Skidder) mass -= .5 * machine.Cargo * Tuning[Tune.TimberDensity];
                        bool paved = terrain.IsRoadTile(machine.Tile) && PavedSurface(machine.Tile) != RoadSurface.Dirt;
                        rig.UpdateSuspension(terrain, before ?? rig.Units[0], dt,
                            Tuning[machine.Kind == ForestMachineKind.Harvester ? Tune.ProcessorMass : Tune.ForwarderMass], mass,
                            paved ? null : GroundTrafficability, surfaceDelay);
                    }
                }
            }
        }

        // Control, service and wear always run before the decision to perform work, including while waiting.
        private bool PrepareMachineStep(ForestMachine machine, double dt)
        {
            machine.Behaviors = Behaviors;
            var control = Controllers?.Step(machine.Kind == ForestMachineKind.Harvester ? "processor" : "forwarder",
                (ulong)machine.Id, new(dt, machine.Cargo, (int)machine.State, machine.Working, machine.Upkeep.Broken)) ?? BehaviorAction.Autonomous;
            machine.Control = control;
            // Time costs while the machine moves or handles timber; waiting for the rest of the crew is free.
            if ((machine.State != ForestMachineState.Parked || machine.Crew?.Busy == true) && !machine.Upkeep.Broken)
                MachineCost(machine, dt * Tuning[machine.Skidder ? Tune.SkidderHourCost : machine.Kind == ForestMachineKind.Harvester ? Tune.ProcessorHourCost : Tune.ForwarderHourCost]);
            if (machine.Rule("control.home", dt) >= .5) SendHome(machine);
            bool wait = machine.Rule("control.allow", dt) < .5;
            int upkeep = (int)machine.Rules.Evaluate(machine.Behaviors, "control.upkeep",
                machine.Kind == ForestMachineKind.Harvester ? "processor" : "forwarder", (ulong)machine.Id,
                machine.RuleInputs(dt) with { DecisionAllow = wait ? 0 : 1 });
            if (upkeep == 1 && WorkshopAvailable(machine.Home, machine.Upkeep)) MachineCost(machine, machine.Upkeep.Service(dt, Tuning));
            // Wear and breakdowns: rough trails and loads strain the machine; broken, it waits for the mechanic.
            if (upkeep != 2) return !wait;
            float rough = RoughForUpkeep(machine.Tile);
            float strain = (float)Tuning.VehicleRules.Evaluate(ForesTycoon.Rules.VehicleResponse.Strain, [(int)machine.Kind + 1, machine.CargoFill, machine.State == ForestMachineState.Felling ? 1 : 0, rough]);
            bool running = machine.Upkeep.Operate(dt, strain, out double repair, Tuning);
            if (repair > 0) { MachineCost(machine, repair); Status = $"{MachineName(machine)} megjavítva ({repair:N0} eFt)."; }
            if (!running && machine.Upkeep.RepairLeft >= Tuning[Tune.RepairSeconds] - dt)
                Status = $"{MachineName(machine)} elromlott: a szerelő úton van.";
            return running && !wait;
        }

        private void Drive(ForestMachine machine, int[] path, ForestMachineState goal)
        {
            if (machine.Home?.Move.Machine == machine.Id) machine.Home.Move = default;
            machine.WorkDeparture = path.Length > 1 &&
                (machine.State is ForestMachineState.Felling or ForestMachineState.Loading or ForestMachineState.Unloading ||
                    machine.Kind == ForestMachineKind.Forwarder && machine.State == ForestMachineState.Parked && !machine.InYard) && machine.Kinematics != null
                ? machine.Kinematics.Units[0].Axle : null;
            machine.SteeringDriver?.Stop();
            machine.SteeringDriver?.NewLeg();
            machine.EnteredRut = null;
            machine.Passing = null;
            machine.Path = path; machine.PathPosition = machine.PreviousPathPosition = 0;
            // A trail left alone for years must not grow over in front of the machine that is on its way along it.
            foreach (int tile in path) if (terrain.IsSkidTrail(tile)) terrain.SetSkidTrailState(tile, terrain.GetSkidTrailWear(tile), 0);
            machine.PathBlocked = false;
            machine.ProcessorStem = null;
            machine.Goal = goal; machine.WorkTime = 0;
            machine.State = path.Length > 1 || machine.Bundle != null && goal == ForestMachineState.Unloading
                ? ForestMachineState.Driving : goal;
        }

        // Where a machine waits for its bay: a forwarder on the last edge. A skidder waits before it pulls over to the pile,
        // or the long stems behind it would lie across the road and keep the truck in the bay from leaving.
        // Past this point the bay is its own: asking again further on would let it and a truck wait for each other.
        // Where the trail has only just joined the road it waits on the trail: in the junction it would stand in that truck's way out.
        private int BayWait(ForestMachine m)
        {
            if (!m.Skidder) return m.Path.Length - 2;
            int wait = Math.Max(0, m.Path.Length - 4);
            for (int i = wait; i > 0 && i >= wait - 1; i--)
                if (terrain.IsSkidTrail(m.Path[i - 1]) && !terrain.IsSkidTrail(m.Path[i])) return i - 1;
            return wait;
        }
        // Claim the run to the bay as soon as the machine enters it, before its centre changes tile.
        private bool UsesBay(ForestMachine m, int tile) => m.Kind == ForestMachineKind.Forwarder &&
            (m.State == ForestMachineState.Driving
                ? m.Tile == tile || m.Path[^1] == tile && m.PathPosition > BayWait(m)
                : m.State is ForestMachineState.Loading or ForestMachineState.Unloading && m.Tile == tile);

        internal bool ForwarderAt(int tile) => Machines.Exists(m => UsesBay(m, tile));

        private bool BayUnavailable(ForestMachine machine, int tile)
        {
            if (machine.Goal == ForestMachineState.Unloading && IncomingSpace(null, StackAt(machine.Destination)) <= 0) return true;
            // One that only crosses the bay may be waiting there for this very machine to come off the trail.
            bool knot = machine.WorkTime > VehicleSystem.KnotSeconds;
            if (Machines.Exists(other => other != machine && UsesBay(other, tile) &&
                !(knot && other.State == ForestMachineState.Driving && other.Standing && other.Path[^1] != tile))) return true;
            // The processor's delivery comes first: the forwarder waits one tile short until the pile is its own.
            // Not for one that a full pile, or this very queue on the trail, keeps from getting there.
            if (machine.Goal == ForestMachineState.Loading && machine.Source.FreeSpace > .0001f) {
                var delivers = DeliversTo(machine.Source);
                if (Machines.Exists(m => delivers(m) && (m.State != ForestMachineState.Driving || m.WorkTime < StemPatienceSeconds))) return true;
            }
            // Nor does it draw up beside a processor that is only just leaving the pile.
            if (machine.Goal == ForestMachineState.Loading && Machines.Exists(m => m.Kind == ForestMachineKind.Harvester &&
                m.State == ForestMachineState.Driving && m.WorkTime < StemPatienceSeconds && !m.Upkeep.Broken &&
                (m.Tile == machine.Source.Tile || m.Tile == tile))) return true;
            foreach (var t in Trucks) {
                if (t.Vehicle is not {} v || v.TransitArrived || v.AtDepotGate) continue;
                double at = VehicleRoadRoute.Directed(v.RoutePosition, v.Route.Length - 1, out _);
                double gap = v.Route[0] == tile ? at : v.Route[^1] == tile ? v.Route.Length - 1 - at : double.PositiveInfinity;
                if (VehicleSystem.InsideBayLine(gap)) return true;
                if (gap <= VehicleSystem.BayLine + 1e-6 && !v.Broken && !v.RouteBlocked &&
                    (t.Phase == TruckPhase.ToWork || v.TransportState == VehicleTransportState.Returning ? AvailableFor(t) > 0 :
                        v.TransportState == VehicleTransportState.Hauling && (t.Target == null || t.Target.FreeSpace >= v.CargoAmount)) &&
                    VehicleSystem.BayOrder(v, gap).CompareTo((-machine.WorkTime, 1d, machine.Id, 1)) < 0) return true;
            }
            return false;
        }

        private IEnumerable<int> AdvanceWork(ForestMachine machine, double dt)
        {
            if (machine.Bundle is { } pile) {
                // Reach and close first. Neither the axle nor the pile follows the route until lifted.
                machine.Standing = true;
                float t = pile.Lift + (float)dt / GroundBundle.Seconds;
                machine.Bundle = t >= 1 ? null : pile with { Lift = t };
                yield break;
            }
            float speed = (float)machine.Rule("machine.speed", dt);
            double remainingSeconds = dt;
            machine.Standing = machine.AwaitsBay = false; machine.YieldsTo = -1;
            if (machine.InYard && Machines.Exists(other => other.Home == machine.Home &&
                other.State == ForestMachineState.Driving && other.Path[0] == machine.Home.TileId &&
                other.PathPosition is > 0 and < ForestMachine.FollowingGap)) {
                machine.Standing = true;
                yield break;
            }
            double aside = 0;
            double clearRoad = !machine.Arrived && speed > 0 ? ClearRoad(machine, out aside) : double.PositiveInfinity;
            machine.Blocked = clearRoad <= 1e-6 ? machine.Blocked + dt : 0;
            if (clearRoad <= 1e-6) {
                machine.Standing = true; machine.WorkTime += dt;
                if (machine.WorkTime > 30 && machine.YieldsTo < 0 && !terrain.IsRoadTile(machine.Tile))
                    Status = $"{MachineName(machine)} vár: a nyomot egy álló jármű vagy gép foglalja el.";
                yield break;
            }
            do {
                yield return 1;
                int segment = Math.Min((int)Math.Floor(machine.PathPosition), machine.Path.Length - 2);
                // Water that rose over the trail closes it, but a machine already between two tiles drives out of it.
                if (segment >= 0 && (!CanMachineTraverse(machine, machine.Path[segment], machine.Path[segment + 1]) ||
                    machine.PathPosition == segment && Wet(machine.Path[segment + 1]))) {
                    // Never move across a missing edge or snap a machine out of a broken segment.
                    if (Math.Abs(machine.PathPosition - Math.Round(machine.PathPosition)) < 1e-8) {
                        var replacement = new WorkResult<int[]>();
                        foreach (int unit in MachineContinuationWork(machine, machine.Tile, replacement)) yield return unit;
                        if (replacement.Value != null) { Drive(machine, replacement.Value, machine.Goal); yield break; }
                    }
                    Status = "Az útvonal megszakadt; a gép rakománnyal együtt vár az úthálózat helyreállítására.";
                    machine.PathBlocked = machine.Standing = true;
                    yield break;
                }
                machine.PathBlocked = false;
                if (machine.Arrived || remainingSeconds <= 0 || speed <= 0) break;
                if (machine.PathPosition == segment && CrossingClosed(machine.Path[segment + 1]) && !CrossingClosed(machine.Path[segment])) { machine.Standing = true; yield break; }
                double toBoundary = segment + 1 - machine.PathPosition;
                int before = machine.Tile;
                int from = machine.Path[segment], to = machine.Path[segment + 1];
                if (machine.Kind == ForestMachineKind.Forwarder && segment == BayWait(machine) &&
                    machine.Goal is ForestMachineState.Loading or ForestMachineState.Unloading &&
                    machine.PathPosition <= segment && BayUnavailable(machine, machine.Path[^1])) {
                    // Drive resets this saved clock both on dispatch and arrival.
                    machine.WorkTime += dt;
                    machine.Standing = machine.AwaitsBay = true;
                    yield break;
                }
                var first = DrivingCentre(from);
                var last = DrivingCentre(to);
                float grade = SegmentGrade(first, last);
                float aheadRut = machine.EnteredRut ?? terrain.GetSkidTrailWear(to);
                double segmentSpeed = speed / TravelTimeFactor(to, grade, machine.Kind == ForestMachineKind.Forwarder ? machine.CargoFill : 0, aheadRut);
                bool RoadBend(int i) => terrain.IsRoadTile(machine.Path[i - 1]) &&
                    terrain.IsRoadTile(machine.Path[i]) && terrain.IsRoadTile(machine.Path[i + 1]);
                if (machine.Kind == ForestMachineKind.Forwarder) {
                    // Trail bends and landing approaches have no regular road radius.
                    double progress = machine.PathPosition - segment;
                    if (progress < .6 && MachineGuide.Corner(machine.Path, segment) && !RoadBend(segment) ||
                        progress > .35 && MachineGuide.Corner(machine.Path, segment + 1) && !RoadBend(segment + 1) ||
                        Math.Abs(machine.Kinematics?.Steer ?? 0) > .3)
                        segmentSpeed = Math.Min(segmentSpeed, 5 / TileMetres);
                }
                if (machine.Crew is { Backing: true } people && machine.Path[^1] == people.Stand) segmentSpeed = Math.Min(segmentSpeed, BackingSpeed / TileMetres);
                double grip = 1 - (machine.Kinematics?.DriveSlip ?? 0);
                segmentSpeed *= grip;
                // Out of its bay it may still have to turn round: that is no new start from the bay.
                if (machine.InYard && machine.Kinematics?.Turning != true && ParkingBay(machine) >= 0 && !machine.Home.Manoeuvre(dt, false, machine: machine.Id)) {
                    machine.Standing = machine.Home.Move.Machine != machine.Id;
                    yield break;
                }
                // Keep accelerated play on the same curved guide as normal speed.
                double interval = machine.Kind == ForestMachineKind.Forwarder ? Math.Min(remainingSeconds, 1d / 30) : remainingSeconds;
                const double scale = Engine.WorldScale.MetresToWorld;
                var start = segment == 0 && machine.WorkDeparture is { } origin
                    ? origin : new PlanPoint(first.X / scale, first.Y / scale);
                var end = new PlanPoint(last.X / scale, last.Y / scale);
                double? facing = null;
                if (machine.Kind == ForestMachineKind.Harvester && machine.Goal == ForestMachineState.Unloading &&
                    machine.Target != null && segment == machine.Path.Length - 2)
                    (end, facing) = ProcessorLanding(machine, to);
                var landing = machine.Kind == ForestMachineKind.Forwarder && segment >= machine.Path.Length - 4 &&
                    machine.Goal is ForestMachineState.Loading or ForestMachineState.Unloading
                    ? ForwarderLanding(machine, machine.Goal, machine.Kinematics?.Units[0].Yaw ?? Math.Atan2(end.Y - start.Y, end.X - start.X)) : null;
                if (segment == machine.Path.Length - 2 && landing is { } dock) (end, facing) = dock;
                // A straight run-in to the landing keeps to its side of the road, so the trailer ends up in line as well.
                var pullOver = PullOver(machine);
                if (segment == machine.Path.Length - 3) end += pullOver;
                if (segment == machine.Path.Length - 2 && (segment > 0 || machine.WorkDeparture == null)) start += pullOver;
                PlanPoint Guide(int i) {
                    if (i == segment) return start;
                    if (i == segment + 1) return end;
                    if (i == machine.Path.Length - 1 && landing.HasValue) return landing.Value.Axle;
                    if (i == 0 && machine.WorkDeparture.HasValue) return machine.WorkDeparture.Value;
                    var centre = DrivingCentre(machine.Path[i]);
                    var at = new PlanPoint(centre.X / scale, centre.Y / scale);
                    return i == machine.Path.Length - 2 ? at + pullOver : at;
                }
                double metresPerTile = (end - start).Length;
                if (machine.SteeringDriver == null) {
                    var (axle, heading) = MachineGuide.Sample(Guide, machine.Path.Length, machine.PathPosition);
                    machine.SteeringDriver = new(new VehicleKinematics(VehicleGeometryProfiles.Machine(machine.Tuning, machine.Kind, machine.Skidder), axle, heading));
                    machine.PreviousRigPose = machine.Kinematics.CapturePresentation();
                }
                bool Corner(int i) => MachineGuide.Corner(machine.Path, i);
                double radius = machine.SteeringDriver.CornerRadius;
                double link = Math.Max(.01, metresPerTile);
                double free = Math.Min(clearRoad, link * toBoundary + (machine.Path.Length - segment - 2) * TileMetres);
                // A custom speed curve scales time along the route. Scale acceleration
                // by its square so the required braking distance stays the same.
                double designSpeed = machine.Kind == ForestMachineKind.Harvester ? HarvesterSpeed :
                    ForwarderSpeed + (ForwarderLoadedSpeed - ForwarderSpeed) * machine.CargoFill;
                double ratio = speed / designSpeed;
                double paceFactor = grip * ratio * ratio;
                double acceleration = 2.35 / (1 + .7 * machine.CargoFill);
                double braking = 2.8 * paceFactor;
                double targetSpeed = segmentSpeed * TileMetres;
                double drag = machine.Skidder ? VehicleDynamics.SkiddingForce(
                    machine.Cargo * Tuning[Tune.TimberDensity], SurfaceLoss(to, aheadRut)) : 0;
                if (drag > 0) {
                    double deceleration = drag / Math.Max(1, machine.Rule("machine.mass", interval));
                    targetSpeed *= acceleration / (acceleration + deceleration);
                    acceleration = Math.Max(.1, acceleration - deceleration);
                }
                if (terrain.IsRoadTile(from) && terrain.IsRoadTile(to))
                    targetSpeed = MachineGuide.ApproachSpeed(machine.Path, Guide, machine.PathPosition, link, TileMetres,
                        targetSpeed, braking, interval, machine.CargoFill, i => LaneOffset(machine, i, aside) * TileMetres, RoadBend, radius: radius);
                double travel = machine.SteeringDriver.MachineTravel(targetSpeed, free,
                    acceleration * paceFactor, braking, interval);
                if (travel <= 0) { machine.Standing = true; yield break; }
                // Turn round where the whole swing is free of water, trees and other rigs; until then back out, as the driver would.
                double outbound = Math.Atan2(end.Y - start.Y, end.X - start.X);
                bool backing = machine.Crew is { Backing: true } crew && machine.Path[^1] == crew.Stand;
                bool turns = !backing && machine.PathPosition == segment && (segment == 0 ||
                    segment < machine.Path.Length - 4 && !terrain.IsRoadTile(machine.Path[segment]));
                int side = 0;
                if (turns && !machine.InYard && !machine.Kinematics.Turning && machine.Kinematics.NeedsTurn(outbound))
                    turns = (side = TurnSide(machine, start, outbound)) != 0;
                if (turns && machine.Kinematics.TurnOut(start, outbound, travel, interval, side: side)) {
                    Fuel(machine, machine.Rule("machine.fuel", interval));
                    remainingSeconds -= interval;
                    continue;
                }
                double distance = travel >= link * toBoundary ? toBoundary : travel / link;
                machine.PathPosition = distance == toBoundary ? segment + 1 : machine.PathPosition + distance;
                if (machine.Passing is { } pass && (machine.Arrived || machine.PathPosition >= pass.Centre + PassingMove.HalfLength))
                    machine.Passing = null;
                double fraction = machine.PathPosition - segment;
                var (point, direction) = MachineGuide.Sample(Guide, machine.Path.Length, Math.Min(machine.PathPosition, segment + 1 - 1e-9), radius, Corner);
                // The road is billed by the tile line, whatever arc the axles take through a bend.
                double metres = metresPerTile * distance, step = interval * (distance * link / travel);
                double sampled = Math.Min(machine.PathPosition, segment + 1 - 1e-9);
                point -= PlanPoint.Left(direction) * (LaneOffset(machine, sampled, aside) * TileMetres);
                if (facing is double yaw) {
                    // In reverse the cab faces away from the direction of travel.
                    if (machine.Kind == ForestMachineKind.Forwarder && Math.Cos(yaw - direction) < 0) yaw += Math.PI;
                    direction += VehicleKinematics.Wrap(yaw - direction) * TimberHandlingPose.Ease((float)fraction);
                }
                // A machine that starts off its line steers back onto it as it drives instead of jumping there.
                PlanPoint? preview = null;
                if (metresPerTile > .01) {
                    var rig = machine.Kinematics;
                    bool reverse = Math.Cos(direction - rig.Units[0].Yaw) < -.3;
                    // On the final approach to the pile, aim close enough to line up
                    // both bogies before the crane needs to reach the first log.
                    double ahead = 5;
                    if (reverse && rig.Profile.Steering == SteeringGeometry.Articulated)
                        ahead += rig.Profile.FrontLength + rig.Profile.RearLength;
                    else if (!landing.HasValue)
                        ahead = Math.Max(ahead, Math.Min(rig.Profile.PreviewDistance(segmentSpeed * TileMetres), metresPerTile * .75));
                    double goal = sampled + ahead / metresPerTile, lastIndex = machine.Path.Length - 1;
                    if (goal < lastIndex) {
                        var (look, tangent) = MachineGuide.Sample(Guide, machine.Path.Length, goal, radius, Corner);
                        // Follow the whole lane change. Holding today's offset at the distant
                        // target delays steering out until the trailer is already alongside.
                        double swing = machine.Passing?.Offset(goal) ?? aside;
                        preview = look - PlanPoint.Left(tangent) * (LaneOffset(machine, goal, swing) * TileMetres);
                    } else {
                        preview = Guide(machine.Path.Length - 1) + PlanPoint.Forward(direction) * ((goal - lastIndex) * metresPerTile)
                            - PlanPoint.Left(direction) * (LaneOffset(machine, lastIndex, aside) * TileMetres);
                    }
                }
                machine.Kinematics.Follow(point, direction, metres * 1.5, step, preview);
                // On the road again: the next standing place starts its parking afresh.
                machine.SteeringDriver.NewLeg();
                var (surface, condition) = MachineSurface(to);
                float mass = (float)machine.Rule("machine.mass", step);
                double traction = VehicleDynamics.TractionFuel(Tuning.Truck, mass, grade, surface, condition, metres / grip, drag);
                Fuel(machine, machine.Rule("machine.fuel", step) + traction);
                clearRoad -= distance * link;
                remainingSeconds -= step;
                int after = machine.Tile;
                if (distance == toBoundary) machine.EnteredRut = null;
                else if (after != before && terrain.IsSkidTrail(to)) machine.EnteredRut = aheadRut;
                if (after != before) Passage?.Invoke(new(after,
                    machine.Kind == ForestMachineKind.Harvester ? TrafficVehicleKind.Processor : TrafficVehicleKind.Forwarder,
                    machine.Id, machine.Rule("machine.mass", dt), machine.CargoFill));
            } while (remainingSeconds > 1e-9 && !machine.Arrived);
            if (machine.Arrived) {
                if (machine.Goal == ForestMachineState.Parked && machine.Home?.TileId == machine.Tile &&
                    ParkingBay(machine) >= 0 && !machine.Home.Manoeuvre(dt, true, machine: machine.Id)) {
                    machine.Standing = machine.Home.Move.Machine != machine.Id;
                    yield break;
                }
                machine.State = machine.Goal; machine.WorkTime = 0;
            }
        }

        private (RoadSurface Surface, float Condition) MachineSurface(int tile)
        {
            if (Vehicles?.RoadState != null) return Vehicles.RoadState(tile);
            if (!terrain.IsRoadTile(tile)) return (RoadSurface.Dirt, 1 - terrain.GetSkidTrailWear(tile));
            return (PavedSurface(tile), terrain.GetRoadCondition(tile));
        }

        /// <summary>How much the ground rocks a machine that drives over it, 0 … 1.</summary>
        internal float RoadShake(int tile)
        {
            var (surface, condition) = MachineSurface(tile);
            return Vehicle.Shake(surface, 1 - condition);
        }

        private RoadSurface PavedSurface(int tile) => terrain.GetRoadPaving(tile).Surface() switch {
            RoadPaving.Asphalt => RoadSurface.Asphalt, RoadPaving.Macadam => RoadSurface.Gravel, _ => RoadSurface.Dirt };

        private double uphillDelay, surfaceDelay, loadedRutDelay, rainDelay, snowGripLoss;
        internal Func<int, double> SnowCover;
        internal float WithSnow(int tile, float condition) => condition * (float)(1 - snowGripLoss * (SnowCover?.Invoke(tile) ?? 0));
        internal Func<int, float> GroundTrafficability;
        internal Func<int, double> RainIntensity;
        internal double OutdoorWorkTimeFactor(int tile) => 1 + rainDelay * (RainIntensity?.Invoke(tile) ?? 0);

        private static float SegmentGrade(OpenTK.Mathematics.Vector3 from, OpenTK.Mathematics.Vector3 to)
        {
            float horizontal = (to.Xy - from.Xy).Length;
            return horizontal > 0 ? (to.Z - from.Z) / horizontal : 0;
        }

        private float SurfaceLoss(int tile, float? rut = null)
        {
            bool road = terrain.IsRoadTile(tile);
            float condition = road ? terrain.GetRoadCondition(tile) : 1 - (rut ?? terrain.GetSkidTrailWear(tile));
            if (!road)
                condition *= GroundTrafficability?.Invoke(tile) ?? 1;
            else if (terrain.GetRoadPaving(tile) == RoadPaving.Dirt)
                condition = Math.Min(condition, GroundTrafficability?.Invoke(tile) ?? 1);
            return 1 - WithSnow(tile, Math.Clamp(condition, 0, 1));
        }

        // The extraction road (dirt) is the forest machine's own ground, as good to it as a trail; a truck crawls on it.
        private double TravelTimeFactor(int tile, float grade, float forwarderFill, float rut, bool truck = false)
        {
            double paving = !terrain.IsRoadTile(tile) ? 1 : PavedSurface(tile) switch { RoadSurface.Asphalt => 1.15, RoadSurface.Dirt => truck ? .8 : 1, _ => 1 };
            double rutPenalty = loadedRutDelay * forwarderFill * rut;
            double factor = (1 + uphillDelay * Math.Max(0, grade) + (surfaceDelay + rutPenalty) * SurfaceLoss(tile, rut)) / paving;
            return OverlandOnly(tile) ? factor * Tuning[Tune.OverlandCost] : factor;
        }

        private float RoughForUpkeep(int tile)
        {
            float loss = SurfaceLoss(tile);
            return !terrain.IsRoadTile(tile) || terrain.GetRoadPaving(tile) == RoadPaving.Dirt
                ? .5f + .5f * loss : loss;
        }

        private OpenTK.Mathematics.Vector3 DrivingCentre(int tile)
        {
            if (!terrain.TryGetNetworkSurface(tile, out var centre, out _))
                terrain.TryGetTileCenter(tile, out centre);
            return centre;
        }

        private void Fuel(ForestMachine machine, double litres)
        {
            litres *= machine.Upkeep.Fuel(Tuning) / machine.Upkeep.Pace(Tuning);   // a worn machine burns more for the same work
            machine.FuelUsed += litres;
            if (litres > 0) MachineCost(machine, Gameplay.Evaluate("economy.fuelCost", litres, Tuning[Tune.DieselPrice]));
        }

        internal static string MachineName(ForestMachine machine) =>
            (machine.Kind == ForestMachineKind.Harvester ? "A processzor #" : machine.Skidder ? "A vonszoló #" : "A forwarder #") + machine.Id;

        // The processor still owns the lifted piece until the head opens above the landing.
        internal const double ProcessorDropSeconds = 2.4;
        /// <summary>Lining up beside a stack or a tree: metres and radians per second of machine time.</summary>
        private const double SettleSpeed = 3, SettleTurn = 1.6;
        private bool UnloadStep(ForestMachine machine, int destination, double dt)
        {
            if (machine.LogCycleDuration <= 0) {
                if (machine.Cargo <= .0001f) return true;
                if (MillAt(destination) is { AcceptsWood: false }) { Status = WoodRejected; return false; }
                // Once the batch is on the ground the crane traverses the row. Driving
                // between pieces would put the wheels in the pickup area.
                if (MillAt(destination) == null && machine.Bundle == null) {
                    var (axle, yaw) = ProcessorLanding(machine, destination);
                    if (machine.SteeringDriver == null)
                        machine.SteeringDriver = new(new VehicleKinematics(VehicleGeometryProfiles.Machine(machine.Tuning, machine.Kind, machine.Skidder), axle, yaw));
                    else if (!machine.SteeringDriver.Park(axle, yaw, SettleSpeed * dt, SettleTurn * dt, dt)) return false;
                }
                if (LowerBundle(machine, beside: false, dt)) return false;
                machine.LogCycleDuration = ProcessorDropSeconds * OutdoorWorkTimeFactor(destination);
                machine.WorkTime = 0;
            }
            double duration = machine.LogCycleDuration;
            if (!CanMoveTimber(machine, dt)) return false;
            double release = duration * ForwarderLoading.Release;
            double next = Math.Min(duration, machine.WorkTime + dt);
            if (machine.WorkTime < release && next >= release) {
                float amount = Math.Min(machine.TopVolume, (float)machine.Rule("unloading.amount", duration));
                // The cargo gauge sums hundreds of float feed increments. Its last reading
                // can be a few microlitres short of the actual crosscut in the head.
                if (machine.Pieces.Length == 1 && amount == machine.Cargo && machine.TopVolume - amount < .0001f)
                    amount = machine.TopVolume;
                amount = Math.Min(amount, StackAt(destination)?.FreeSpace ?? float.PositiveInfinity);
                if (amount <= 0) { Status = "A processzor a rakodóhelyen vár a lerakásra."; return false; }
                var piece = machine.TakePiece(amount);
                double value = piece?.Grades.Total.Value ?? machine.CargoValue * amount / machine.Cargo;
                var grades = piece?.Grades ?? machine.Grades.Share(amount, machine.Cargo);
                machine.Grades -= grades;
                machine.Cargo = Math.Max(0, machine.Cargo - amount); machine.CargoValue = Math.Max(0, machine.CargoValue - value);
                Receive(destination, amount, value, grades, piece);
                BookCarry(machine, amount);
                machine.LogContacts++;
            }
            Fuel(machine, machine.Rule("machine.fuel", dt));
            machine.WorkTime = next;
            if (next < duration) return false;
            machine.WorkTime = machine.LogCycleDuration = 0;
            if (machine.Cargo > 0.0001f) return false;
            machine.FollowedTreeInLoad = 0;
            machine.Cargo = 0; machine.CargoValue = 0; machine.Grades = default; machine.Pieces = []; machine.LegacyDiameters = []; machine.Bundle = null;
            return true;
        }

        private IEnumerable<int> UpdateProcessorWork(ForestMachine machine, double dt, ForestAccess access)
        {
            // Logs can be collected even while the camp is closed. Keep the standing order
            // and its carrier assigned during the break, but unload the current partial load.
            bool deferred = false;
            float CollectibleTimber(int tile)
            {
                if (!InTimberSource(tile, machine.SourceCompartment) || OwnSiteAt(tile) is not { } site || machine.Site != null && machine.Site != site) return 0;
                float volume = forest.AvailableTimber(tile, site.MarkedTrees);
                if (volume <= 0) return 0;
                if (access != null && !access.Serves(tile)) { deferred = true; return 0; }
                if (Tuning[Tune.SeasonalForestry] < .5 || CampOpen(site) || tile == machine.Tile && StartedStem(machine) != 0) return volume;
                deferred = true;
                return forest.IndividualTrees.TryGet(tile, out var patch) ? patch.Depot : 0;
            }
            if (machine.State == ForestMachineState.Felling)
            {
                if (LowerBundle(machine, beside: true, dt)) yield break;
                machine.WorkTime += dt;
                int tile = machine.Tile;
                if (machine.ProcessorStem is { FallRemaining: > 0 } falling) {
                    if (!CanLowerStem(machine, falling, dt)) yield break;
                    machine.ProcessorStem = falling with { FallRemaining = Math.Max(0, falling.FallRemaining - dt) };
                    Fuel(machine, machine.Rule("machine.fuel", dt));
                    yield break;
                }
                if (!machine.HomeRequested && InTimberSource(tile, machine.SourceCompartment) && OwnSiteAt(tile) is { } site) {
                    float available = CollectibleTimber(tile);
                    float request = Math.Min((float)machine.Rule("machine.felling", dt / OutdoorWorkTimeFactor(tile), available), Math.Max(0, machine.Capacity - machine.Cargo));
                    if (available > 0 && request > 0) {
                        var choice = new WorkResult<ProcessorStem?>();
                        foreach (int unit in FindProcessorStemWork(machine, site, choice)) yield return unit;
                        if (choice.Value is { } target) {
                            bool reached = ReachProcessorStem(machine, target, dt);
                            machine.ProcessorStem = target;
                            if (!reached) { Fuel(machine, machine.Rule("machine.fuel", dt)); yield break; }
                            if (target.Standing) {
                                double elapsed = Math.Min(ProcessorStem.CutSeconds, target.GripTime + dt * ProcessorStem.CutSeconds / (Tuning[Tune.ProcessorCutTime] * OutdoorWorkTimeFactor(tile)));
                                machine.ProcessorStem = target with { GripTime = elapsed };
                                if (elapsed >= ProcessorStem.CutSeconds) {
                                    var cut = new WorkResult<bool>();
                                    var away = target.Metres - machine.Kinematics.Units[0].Axle;
                                    // Felled across the front, tops to the left: the stem is then drawn through the head past the machine, not into it.
                                    float angle = (float)Math.Atan2(away.Y, away.X) + ProcessorStem.SideFall;
                                    if (!FindClearFall(machine, target, ref angle, out float carryX, out float carryY)) yield break;
                                    foreach (int unit in forest.CutStemWork(tile, target.Id, site.MarkedTrees, angle, cut, carryX, carryY)) yield return unit;
                                    if (cut.Value) {
                                        machine.ProcessorStem = target with { Standing = false, GripTime = ProcessorStem.CutSeconds, FallRemaining = ProcessorStem.FallSeconds,
                                            DirectionX = MathF.Cos(angle), DirectionY = MathF.Sin(angle) };
                                        if (Tuning[Tune.SeasonalForestry] >= .5) ConsumeCampRation(site);
                                    }
                                }
                                Fuel(machine, machine.Rule("machine.fuel", dt));
                                yield break;
                            }
                            if (!CanFeedStem(machine, target)) yield break;
                            GroundTimber? stem = target.Id != 0 && forest.IndividualTrees.TryGet(tile, out var patch)
                                ? patch.Logs?.Find(log => log.Tree.Id == target.Id) : null;
                            var extracted = new WorkResult<float>();
                            foreach (int unit in forest.ExtractTimberWork(tile, request, extracted, site.MarkedTrees, target.Id)) yield return unit;
                            if (target.Species != ForestSpecies.None) machine.UnitPrice = TimberPrice(target.Species);
                            double price = machine.UnitPrice > 0 ? machine.UnitPrice : TimberPrice(ForestSpecies.None);
                            if (FollowedTreeId != 0 && target.Id == FollowedTreeId && extracted.Value > 0)
                                machine.FollowedTreeInLoad = target.Id;
                            site.ExtractedVolume += extracted.Value;
                            if (extracted.Value > 0) machine.Bundle ??= SetDown(machine, beside: true, 0);
                            machine.Cargo += extracted.Value;
                            machine.CargoValue += extracted.Value * price;
                            var grades = Classify(target.Diameter, extracted.Value, price);
                            machine.Grades += grades;
                            if (stem is { Volume: > 0 } log) CutLog.Feed(ref machine.Pieces, log, grades);
                        } else machine.ProcessorStem = null;
                    }
                }
                Fuel(machine, machine.Rule("machine.fuel", dt));
            }
            else if (machine.State == ForestMachineState.Unloading)
            {
                if (!UnloadStep(machine, machine.Target != null ? machine.Tile : machine.Destination, dt)) yield break;
            }
            // The project decides whether to continue locally or request a topology query.
            deferred = false;
            var operation = machine.Workflow(MachineWorkflowStage.BeforeWorkSearch, dt, CollectibleTimber(machine.Tile));
            if (operation == MachineWorkflowOperation.Continue) yield break;
            var timberResult = new WorkResult<int[]>();
            bool collectible = false;
            if (operation is MachineWorkflowOperation.GoToWork or MachineWorkflowOperation.SearchForWork)
                // Out of season nothing is collectible: the sites tell it without walking the whole map in every step.
                foreach (int tile in OwnSites.SelectMany(s => s.Tiles)) { yield return 1; if (collectible = CollectibleTimber(tile) > 0) break; }
            if (collectible)
                foreach (int unit in FindPathWork(null, machine.Tile, t => CollectibleTimber(t) > 0, timberResult, agent: machine)) yield return unit;
            int[] timber = timberResult.Value;
            machine.HasWork = timber != null || deferred;
            if (operation == MachineWorkflowOperation.SearchForWork) operation = machine.Workflow(MachineWorkflowStage.AfterWorkSearch, dt, reachable: timber != null);
            if (operation == MachineWorkflowOperation.ReturnHome && (deferred || machine.WaitWhenEmpty) && timber == null && !machine.HomeRequested)
                operation = MachineWorkflowOperation.Wait;
            if (operation == MachineWorkflowOperation.Deliver)
            {
                // Keep the processor out of the forwarder's swept loading area until it leaves.
                // Waiting at the trees also keeps the last shared road segment free.
                if (machine.Target is { Volume: > .0001f } && Machines.Exists(other => other.Source == machine.Target &&
                    (other.State == ForestMachineState.Loading ||
                     other.State == ForestMachineState.Driving && other.Goal == ForestMachineState.Loading && NearPathEnd(other)))) {
                    Status = "A processzor megvárja, amíg a forwarder befejezi a rakodást.";
                    yield break;
                }
                var stackResult = new WorkResult<int[]>();
                foreach (int unit in FindPathWork(null, machine.Tile, ProcessorDrop(machine.Target, machine.Destination).Contains, stackResult, agent: machine)) yield return unit;
                int[] toStack = stackResult.Value;
                if (toStack != null) { Drive(machine, toStack, ForestMachineState.Unloading); yield break; }
                Status = $"{MachineName(machine)} nem jut vissza a {(machine.Target != null ? "sarangjához" : "üzemhez")}.";
                machine.State = ForestMachineState.Parked; machine.PathBlocked = true;
                yield break;
            }
            if (operation == MachineWorkflowOperation.ReturnHome) { foreach (int unit in GoHomeWork(machine)) yield return unit; }
            else if (operation == MachineWorkflowOperation.GoToWork && timber != null) Drive(machine, timber, ForestMachineState.Felling);
            else if (operation != MachineWorkflowOperation.Continue) machine.State = ForestMachineState.Parked;
        }

        private IEnumerable<int> UpdateForwarderWork(ForestMachine machine, double dt, Dictionary<int, List<SupplyEdge>> supply)
        {
            var source = machine.Source;
            machine.DestinationGrade = DestinationGrade(machine.Destination);
            if (machine.State is ForestMachineState.Loading or ForestMachineState.Unloading)
            {
                int transferTile = machine.State == ForestMachineState.Loading ? source.Tile : machine.Destination;
                if (machine.State == ForestMachineState.Unloading && MillAt(transferTile) is { AcceptsWood: false } ||
                    !terrain.IsNetworkDock(machine.Tile, DestinationFootprint(transferTile))) {
                    Status = "A forwarder rakodóhelye nem elérhető; a faanyag a gépnél marad."; yield break;
                }
                float space = machine.State == ForestMachineState.Unloading ? IncomingSpace(null, StackAt(machine.Destination)) : float.PositiveInfinity;
                if (space <= 0 && machine.Cargo + machine.LogTransferVolume > .0001f) {
                    // A partial drop filled the stack. Leave by the approach and retry from there.
                    if (machine.Path.Length > 1 && CanMachineTraverse(machine, machine.Tile, machine.Path[^2]) &&
                        (Trucks.Exists(t => t.OnHaul && t.Source?.Tile == transferTile) ||
                         Machines.Exists(m => m != machine && m.Source?.Tile == transferTile))) {
                        StowGrapple(machine);
                        int rear = machine.Path[^2];
                        int[] retreat = machine.Path.Length >= 3 && CanMachineTraverse(machine, rear, machine.Path[^3])
                            ? [machine.Tile, rear, machine.Path[^3]] : [machine.Tile, rear];
                        Drive(machine, retreat, ForestMachineState.Parked);
                    }
                    Status = "A forwarder a megtelt rakodó ürítésére vár.";
                    yield break;
                }
                // Creep along to the next bay as the stack grows or empties.
                if (machine.LogCycleDuration <= 0 && machine.WorkTime == 0 && machine.Kinematics is { } rig &&
                    ForwarderLanding(machine, machine.State, rig.Units[0].Yaw) is { } dock &&
                    !rig.BesideLanding(dock.Axle, dock.Yaw) &&
                    !machine.SteeringDriver.Park(dock.Axle, dock.Yaw, SettleSpeed * dt * (1 - rig.DriveSlip), SettleTurn * dt, dt)) {
                    Fuel(machine, machine.Rule("machine.fuel", dt));
                    yield break;
                }
                bool done = ForwarderLoading.Step(machine, dt, (amount, value) => { Receive(machine.Destination, amount, value, machine.GrappleGrades, machine.GrapplePiece); BookCarry(machine, amount); }, space);
                Fuel(machine, machine.Rule("machine.fuel", dt));
                if (!done) yield break;
            }
            var fedResult = new WorkResult<bool>();
            foreach (int unit in BeingFedWork(source, fedResult, supply, machine.Cargo > .0001f || source.Available(machine.DestinationGrade) > 0)) yield return unit;
            // No more wood can arrive until collection frees space. Accept the partial batch now.
            machine.SourceFed = fedResult.Value && source.FreeSpace > 0;
            var operation = machine.Workflow(MachineWorkflowStage.AfterWorkSearch, dt);
            if (operation == MachineWorkflowOperation.ReturnHome && machine.WaitWhenEmpty && !machine.HomeRequested)
                operation = MachineWorkflowOperation.Wait;
            if (operation is MachineWorkflowOperation.Deliver or MachineWorkflowOperation.GoToWork)
            {
                bool delivering = operation == MachineWorkflowOperation.Deliver;
                if (!delivering && source.FreeSpace > .0001f && Machines.Exists(DeliversTo(source)) &&
                    TilesApart(machine.Tile, source.Tile) <= PileClearance) {
                    machine.State = ForestMachineState.Parked;
                    yield break;
                }
                if (delivering && machine.State == ForestMachineState.Parked &&
                    (IncomingSpace(null, StackAt(machine.Destination)) <= 0 ||
                     Machines.Exists(m => m != machine && m.State == ForestMachineState.Loading && m.Source?.Tile == machine.Destination))) yield break;
                int destination = delivering ? machine.Destination : source.Tile;
                var goal = delivering ? ForestMachineState.Unloading : ForestMachineState.Loading;
                var result = new WorkResult<int[]>();
                foreach (int unit in ForwarderPathWork(machine, machine.Tile, destination, result)) yield return unit;
                if (result.Value != null) {
                    Drive(machine, result.Value, goal);
                    if (delivering && machine.Cargo > 0)
                        foreach (int unit in DescribeLoadedRoute(machine, result.Value)) yield return unit;
                }
                else { machine.State = ForestMachineState.Parked; machine.PathBlocked = true; }
                yield break;
            }
            if (operation == MachineWorkflowOperation.ReturnHome) { foreach (int unit in GoHomeWork(machine)) yield return unit; }
            else if (operation != MachineWorkflowOperation.Continue) machine.State = ForestMachineState.Parked;
        }
    }
}
