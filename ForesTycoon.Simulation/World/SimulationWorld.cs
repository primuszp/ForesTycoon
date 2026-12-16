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
    partial class SimulationWorld : IDisposable, IWorldCommandTarget
    {
        /// <summary>The ground model, independent of its presentation.</summary>
        private TerrainMap map;
        private WildlifeSystem wildlife = new WildlifeSystem();
        private ForestTransport transport;
        internal ForestryLogistics Logistics => transport?.Logistics;
        private WorldCommandQueue commands = new WorldCommandQueue();
        private WorldSystemCollection systems = new WorldSystemCollection();
        private List<WorldCommandRecord> commandJournal = new List<WorldCommandRecord>();
        private VehicleSystem vehicles => transport.Vehicles;
        private WorldEffectSystem effects;
        private DisasterSystem disasters;
        /// <summary>Storm windthrow, forest fire, insect outbreaks and the fire trucks.</summary>
        internal DisasterSystem Disasters => disasters;
        private Ecosystem ecosystem;
        // Immutable species snapshot used by this world's update and presentation.
        private object worldSpecies;
        private ForesTycoon.Rules.SpeciesDefinition[] worldSpeciesDefinitions;
        internal T WithSpecies<T>(Func<T> action) => ForestSpeciesBook.WithContext(worldSpecies, action);
        private ForestSystem forest => ecosystem.Forest;
        private TimberCargoSystem timberCargo => transport.Cargo;
        private ulong worldTick;
        internal EnvironmentSystem Environment => ecosystem.Environment;
        internal SoilLandscape Soils => ecosystem.Soils;
        private ForestryActionResult lastForestryAction;
        /// <summary>Money spent on building and repairing, thousand forints.</summary>
        internal double Expenses { get; private set; }
        private double roadWeatherSeconds;
        /// <summary>Audio events and positions published together at the last completed tick boundary.</summary>
        internal System.Collections.Generic.IReadOnlyList<ActorSoundSample> MachineSoundSnapshot { get; private set; } = System.Array.Empty<ActorSoundSample>();
        /// <summary>
        /// Vehicle time per calendar time. As in Transport Tycoon, vehicles move at a natural pace whatever the calendar
        /// does: at the viewport's slow 1× (a quarter simulated second per real second, a year an hour) they still drive in
        /// real time, while the year runs slowly enough to plan.
        /// </summary>
        internal const double VehicleTimeScale = 4;
        private ForestryAreaSummary lastForestryArea;
        internal TerrainMap Map => map;
        internal bool HasPresentation => SceneResources?.Attached == true;
        private bool disposed, faulted;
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
                effects = systems.Add(new WorldEffectSystem());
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

        public Tile HoveredTile => map.HoveredTile;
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
        public float TimberStockpile => Logistics.Remaining;
        public double DeliveredTimber => timberCargo.Delivered;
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
        public int ActiveMarkerCount => effects.Count;
        public long DroppedMarkers => effects.DroppedEffects;
        public int TotalChunkCount => map.Chunks.Chunks.Count;
        public int TileWidth => map.Settings.TileWidth;
        public int TileHeight => map.Settings.TileHeight;
        public int MapTileColumns => map.Settings.TileColumns;
        public ForestPattern InitialForestPattern => map.Settings.ForestPattern;
        public ulong SimulationTick => worldTick;
        internal ulong LastLoadReplayedTicks { get; private set; }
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
        public void QueueRoadPath(int startTileId, int endTileId, bool remove) =>
            Enqueue(new RoadPathCommand(startTileId, endTileId, remove));
        public void QueueRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface, bool measureTraffic = false) =>
            Enqueue(new RoadPathCommand(startTileId, endTileId, remove, surface) { MeasureTraffic = measureTraffic });
        public void QueueRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface, RoadBend bend) =>
            Enqueue(new RoadPathCommand(startTileId, endTileId, remove, surface, bend));
        public void QueueRoadRepair(int startTileId, int endTileId) => Enqueue(new RoadRepairCommand(startTileId, endTileId));
        public void QueueSkidTrailPath(int startTileId, int endTileId, bool remove) =>
            Enqueue(new SkidTrailPathCommand(startTileId, endTileId, remove));
        public void QueueDigCanal(int startTileId, int endTileId) => Enqueue(new DigCanalCommand(startTileId, endTileId));
        internal bool IsSkidTrail(int tileId) => map.IsSkidTrail(tileId);
        internal float GetSkidTrailWear(int tileId) => map.GetSkidTrailWear(tileId);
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
                damage, Tuning[Tune.RoadRepairShare], (int)surface);
        }
        public void QueuePlaceIndustry(int tile, ForestIndustry kind) => Enqueue(new PlaceSawmillCommand(tile, kind));
        internal void QueueIndustrySupply(int tile, IndustrySupply cargo) => Enqueue(new SupplyIndustryCommand(tile, cargo));
        public void QueueTendPlantation(int from, int to) => Enqueue(new TendPlantationCommand(from, to));
        void IWorldCommandTarget.ExecuteSupplyIndustry(int tile, IndustrySupply cargo) => ExecuteCommandSynchronously(new SupplyIndustryCommand(tile, cargo));
        void IWorldCommandTarget.ExecuteTendPlantation(int from, int to) => ExecuteCommandSynchronously(new TendPlantationCommand(from, to));
        void IWorldCommandTarget.ExecutePlaceSawmill(int tile, ForestIndustry kind) => ExecuteCommandSynchronously(new PlaceSawmillCommand(tile, kind));
        public void QueuePlaceSawmill(int tileId) => Enqueue(new PlaceSawmillCommand(tileId));
        internal void QueueRepeatHaul(int truck, bool repeat) => Enqueue(new RepeatHaulCommand(truck, repeat));
        internal void QueueLandingCapacity(int tile, int capacity) => Enqueue(new LandingCapacityCommand(tile, capacity));
        void IWorldCommandTarget.ExecuteRepeatHaul(int id, bool repeat)
        {
            var truck = Logistics.Trucks.Find(t => t.Id == id);
            if (truck == null || repeat && (truck.Source == null || truck.HomeRequested || truck.Phase == TruckPhase.ToHome)) return;
            truck.RepeatHaul = repeat;
        }
        void IWorldCommandTarget.ExecuteLandingCapacity(int tile, int capacity)
        {
            if (Logistics.StackAt(tile) is not { } stack || capacity < 0) return;
            if (capacity > 0 && capacity < stack.Volume) { Logistics.Status = "Előbb szállítsd el a kereten felüli készletet."; return; }
            stack.Capacity = capacity;
        }
        internal void QueuePurchase(int depot, FleetVehicleType type) => Enqueue(new BuyFleetVehicleCommand(depot, type));
        internal void QueueFleetService(int id, bool truck) => Enqueue(new ScheduleFleetServiceCommand(id, truck));

        void IWorldCommandTarget.ExecuteBuyFleetVehicle(int tile, FleetVehicleType type)
        {
            var depot = Logistics.Depots.Find(d => d.TileId == tile);
            if (depot == null || !Enum.IsDefined(type) || type == FleetVehicleType.Train) { Logistics.Status = "Érvénytelen telephely vagy géptípus."; return; }
            double price = Logistics.PurchasePrice(type);
            if (!CanPay(price)) {
                Logistics.Status = Economy.NoFunds;
                return;
            }
            if (type == FleetVehicleType.FireTruck) disasters.AddTruck(depot);
            else Logistics.AddFleetVehicle(depot, type);
            Expenses += price;
            Logistics.Status = $"Gép átvéve a #{tile} telephelyen · {price:N0} eFt.";
        }

        void IWorldCommandTarget.ExecuteFleetService(int id, bool truck)
        {
            var unit = truck ? Logistics.Trucks.Find(t => t.Id == id) : null;
            var machine = truck ? null : Logistics.Machines.Find(m => m.Id == id);
            var home = unit?.Home ?? machine?.Home;
            var upkeep = unit?.Upkeep ?? machine?.Upkeep;
            if (home == null || upkeep == null || upkeep.ServiceBooked) return;
            if (Logistics.Machines.Exists(m => m.Home == home && m.Upkeep.ServiceBooked) ||
                Logistics.Trucks.Exists(t => t.Home == home && t.Upkeep.ServiceBooked)) {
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

        public void QueuePlantInvestment(int tile, ForestIndustry type) => Enqueue(new BuildIndustrialPlantCommand(tile, type));
        internal void QueuePlantRenovation(int tile) => Enqueue(new RenovateIndustrialPlantCommand(tile));
        void IWorldCommandTarget.ExecutePlantInvestment(int tile, ForestIndustry type) =>
            ExecuteCommandSynchronously(new BuildIndustrialPlantCommand(tile, type));
        void IWorldCommandTarget.ExecutePlantRenovation(int tile)
        {
            if (Logistics.MillAt(tile) is not { Works: { } works } || !works.Operational || works.Condition >= 1) return;
            double cost = Logistics.Gameplay.Evaluate("industry.renovationCost") * (1 - works.Condition);
            if (!CanPay(cost)) { Logistics.Status = Economy.NoFunds; return; }
            Expenses += cost;
            works.WorkRemaining = Logistics.Gameplay.Evaluate("industry.buildSeconds") * (1 - works.Condition);
            if (works.WorkRemaining == 0) works.Condition = 1;
        }
        private bool CanPay(double cost) => behaviorPolicy.Gameplay.Evaluate("economy.invest", Balance - cost, Tuning[Tune.CreditLimit]) >= .5;
        public void QueuePlaceDepot(int tileId) => Enqueue(new PlaceDepotCommand(tileId));
        internal void QueueSendVehicle(int vehicleId, int tileId, int destination, bool truck) =>
            Enqueue(new SendVehicleCommand(vehicleId, tileId, destination, truck));
        public void QueueStackSite(int tileId, bool remove) => Enqueue(new StackSiteCommand(tileId, remove));
        void IWorldCommandTarget.ExecuteStackSite(int tileId, bool remove)
        {
            if (remove) Logistics.RemoveStack(tileId); else Logistics.PlaceStack(tileId);
        }
        /// <summary>Money earned at the mills, thousand forints.</summary>
        internal double Income => Logistics?.Income ?? 0;
        /// <summary>Everything spent: building, repairs, fuel, thousand forints.</summary>
        internal double Spending => Expenses + (Logistics?.RunningCosts ?? 0);
        internal double Balance => behaviorPolicy.Gameplay.Evaluate("economy.balance", Income, Expenses, Logistics?.RunningCosts ?? 0);
        internal void QueueSendHome(int vehicleId, bool truck) => Enqueue(new SendHomeCommand(vehicleId, truck));
        void IWorldCommandTarget.ExecutePlaceDepot(int tileId) => ExecuteCommandSynchronously(new PlaceDepotCommand(tileId));
        void IWorldCommandTarget.ExecuteSendVehicle(int vehicleId, int tileId, int destination, bool truck) =>
            ExecuteCommandSynchronously(new SendVehicleCommand(vehicleId, tileId, destination, truck));
        void IWorldCommandTarget.ExecuteSendHome(int vehicleId, bool truck)
        {
            if (truck) { var t = Logistics.Trucks.Find(x => x.Id == vehicleId); if (t != null) Logistics.SendHome(t); }
            else { var m = Logistics.Machines.Find(x => x.Id == vehicleId); if (m != null) Logistics.SendHome(m); }
        }
        void IWorldCommandTarget.ExecutePlaceSawmill(int tileId) => ExecuteCommandSynchronously(new PlaceSawmillCommand(tileId));
        public void QueueSpawnVehicle() => Enqueue(new SpawnVehicleCommand());
        internal void QueueWeather(WeatherPreset preset,int intensity,int duration) => Enqueue(new SetWeatherCommand(preset,intensity,duration));
        /// <summary>Sends a fire truck to the fire at <paramref name="target"/>, or the nearest fire with -1.</summary>
        internal void QueueDispatchFireTruck(int truck, int target = -1) => Enqueue(new DispatchFireTruckCommand(truck, target));
        void IWorldCommandTarget.ExecuteDispatchFireTruck(int truck, int target) => ExecuteCommandSynchronously(new DispatchFireTruckCommand(truck, target));
        internal void QueueDisturbance(DisturbanceTrigger kind, int tile) => Enqueue(new TriggerDisturbanceCommand(kind, tile));
        void IWorldCommandTarget.ExecuteDisturbance(DisturbanceTrigger kind, int tile)
        {
            switch (kind) {
                case DisturbanceTrigger.Fire: Disasters.Ignite(tile, 1f); break;
                case DisturbanceTrigger.SnowLoad: Disasters.ForceSnowLoad(Tuning[Tune.SnowbreakTestLoad]); break;
                case DisturbanceTrigger.ClearEffects: Disasters.ClearEffects(); break;
            }
        }
        void IWorldCommandTarget.ExecuteWeather(WeatherPreset preset,int intensity,int duration)
        {
            Environment.ForceWeather(preset,intensity,duration);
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
            if (GenerationPending) generationInputs.Add(command);
            commandJournal.Add(command.ToRecord(worldTick + (UpdatePending ? 1UL : 0UL)));
            commands.Enqueue(command);
        }

        void IWorldCommandTarget.ExecuteElevationEdit(int nodeId, int delta, int radius, int strength) =>
            ExecuteCommandSynchronously(new EditElevationCommand(nodeId, delta, radius, strength));

        void IWorldCommandTarget.ExecuteLegacyElevationEdit(int nodeId, int delta, int radius, int strength) =>
            ExecuteCommandSynchronously(new EditElevationCommand(nodeId, delta, radius, strength, true));

        void IWorldCommandTarget.ExecuteRoadPath(int startTileId, int endTileId, bool remove) =>
            ((IWorldCommandTarget)this).ExecuteRoadPath(startTileId, endTileId, remove, RoadPaving.Asphalt);

        /// <summary>The credit line gates new spending; the refusal is part of the deterministic command result.</summary>
        /// <summary>Whether a spend of <paramref name="cost"/> stays within the credit the build commands allow.</summary>
        internal bool CanAfford(double cost) =>
            behaviorPolicy.Gameplay.Evaluate("economy.invest", Balance - cost, Tuning[Tune.CreditLimit]) >= .5;

        private bool Fundable()
        {
            if (behaviorPolicy.Gameplay.Evaluate("economy.invest", Balance, Tuning[Tune.CreditLimit]) >= .5) return true;
            if (Logistics != null) Logistics.Status = Economy.NoFunds;
            return false;
        }

        void IWorldCommandTarget.ExecuteRoadRepair(int startTileId, int endTileId) =>
            ExecuteCommandSynchronously(new RoadRepairCommand(startTileId, endTileId));

        /// <summary>Game seconds between rule steps; each logical step can suspend between bounded work units.</summary>
        /// <summary>One calendar day (360 per forest year): the rules step once a day, as in Transport Tycoon.</summary>
        internal double DaySeconds => ecosystem.ForestYearSeconds / 360;
        internal int RuleSteps { get; private set; }

        /// <summary>Rain and wet ground wear the roads, and skid-trail ruts fade; applied twice a second of game time.</summary>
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
                foreach (int unit in forest.CompleteRuleEditsWork(forest.ForestYear)) yield return unit;
                if (ruleEngine.NetworkChanged) {
                    Logistics?.TrailsChanged();
                    foreach (int unit in vehicles.RemoveInvalidRoutesWork(map.IsNetworkTile, map.AreNetworkNeighbours)) yield return unit;
                }
            }
        }

        void IWorldCommandTarget.ExecuteSkidTrailPath(int startTileId, int endTileId, bool remove) =>
            ExecuteCommandSynchronously(new SkidTrailPathCommand(startTileId, endTileId, remove));

        void IWorldCommandTarget.ExecuteDigCanal(int startTileId, int endTileId) =>
            ExecuteCommandSynchronously(new DigCanalCommand(startTileId, endTileId));

        void IWorldCommandTarget.ExecuteRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface) =>
            ExecuteCommandSynchronously(new RoadPathCommand(startTileId, endTileId, remove, surface));
        void IWorldCommandTarget.ExecuteRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface, RoadBend bend) =>
            ExecuteCommandSynchronously(new RoadPathCommand(startTileId, endTileId, remove, surface, bend));

        void IWorldCommandTarget.ExecuteSpawnVehicle()
        {
            Logistics.Status = "A rönkszállítót a Járművek ablakból küldd: forrás sarang, majd cél.";
        }

        void IWorldCommandTarget.ExecutePlantForest(int tileId, ForestSpecies species) =>
            ExecuteCommandSynchronously(new PlantForestCommand(tileId, species));

        void IWorldCommandTarget.ExecuteHarvestForest(int tileId) => ExecuteCommandSynchronously(new HarvestForestCommand(tileId));

        void IWorldCommandTarget.ExecutePlantForestArea(int startTileId, int endTileId, ForestSpecies species) =>
            ExecuteCommandSynchronously(new PlantForestAreaCommand(startTileId, endTileId, species));

        void IWorldCommandTarget.ExecuteThinForestArea(int start, int end, int percent) => ExecuteCommandSynchronously(new ThinForestAreaCommand(start, end, percent));
        void IWorldCommandTarget.ExecuteHarvestForestArea(int startTileId, int endTileId) =>
            ExecuteCommandSynchronously(new HarvestForestAreaCommand(startTileId, endTileId));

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
        /// <summary>Per-step timings of the last road edit (diagnostics).</summary>
        internal string LastRoadBuildProfile { get; private set; } = "";
        public bool TryGetSurfaceZ(double x, double y, out float z) => map.TryGetSurfaceZ(x, y, out z);
        public bool TryRaycastTerrain(Vector3 rayNear, Vector3 rayFar, out Vector3 hit) =>
            map.TryRaycast(rayNear, rayFar, out hit);
        public bool SearchScreenPoint(double x, double y, double radius, double[] model, double[] projection, int[] viewport) =>
            map.SearchScreenPoint(x, y, radius, model, projection, viewport);
        public bool SearchTile(double x, double y) => map.SearchTile(x, y);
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
            LastLoadReplayedTicks = 0;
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

        public void Load(Stream source, bool allowAlgorithmMigration = false)
        {
            EnsureAvailable(allowFaulted: true);
            VerifyPresentationAccess();
            var save = WorldSaveSerializer.Read(source);
            using var candidate = RestoreCandidate(save, allowAlgorithmMigration, default);
            if (HasPresentation) candidate.SceneResources.Attach();
            AdoptRestored(candidate, preserveBoundaryActions: false);
        }

        private SimulationWorld RestoreCandidate(WorldSaveData save, bool migrate, System.Threading.CancellationToken cancellation)
        {
            save.ValidateReplay();
            if (!migrate) RequireAlgorithmRuntime(save.Checkpoint?.Algorithms);
            else if (save.Checkpoint == null || save.Checkpoint.Tick != save.Tick || save.Checkpoint.PendingCommands != 0)
                throw new InvalidOperationException("Algoritmusváltáshoz aktuális, függő parancs nélküli állapotmentés szükséges.");
            cancellation.ThrowIfCancellationRequested();
            var candidate = CreateCandidate(CreateMap(save.Terrain.ToSettings(), save.ReplayForestYearSeconds),
                save.ReplayForestYearSeconds, save.ReplaySoilModel, save.ReplayClimate);
            try {
                cancellation.ThrowIfCancellationRequested();
                if (save.Checkpoint == null) candidate.Replay(save, cancellation);
                else {
                    candidate.RestoreCheckpoint(save.ReplayCheckpoint, cancellation);
                    candidate.ReplayTail(save, cancellation);
                }
                if (migrate) candidate.algorithmGraphs = AlgorithmRuntimeManifest.CurrentReference;
                foreach (var record in save.Commands) candidate.commandJournal.Add(save.ReplayCommand(record));
                candidate.LastLoadReplayedTicks = candidate.worldTick - (save.Checkpoint?.Tick ?? 0);
                return candidate;
            } catch { candidate.Dispose(); throw; }
        }

        private void AdoptRestored(SimulationWorld candidate, bool preserveBoundaryActions)
        {
            Adopt(candidate, preserveBoundaryActions);
            LastRuleSample = "Betöltött szabálymodell; várakozás a következő áthaladásra.";
            LastLoadReplayedTicks = candidate.LastLoadReplayedTicks;
        }

        private void Adopt(SimulationWorld candidate, bool preserveBoundaryActions = false)
        {
            CancelRuleExport();
            updateWork?.Dispose(); updateWork = null;
            if (!preserveBoundaryActions) {
                DisposeGenerationWork();
                generationInputs.Clear();
                GenerationStage = "";
                GenerationError = null;
                tickBoundaryActions.Clear();
                CancelQueuedGenerationRequests();
                activeGenerationRequest?.Complete(null);
            }
            (map, candidate.map) = (candidate.map, map);
            SceneResources?.ExchangeResources(candidate.SceneResources);
            (ecosystem, candidate.ecosystem) = (candidate.ecosystem, ecosystem);
            (wildlife, candidate.wildlife) = (candidate.wildlife, wildlife);
            (transport, candidate.transport) = (candidate.transport, transport);
            (effects, candidate.effects) = (candidate.effects, effects);
            (disasters, candidate.disasters) = (candidate.disasters, disasters);
            disasters.Owner = this; candidate.disasters.Owner = candidate;
            (systems, candidate.systems) = (candidate.systems, systems);
            (commands, candidate.commands) = (candidate.commands, commands);
            (commandJournal, candidate.commandJournal) = (candidate.commandJournal, commandJournal);
            (trafficPassages, candidate.trafficPassages) = (candidate.trafficPassages, trafficPassages);
            (activePassage, candidate.activePassage) = (candidate.activePassage, activePassage);
            BindWorldQueries();
            ruleProjectName = candidate.ruleProjectName; ruleProjectWorld = candidate.ruleProjectWorld;
            SceneProblems.Clear(); SceneProblems.AddRange(candidate.SceneProblems);
            algorithmGraphs = candidate.algorithmGraphs;
            Presentation = candidate.Presentation; MachineSoundSnapshot = candidate.MachineSoundSnapshot;
            worldSpecies = candidate.worldSpecies;
            worldSpeciesDefinitions = candidate.worldSpeciesDefinitions;
            ruleEngine = candidate.ruleEngine;
            dynamics = candidate.dynamics;
            behaviorPolicy = candidate.behaviorPolicy;
            ruleValues = candidate.ruleValues; ruleValues.World = this;
            BindBehaviors();
            Expenses = candidate.Expenses;
            roadMaintenance = candidate.roadMaintenance;
            roadWeatherSeconds = candidate.roadWeatherSeconds;
            // A freshly restored candidate never has a day in flight; its enumerator would close over the candidate anyway.
            forestWork?.Dispose(); forestWork = null; forestDebtSeconds = candidate.forestDebtSeconds;
            pendingForestRateRefresh = candidate.pendingForestRateRefresh;
            ClearRuleViews();
            BindRoadRules();
            ApplyTuning(candidate.Tuning, preserveTruck: true);
            foreach (var vehicle in vehicles.Vehicles) { vehicle.RoadState = vehicles.RoadState; vehicle.Passage = vehicles.Passage; }
            Calendar = candidate.Calendar;
            worldTick = candidate.worldTick;
            lastForestryAction = candidate.lastForestryAction;
            lastForestryArea = candidate.lastForestryArea;
            estateYear = candidate.estateYear;
            publishedCoverage = candidate.publishedCoverage;
            connectedCompartments = candidate.connectedCompartments;
            LastUpdateProfile = default;
            LastRoadBuildProfile = "";
            faulted = candidate.faulted;
        }

        private void Replay(WorldSaveData save, System.Threading.CancellationToken cancellation)
        {
            int commandIndex = 0;
            double fixedDelta = 1.0 / save.TickRate;
            for (ulong tick = 0; ; tick++)
            {
                cancellation.ThrowIfCancellationRequested();
                while (commandIndex < save.Commands.Count && save.Commands[commandIndex].Tick == tick)
                    commands.Enqueue(WorldCommandFactory.Create(save.ReplayCommand(save.Commands[commandIndex++])));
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
            updateWork?.Dispose(); updateWork = null; tickBoundaryActions.Clear();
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
