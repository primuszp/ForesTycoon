using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenTK.Mathematics;

namespace ForesTycoon
{
    /// <summary>
    /// Owns deterministic world state, commands, transport, economy and persistence.
    /// Hosts attach presentation through optional lifecycle hooks.
    /// </summary>
    partial class SimulationWorld : IDisposable
    {
        /// <summary>The ground model, independent of its presentation.</summary>
        private ref TerrainMap map => ref state.Map;
        private ref WildlifeSystem wildlife => ref state.Wildlife;
        private ref ForestTransport transport => ref state.Transport;
        internal ForestryLogistics Logistics => transport?.Logistics;
        private ref WorldCommandQueue commands => ref state.Commands;
        private ref WorldSystemCollection systems => ref state.Systems;
        private ref List<WorldCommandRecord> commandJournal => ref state.Journal;
        private VehicleSystem vehicles => transport.Vehicles;
        private ref WorldEffectSystem effects => ref state.Effects;
        private ref DisasterSystem disasters => ref state.Disasters;
        /// <summary>Storm windthrow, forest fire, insect outbreaks and the fire trucks.</summary>
        internal DisasterSystem Disasters => disasters;
        private ref Ecosystem ecosystem => ref state.Ecosystem;
        // Immutable species snapshot used by this world's update and presentation.
        private ref object worldSpecies => ref state.Species;
        private ref ForesTycoon.Rules.SpeciesDefinition[] worldSpeciesDefinitions => ref state.SpeciesDefinitions;
        internal T WithSpecies<T>(Func<T> action) => ForestSpeciesBook.WithContext(worldSpecies, action);
        private ForestSystem forest => ecosystem.Forest;
        private TimberCargoSystem timberCargo => transport.Cargo;
        private ref ulong worldTick => ref state.Tick;
        internal EnvironmentSystem Environment => ecosystem.Environment;
        internal SoilLandscape Soils => ecosystem.Soils;
        private ref ForestryActionResult lastForestryAction => ref state.LastForestryAction;
        /// <summary>Money spent on building and repairing, thousand forints.</summary>
        internal double Expenses { get => Logistics?.Acting.Expenses ?? 0; private set => Logistics.Acting.Expenses = value; }
        private ref double roadWeatherSeconds => ref state.RoadWeatherSeconds;
        /// <summary>Audio events and positions published together at the last completed tick boundary.</summary>
        internal IReadOnlyList<ActorSoundSample> MachineSoundSnapshot { get => state.MachineSounds; private set => state.MachineSounds = value; }
        // One second of vehicle motion per real second at 1×.
        internal const double VehicleTimeScale = 1 / ForestCalendar.OperationalPace;
        private ref ForestryAreaSummary lastForestryArea => ref state.LastForestryArea;
        internal TerrainMap Map => map;
        internal bool HasPresentation => SceneResources?.Attached == true;
        private bool disposed;
        private ref bool faulted => ref state.Faulted;
        internal bool IsFaulted => faulted;

        protected void EnsureAvailable(bool allowFaulted = false)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted && !allowFaulted)
                throw new InvalidOperationException("The world update failed; load a validated save or regenerate before continuing.");
        }

        internal SimulationWorld(TerrainSettings settings, double forestYearSeconds = EcologyTime.DefaultGameSecondsPerYear,
            SoilLandscapeDefinition soils = null, ClimateDefinition climate = null,
            EcologyResponseProgram responseRules = null, WorldScenario scene = null)
            : this(CreateMap(settings, forestYearSeconds), forestYearSeconds, soils ?? SoilLandscapeDefinition.Default,
                climate ?? ClimateDefinition.Default, initialResponses: responseRules, scene: scene) { }

        private static TerrainMap CreateMap(TerrainSettings settings, double forestYearSeconds)
        {
            if (!EcologyTime.IsValidForestYearSeconds(forestYearSeconds))
                throw new ArgumentOutOfRangeException(nameof(forestYearSeconds));
            return new TerrainMap(settings ?? throw new ArgumentNullException(nameof(settings)));
        }

        // Direct model injection also supports flat and otherwise controlled simulation fixtures.
        internal SimulationWorld(TerrainMap map, double forestYearSeconds = EcologyTime.DefaultGameSecondsPerYear)
            : this(map, forestYearSeconds, SoilLandscapeDefinition.Default, ClimateDefinition.Default) { }

        internal SimulationWorld(TerrainMap map, double forestYearSeconds, SoilLandscapeDefinition soilModel,
            ClimateDefinition climate, Ecosystem preparedEcosystem = null, bool deferRules = false,
            EcologyResponseProgram initialResponses = null, WorldScenario scene = null)
        {
            ruleValues = new(this);
            this.map = map ?? throw new ArgumentNullException(nameof(map));
            // The initial forest is grown here, so it already reads the scene's zones and biomes.
            ruleProjectWorld = scene;
            worldSpeciesDefinitions = scene?.Species?.ToArray();
            worldSpecies = ForestSpeciesBook.Compose(SpeciesEdits(scene));
            BindWorldQueries();
            try
            {
                ecosystem = preparedEcosystem ?? ForestSpeciesBook.WithContext(worldSpecies,
                    () => new Ecosystem(map, forestYearSeconds, soilModel, climate, initialResponses ?? behaviorPolicy.Responses));
                transport = new ForestTransport(map, forest, systems);
                effects = systems.Add(new WorldEffectSystem(map, Logistics));
                disasters = systems.Add(new DisasterSystem(this));
                BindRoadRules();
                ApplyTuning(Tuning);
                if (!deferRules) WithSpecies(() => { InitializeRuleProject(); return 0; });
            }
            catch { Dispose(); throw; }
        }

        private void BindWorldQueries()
        {
            map.LandscapeClass = id => Landscape(ruleProjectWorld ?? BuiltinZones, map, id);
            SceneResources?.BindQueries();
        }

        public int HoveredTileId => map.HoveredTile?.Id ?? -1;
        public int SelectedNodeId => map.SelectedNodeId;
        public int RoadCount => map.RoadCount;
        public int VehicleCount => vehicles.Count;
        internal System.Collections.Generic.IReadOnlyList<Vehicle> Vehicles => vehicles.Vehicles;
        public ForestStatistics ForestStatistics => forest.Statistics;
        internal ForestSystem Forest => forest;
        internal WildlifeSystem Wildlife => wildlife;
        internal int ForestTreeCount => forest.IndividualTreeCount;
        internal float LastAnnualForestGrowth => forest.LastAnnualGrowthCubicMetres;
        public double DeliveredTimber => Logistics.Acting is { Number: > 0 } rival ? rival.Delivered : timberCargo.Delivered;
        public ForestryActionResult LastForestryAction => lastForestryAction;
        public ForestryAreaSummary LastForestryArea => lastForestryArea;
        public bool TryGetForestStand(int tileId, out ForestStand stand) => forest.TryGetStand(tileId, out stand);
        internal bool TryGetPlantationStatus(int tileId, out PlantationStatus status) => forest.TryGetPlantationStatus(tileId, out status);
        /// <summary>Changes whenever the forest publishes a new state; the management view rebuilds on it.</summary>
        internal ulong ForestRevision => forest.Revision;
        internal ForestTileSurvey[] BuildManagementSurvey() => ForestManagementSurvey.Build(forest, Environment, Soils);
        internal (ForestSpecies Species, float Suitability)[] RecommendSpecies(int tileId) =>
            ForestManagementSurvey.Recommend(forest, tileId);
        internal bool TryGetTileCenter(int tileId, out Vector3 centre) => map.TryGetTileCenter(tileId, out centre);
        /// <summary>
        /// Review-capture helper: finds the densest 5×5 block of forest, clears its western half
        /// and half-loads the eastern half, so stumps and regrowth can be inspected. Bypasses
        /// the command log, so it must never run in a game that will be saved.
        /// </summary>
        internal bool DiagnosticFellForestBlock(out Vector3 centre)
        {
            int rows = map.Settings.TileRows, columns = map.Settings.TileColumns;
            int bestU = -1, bestV = -1, bestScore = 0;
            for (int u = 3; u < columns - 3; u++)
                for (int v = 3; v < rows - 3; v++)
                {
                    int score = 0;
                    for (int du = -2; du <= 2; du++)
                        for (int dv = -2; dv <= 2; dv++)
                            if (forest.TryGetStand((u + du) * rows + v + dv, out ForestStand stand) && stand.Maturity > 0.5f) score++;
                    if (score > bestScore) { bestScore = score; bestU = u; bestV = v; }
                }
            centre = default;
            if (bestScore == 0) return false;
            for (int du = -2; du <= 2; du++)
                for (int dv = -2; dv <= 2; dv++)
                {
                    int id = (bestU + du) * rows + bestV + dv;
                    if (du < 0) forest.Harvest(id, out _);
                    else if (du == 0 && forest.TryGetStand(id, out ForestStand stand))
                        forest.ExtractTimber(id, ForestSystem.TimberCubicMetres(stand) * 0.55f);
                }
            return map.TryGetTileCenter(bestU * rows + bestV, out centre);
        }
        internal WorldEffectSystem PresentedEffects => effects;
        public int ActiveMarkerCount => effects.Count;
        public long DroppedMarkers => effects.DroppedEffects;
        public int TotalChunkCount => map.Chunks.Chunks.Count;
        public int TileWidth => map.Settings.TileWidth;
        public int TileHeight => map.Settings.TileHeight;
        public int MapTileColumns => map.Settings.TileColumns;
        public ForestPattern InitialForestPattern => map.Settings.ForestPattern;
        public ulong SimulationTick => worldTick;
        internal ulong LastLoadReplayedTicks { get => state.ReplayedTicks; private set => state.ReplayedTicks = value; }
        public int ExecutePendingCommands()
        {
            SimulationWork.RequireSynchronousContext();
            EnsureAvailable(); VerifyPresentationAccess();
            if (UpdatePending || RulesBlockCommands) return 0;
            if (generationWork != null) throw new InvalidOperationException("Use ContinueCommands while generating a world.");
            CompleteForestDay();   // synchronous callers do not wait for the forest: finish its day, then apply
            while (RuleExportPending) ContinueCommands(256);
            int completed = 0, count = commands.Count;
            do { completed += ContinueCommands(256); } while (commands.WorkPending && completed < count);
            while (SupervisedReady && commands.Count == 0 && !RulesBlockCommands && !ForestDayPending && !UpdatePending) ContinueCommands(256);
            return completed;
        }
        public void QueueElevationEdit(int nodeId, int delta, int radius, int strength) =>
            Enqueue(new EditElevationCommand(nodeId, delta, radius, strength));
        public void QueueRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface = RoadPaving.Asphalt, bool measureTraffic = false) =>
            Enqueue(new RoadPathCommand(startTileId, endTileId, remove, surface) { MeasureTraffic = measureTraffic });
        public void QueueRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface, RoadBend bend) =>
            Enqueue(new RoadPathCommand(startTileId, endTileId, remove, surface, bend));
        public void QueueRoadRepair(int startTileId, int endTileId) => Enqueue(new RoadRepairCommand(startTileId, endTileId));
        public void QueueSkidTrailPath(int startTileId, int endTileId, bool remove) =>
            Enqueue(new SkidTrailPathCommand(startTileId, endTileId, remove));
        public void QueueDigCanal(int startTileId, int endTileId) => Enqueue(new DigCanalCommand(startTileId, endTileId));
        internal bool IsSkidTrail(int tileId) => map.IsSkidTrail(tileId);
        internal float GetSkidTrailWear(int tileId) => map.GetSkidTrailWear(tileId);
        /// <summary>Why the last skid trail stroke built nothing, or null.</summary>
        internal string TrailRefusal { get => Logistics.Acting.TrailRefusal; private set => Logistics.Acting.TrailRefusal = value; }
        internal int SkidTrailCount => map.SkidTrailCount;
        internal RoadPaving GetRoadPaving(int tileId) => map.GetRoadPaving(tileId);
        internal float GetRoadCondition(int tileId) => map.GetRoadCondition(tileId);
        internal bool IsRoadTile(int tileId) => map.IsRoadTile(tileId);
        /// <summary>Cost of repairing the worn tiles along a → b, thousand forints.</summary>
        internal double RoadRepairCost(int startTileId, int endTileId)
        {
            double cost = 0;
            foreach (var (tile, damage) in map.PlanRoadRepair(startTileId, endTileId, Tuning[Tune.MinimumServiceCondition]))
                cost += RoadTileRepairCost(tile, damage);
            return cost;
        }
        private double RoadTileRepairCost(int tile, float damage)
        {
            var surface = map.GetRoadPaving(tile);
            return behaviorPolicy.Gameplay.Evaluate("road.repairCost", RoadCosts.Build(surface, Tuning),
                damage, Tuning[Tune.RoadRepairShare], (int)surface.Surface());
        }
        public void QueuePlaceIndustry(int tile, ForestIndustry kind, int front = 0) => Enqueue(new PlaceSawmillCommand(tile, kind, front));
        internal void QueueIndustrySupply(int tile, IndustrySupply cargo) => Enqueue(new SupplyIndustryCommand(tile, cargo));
        public void QueueTendPlantation(int from, int to) => Enqueue(new TendPlantationCommand(from, to));
        public void QueuePlaceSawmill(int tileId) => Enqueue(new PlaceSawmillCommand(tileId));
        internal void QueueRepeatHaul(int truck, bool repeat, bool machine = false) => Enqueue(new RepeatHaulCommand(truck, repeat, machine));
        internal void QueueLandingCapacity(int tile, int capacity) => Enqueue(new LandingCapacityCommand(tile, capacity));
        private void ExecuteRepeatHaul(int id, bool repeat, bool machine)
        {
            if (machine) {
                var m = Logistics.Machines.Find(m => m.Id == id);
                if (m != null && !m.HomeRequested) m.WaitWhenEmpty = repeat;
                return;
            }
            var truck = Logistics.Trucks.Find(t => t.Id == id);
            if (truck == null || repeat && (truck.HomeRequested || truck.Phase == TruckPhase.ToHome)) return;
            truck.RepeatHaul = repeat;
        }
        private void ExecuteLandingCapacity(int tile, int capacity)
        {
            if (Logistics.StackAt(tile) is not { } stack || capacity < 0) return;
            if (capacity > 0 && capacity < stack.Volume) { Logistics.Status = "Előbb szállítsd el a kereten felüli készletet."; return; }
            stack.Capacity = capacity;
        }
        internal const string NoSiding = "Kitérőhöz az út mellett négy csempe hosszan, két csempe mélyen szabad, járható hely kell.";
        public void QueueLandingSiding(int tile) => Enqueue(new BuildLandingSidingCommand(tile));
        /// <summary>The price of a siding at a roadside tile, thousand forints; null where none fits.</summary>
        internal double? SidingPrice(int tile) => Logistics.FindSiding(tile) is { } plan ? RoadNetworkPlan.StrokeCost(this, plan.Tiles.Length, plan.Paving) : null;
        public void QueueGameFixture(int tile, ForesTycoon.Rules.GameFixture kind, int front) => Enqueue(new PlaceGameFixtureCommand(tile, kind, front));
        internal void QueueLandingLoader(int tile) => Enqueue(new BuildLandingLoaderCommand(tile));
        private void ExecuteLandingLoader(int tile)
        {
            if (Logistics.StackAt(tile) is not { Loader: false } stack) return;
            double price = Logistics.LoaderPrice;
            if (!Logistics.IsRoadLanding(tile)) { Logistics.Status = "Rakodógép út menti rakodóra építhető."; return; }
            if (!CanAfford(price)) { Logistics.Status = Economy.NoFunds; return; }
            stack.Loader = true;
            Expenses += price;
            Logistics.InvalidateOrderPreviews();
            Logistics.Status = $"Rakodógép üzembe helyezve a #{stack.Id} rakodón · {price:N0} eFt. Daru nélküli szerelvény is rakodhat.";
        }
        internal void QueuePurchase(int depot, FleetVehicleType type) => Enqueue(new BuyFleetVehicleCommand(depot, type));
        internal void QueueFleetService(int id, bool truck) => Enqueue(new ScheduleFleetServiceCommand(id, truck));

        private void ExecuteBuyFleetVehicle(int tile, FleetVehicleType type)
        {
            var depot = Logistics.Depots.Find(d => d.TileId == tile);
            if (depot == null || !Enum.IsDefined(type) || type == FleetVehicleType.Train) { Logistics.Status = "Érvénytelen telephely vagy géptípus."; return; }
            var hall = depot.Site;
            var yard = Logistics.FreeYard(hall);
            if (yard == null) {
                Logistics.Status = Logistics.FullSite(hall);
                return;
            }
            double price = Logistics.PurchasePrice(type);
            if (!CanAfford(price)) {
                Logistics.Status = Economy.NoFunds;
                return;
            }
            if (type == FleetVehicleType.FireTruck) disasters.AddTruck(hall);
            else Logistics.AddFleetVehicle(yard, type);
            Expenses += price;
            Logistics.Status = $"Gép átvéve a #{hall.TileId} telephelyen · {price:N0} eFt.";
        }

        private void ExecuteFleetService(int id, bool truck)
        {
            var unit = truck ? Logistics.Trucks.Find(t => t.Id == id) : null;
            var machine = truck ? null : Logistics.Machines.Find(m => m.Id == id);
            var home = unit?.Home ?? machine?.Home;
            var upkeep = unit?.Upkeep ?? machine?.Upkeep;
            if (home == null || upkeep == null || upkeep.ServiceBooked) return;
            if (Logistics.ServiceBooked(home)) {
                Logistics.Status = "A telephely műhelyhelye már foglalt."; return;
            }
            if (unit?.Phase == TruckPhase.Parked || machine is { Working: false } && machine.Tile == home.TileId) {
                if (upkeep.Wear <= 0 && !upkeep.Broken) { Logistics.Status = "A gép szervizelt állapotban van."; return; }
            } else if (unit != null) Logistics.SendHome(unit);
            else Logistics.SendHome(machine);
            upkeep.ServiceBooked = true;
            Logistics.InvalidateOrderPreviews();
            Logistics.Status = $"#{id} megelőző szervize előjegyezve.";
        }

        public void QueuePlantInvestment(int tile, ForestIndustry type, int front = 0) => Enqueue(new BuildIndustrialPlantCommand(tile, type, front));
        internal void QueuePlantRenovation(int tile) => Enqueue(new RenovateIndustrialPlantCommand(tile));
        private void ExecutePlantRenovation(int tile)
        {
            if (Logistics.MillAt(tile) is not { Works: { } works } || !works.Operational || works.Condition >= 1) return;
            double cost = Logistics.Gameplay.Evaluate("industry.renovationCost") * (1 - works.Condition);
            if (!CanAfford(cost)) { Logistics.Status = Economy.NoFunds; return; }
            Expenses += cost;
            works.WorkRemaining = Logistics.Gameplay.Evaluate("industry.buildSeconds") * (1 - works.Condition);
            if (works.WorkRemaining == 0) works.Condition = 1;
        }
        public void QueuePlaceDepot(int tileId, int front = 0) => Enqueue(new PlaceDepotCommand(tileId, front));
        public void QueuePlaceParking(int tileId, int front = 0) => Enqueue(new PlaceParkingCommand(tileId, front));
        /// <summary>The tile a plant put down at <paramref name="tile"/> takes, so that its receiving lane fits.</summary>
        public int PlantSite(int tile, int side) => Logistics.PlantSite(tile, side);
        /// <summary>The side a plant put down at a tile looks to with a receiving lane, 1 to 4; 0 where it gets none.</summary>
        internal int PlantLane(int tile, int side, int front) =>
            map.TryGetBuildingFootprint(PlantSite(tile, side), side, out var plot, out _) ? Logistics.FindLane(plot, front)?.Side + 1 ?? 0 : 0;
        public int NextPlantFront(int tile, int side, int front) =>
            map.TryGetBuildingFootprint(PlantSite(tile, side), side, out var plot, out _) ? Logistics.NextPlantFront(plot, front) : front;
        public int NextFront(int tile, int side, int front) => map.TryGetBuildingFootprint(tile, side, out var area, out _) ? map.NextFront(area, front) : front;
        /// <summary>The first hall is free and brings the starting fleet.</summary>
        internal double DepotPrice => !Logistics.Depots.Exists(d => d.Estate == Logistics.Acting.Number) ? 0 : Tuning[Tune.DepotPrice];
        internal void QueueSendVehicle(int vehicleId, int tileId, int destination, bool truck) =>
            Enqueue(new SendVehicleCommand(vehicleId, tileId, destination, truck));
        public void QueueStackSite(int tileId, bool remove) => Enqueue(new StackSiteCommand(tileId, remove));
        private void ExecuteStackSite(int tileId, bool remove)
        {
            if (remove) Logistics.RemoveStack(tileId); else Logistics.PlaceStack(tileId);
        }
        /// <summary>Money earned at the mills, thousand forints.</summary>
        internal double Income => Logistics?.Income ?? 0;
        /// <summary>Everything spent: building, repairs, fuel, thousand forints.</summary>
        internal double Spending => Expenses + (Logistics?.RunningCosts ?? 0);
        /// <summary>The money at hand, below zero on credit: what a career began with, and everything earned and spent since.</summary>
        internal double Balance => (Career?.Funds ?? 0) + behaviorPolicy.Gameplay.Evaluate("economy.balance", Income, Expenses, Logistics?.RunningCosts ?? 0);
        internal void QueueSendHome(int vehicleId, bool truck) => Enqueue(new SendHomeCommand(vehicleId, truck));
        private void ExecuteSendHome(int vehicleId, bool truck)
        {
            if (truck) { var t = Logistics.Trucks.Find(x => x.Id == vehicleId); if (t != null) Logistics.SendHome(t); }
            else { var m = Logistics.Machines.Find(x => x.Id == vehicleId); if (m != null) Logistics.SendHome(m); }
        }
        internal void QueueWeather(WeatherPreset preset,int intensity,int duration) => Enqueue(new SetWeatherCommand(preset,intensity,duration));
        /// <summary>Sends a fire truck to the fire at <paramref name="target"/>, or the nearest fire with -1.</summary>
        internal void QueueDispatchFireTruck(int truck, int target = -1) => Enqueue(new DispatchFireTruckCommand(truck, target));
        internal void QueueDisturbance(DisturbanceTrigger kind, int tile) => Enqueue(new TriggerDisturbanceCommand(kind, tile));
        private void ExecuteDisturbance(DisturbanceTrigger kind, int tile)
        {
            switch (kind) {
                case DisturbanceTrigger.Fire: Disasters.Ignite(tile, 1f); break;
                case DisturbanceTrigger.SnowLoad: Disasters.ForceSnowLoad(Tuning[Tune.SnowbreakTestLoad]); break;
                case DisturbanceTrigger.ClearEffects: Disasters.ClearEffects(); break;
            }
        }
        public void QueuePlantForest(int tileId, ForestSpecies species) =>
            Enqueue(new PlantForestCommand(tileId, species));
        public void QueueHarvestForest(int tileId) => Enqueue(new HarvestForestCommand(tileId));
        public void QueuePlantForestArea(int startTileId, int endTileId, ForestSpecies species) =>
            Enqueue(new PlantForestAreaCommand(startTileId, endTileId, species));
        public void QueueThinForestArea(int start, int end, int percent) => Enqueue(new ThinForestAreaCommand(start, end, percent));
        public void QueueHarvestForestArea(int startTileId, int endTileId) =>
            Enqueue(new HarvestForestAreaCommand(startTileId, endTileId));

        private void Enqueue(IWorldCommand command)
        {
            EnsureAvailable();
            if (Logistics?.Acting is { Number: > 0 } rival) command = new EstateOrder(command, rival.Number);
            if (GenerationPending) generationInputs.Add(command);
            commandJournal.Add(command.ToRecord(worldTick + (UpdatePending ? 1UL : 0UL)));
            commands.Enqueue(command);
        }

        /// <summary>Whether a spend of <paramref name="cost"/> stays within the credit the build commands allow.</summary>
        internal bool CanAfford(double cost) =>
            behaviorPolicy.Gameplay.Evaluate("economy.invest", Balance - cost, Tuning[Tune.CreditLimit]) >= .5;

        /// <summary>The credit line gates new spending; the refusal is part of the deterministic command result.
        /// Pass the cost when it is known before spending, so a large order cannot run past the limit.</summary>
        private bool Fundable(double cost = 0)
        {
            if (CanAfford(cost)) return true;
            if (Logistics != null) Logistics.Status = Economy.NoFunds;
            return false;
        }

        /// <summary>One calendar day (360 per forest year): the rules step once a day, as in Transport Tycoon.</summary>
        internal double DaySeconds => ecosystem.ForestYearSeconds / 360;
        internal int RuleSteps { get; private set; }

        /// <summary>Apply daily weathering and finish any rule step suspended by the work budget.</summary>
        private IEnumerable<int> WeatherRoadsWork(double seconds)
        {
            roadWeatherSeconds += seconds;
            if (!ruleEngine.StepPending && roadWeatherSeconds >= DaySeconds - 1e-9) {
                RuleSteps++;
                float years = (float)(roadWeatherSeconds / ecosystem.ForestYearSeconds);
                Environment.RefreshLocalClimate();
                ruleEngine.Begin(this, years, forest.ForestYear);
                roadWeatherSeconds = 0;
            }
            if (ruleEngine.StepPending) {
                foreach (int unit in ruleEngine.ContinueWork(this)) yield return unit;
                // Completing the forest edits can start event rules, which clear the engine's flag.
                bool networkChanged = ruleEngine.NetworkChanged;
                foreach (int unit in forest.CompleteRuleEditsWork(forest.ForestYear)) yield return unit;
                if (networkChanged || ruleEngine.NetworkChanged) {
                    foreach (int unit in vehicles.RemoveInvalidRoutesWork(map.IsNetworkTile)) yield return unit;
                }
            }
        }

        private void ExecuteSpawnVehicle()
        {
            Logistics.Status = "A rönkszállítót a Járművek ablakból küldd: forrás sarang, majd cél.";
        }

        /// <summary>
        /// One effect per area gesture. Spawning per tile would bury the effect system under a
        /// single drag and tell the player nothing a marker at the corners does not.
        /// </summary>
        private void SpawnAreaEffect(int startTileId, int endTileId, WorldEffectKind kind)
        {
            if (map.TryGetTileCenter(startTileId, out Vector3 start))
                effects.Spawn(kind, start);
            if (endTileId != startTileId && map.TryGetTileCenter(endTileId, out Vector3 end))
                effects.Spawn(kind, end);
        }

        public void GetWorldBounds(out Vector3 min, out Vector3 max) => map.GetWorldBounds(out min, out max);
        internal int TilesPerSide => map.TilesPerSide;
        public bool TryRaycastTerrain(Vector3 rayNear, Vector3 rayFar, out Vector3 hit) =>
            map.TryRaycast(rayNear, rayFar, out hit);
        public void ClearHover() => map.ClearHover();
        public void ClearTileHover() => map.ClearTileHover();
        public void Regenerate(TerrainSettings settings) => Regenerate(settings, SoilLandscapeDefinition.Default);
        /// <summary>A new world from a seed and a soil model, for example a world-editor scenario with painted soil.</summary>
        internal void Regenerate(TerrainSettings settings, SoilLandscapeDefinition soils, ForesTycoon.Rules.EcologyResponseProgram responseRules = null, WorldScenario scene = null)
        {
            SimulationWork.RequireSynchronousContext();
            EnsureAvailable(allowFaulted: true);
            VerifyPresentationAccess();
            using var candidate = CreateCandidate(CreateMap(settings, EcologyTime.DefaultGameSecondsPerYear), EcologyTime.DefaultGameSecondsPerYear,
                soils ?? SoilLandscapeDefinition.Default, ClimateDefinition.Default, initialResponses: responseRules, scene: scene);
            candidate.ApplyTuning(Tuning);
            if (HasPresentation) candidate.SceneResources.Attach();
            Adopt(candidate);
            LastRuleSample = "Még nem történt közúti áthaladás.";
        }

        public void Save(Stream destination, double tickRate = 30.0) =>
            WorldSaveSerializer.Write(destination, CaptureSaveData(tickRate));

        internal WorldSaveData CaptureSaveData(double tickRate = 30.0)
        {
            EnsureAvailable();
            if (BoundaryPending) throw new InvalidOperationException("Save must be requested at a completed tick (AtTickBoundary).");
            return new WorldSaveData
            {
                TickRate = tickRate,
                ForestYearSeconds = ecosystem.ForestYearSeconds,
                SoilModel = SoilModelData.From(Soils.Definition),
                Climate = Environment.Climate.Definition,
                Tick = worldTick,
                Terrain = TerrainSettingsData.From(map.Settings),
                Commands = new List<WorldCommandRecord>(commandJournal),
                Checkpoint = CaptureCheckpoint()
            };
        }

        public void Load(Stream source) => Load(source, importLegacyJournal: false);

        internal double Load(Stream source, bool importLegacyJournal)
        {
            EnsureAvailable(allowFaulted: true);
            VerifyPresentationAccess();
            var save = WorldSaveSerializer.Read(source, importLegacyJournal);
            using var candidate = RestoreCandidate(save, default);
            if (HasPresentation) candidate.SceneResources.Attach();
            AdoptRestored(candidate, preserveBoundaryActions: false);
            return save.TickRate;
        }

        private SimulationWorld RestoreCandidate(WorldSaveData save, System.Threading.CancellationToken cancellation)
        {
            save.ValidateReplay();
            cancellation.ThrowIfCancellationRequested();
            var candidate = CreateCandidate(CreateMap(save.Terrain.ToSettings(), save.ForestYearSeconds),
                save.ForestYearSeconds, save.SoilModel.ToDefinition(), save.Climate);
            try {
                cancellation.ThrowIfCancellationRequested();
                if (save.Checkpoint == null) candidate.Replay(save, cancellation);
                else {
                    candidate.RestoreCheckpoint(save.Checkpoint, cancellation);
                    candidate.ReplayTail(save, cancellation);
                }
                foreach (var record in save.Commands) candidate.commandJournal.Add(record);
                candidate.LastLoadReplayedTicks = candidate.worldTick - (save.Checkpoint?.Tick ?? 0);
                return candidate;
            } catch { candidate.Dispose(); throw; }
        }

        private void AdoptRestored(SimulationWorld candidate, bool preserveBoundaryActions)
        {
            Adopt(candidate, preserveBoundaryActions);
            LastRuleSample = "Betöltött szabálymodell; várakozás a következő áthaladásra.";
        }

        /// <summary>
        /// Takes over the candidate's whole state in one step; the candidate leaves with the old one and disposes it.
        /// What stays with the world is its host: presentation, queued requests and event subscribers.
        /// </summary>
        private void Adopt(SimulationWorld candidate, bool preserveBoundaryActions = false)
        {
            CancelRuleExport();
            DropRunningWork();
            if (!preserveBoundaryActions) {
                DisposeGenerationWork();
                generationInputs.Clear();
                GenerationStage = "";
                GenerationError = null;
                tickBoundaryActions.Clear();
                CancelQueuedGenerationRequests();
                activeGenerationRequest?.Complete(null);
            }
            (state, candidate.state) = (candidate.state, state);
            SceneResources?.ExchangeResources(candidate.SceneResources);
            disasters.Owner = this; candidate.disasters.Owner = candidate;
            ruleValues.World = this; candidate.ruleValues.World = candidate;
            foreach (var estate in Logistics?.Estates ?? []) estate.Forester?.Serve(this);
            BindWorldQueries();
            BindBehaviors();
            ClearRuleViews();
            BindRoadRules();
            ApplyTuning(Tuning, preserveTruck: true);
            foreach (var vehicle in vehicles.Vehicles) { vehicle.RoadState = vehicles.RoadState; vehicle.Passage = vehicles.Passage; }
            LastUpdateProfile = default;
        }

        private void Replay(WorldSaveData save, System.Threading.CancellationToken cancellation)
        {
            int commandIndex = 0;
            double fixedDelta = 1.0 / save.TickRate;
            for (ulong tick = 0; ; tick++)
            {
                cancellation.ThrowIfCancellationRequested();
                while (commandIndex < save.Commands.Count && save.Commands[commandIndex].Tick == tick)
                    commands.Enqueue(WorldCommandFactory.Create(save.Commands[commandIndex++]));
                ExecutePendingCommands();
                if (tick == save.Tick) break;
                Update(fixedDelta);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            SimulationWork.Complete(DisposeWork());
        }

        private IEnumerable<int> DisposeWork()
        {
            if (disposed) yield break;
            VerifyPresentationAccess();
            CancelRuleExport();
            DropRunningWork(); tickBoundaryActions.Clear();
            DisposeGenerationWork(); commands.Clear();
            CancelQueuedGenerationRequests();
            activeGenerationRequest?.Complete(null);
            if (ecosystem?.Forest != null) foreach (int unit in forest.FinishBackgroundWork()) yield return unit;
            if (ecosystem != null) foreach (int unit in Environment.FinishQueryWork()) yield return unit;
            if (ruleEngine != null) foreach (int unit in ruleEngine.FinishQueryWork()) yield return unit;
            if (SceneResources != null)
                foreach (int unit in SceneResources.DisposeWork()) yield return unit;
            ClearRuleViews(); yield return 1;
            disposed = true;
        }
    }
}
