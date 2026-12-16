using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon
{
    enum WorldCommandKind
    {
        EditElevation,
        RoadPath,
        SpawnVehicle,
        PlantForest,
        HarvestForest,
        PlantForestArea,
        HarvestForestArea,
        SetWeather,
        PlaceSawmill,
        RoadRepair,
        SkidTrailPath,
        PlaceDepot,
        SendVehicle,
        SendHome,
        StackSite,
        SetTuning = 16,
        SetBehaviors,
        SetRuleProject,
        TrafficPassage,
        ThinForestArea,
        SupplyIndustry,
        TendPlantation,
        DefineCompartment,
        CompartmentOrder,
        RoadMaintenance,
        BuyFleetVehicle,
        ScheduleFleetService,
        RepeatHaul,
        SetLandingCapacity,
        BuildIndustrialPlant,
        RenovateIndustrialPlant,
        TimberHaul,
        DigCanal,
        DispatchFireTruck,
        ForestCalendar,
        TriggerDisturbance,
        RailBuild,
        RailService,
        PlaceForestryOffice,
        HireForester,
        RequestSurvey,
        Bulldoze
    }

    readonly record struct WorldCommandRecord(
        ulong Tick,
        WorldCommandKind Kind,
        int A,
        int B,
        int C,
        int D,
        bool Flag,
        string RuleJson = null);

    sealed class TerrainSettingsData
    {
        public int NodeColumns { get; init; }
        public int NodeRows { get; init; }
        public int TileWidth { get; init; }
        public int TileHeight { get; init; }
        public int HeightScale { get; init; }
        public float MinimumWaterDepth { get; init; }
        public float RiverWaterHeight { get; init; }
        public float SeaLevel { get; init; }
        public int Seed { get; init; }
        public int MaxHeight { get; init; }
        public ForestPattern ForestPattern { get; init; }
        public bool RollingRelief { get; init; }

        public static TerrainSettingsData From(TerrainSettings settings) => new TerrainSettingsData
        {
            NodeColumns = settings.NodeColumns,
            NodeRows = settings.NodeRows,
            TileWidth = settings.TileWidth,
            TileHeight = settings.TileHeight,
            HeightScale = settings.HeightScale,
            MinimumWaterDepth = settings.MinimumWaterDepth,
            RiverWaterHeight = settings.RiverWaterHeight,
            SeaLevel = settings.SeaLevel,
            Seed = settings.Seed,
            MaxHeight = settings.MaxHeight,
            ForestPattern = settings.ForestPattern,
            RollingRelief = settings.RollingRelief
        };

        public TerrainSettings ToSettings() => new TerrainSettings(
            NodeColumns, NodeRows, TileWidth, TileHeight, HeightScale,
            MinimumWaterDepth, RiverWaterHeight, SeaLevel, Seed, MaxHeight, ForestPattern, RollingRelief);
    }

    sealed class WorldSaveData
    {
        public const int CurrentVersion = 20;
        // Bump whenever native simulation semantics change. Editable graphs and tuning
        // are stored separately in the checkpoint/journal; this identifies their runtime.
        public const string CurrentRuntimeRulesVersion = "forestycoon-simulation/2026-12-16.1";
        public string RuntimeRulesVersion { get; init; } = CurrentRuntimeRulesVersion;
        public WorldSaveData() { }
        // Missing JSON must not silently inherit today's runtime identifier.
        [System.Text.Json.Serialization.JsonConstructor]
        public WorldSaveData(string runtimeRulesVersion) => RuntimeRulesVersion = runtimeRulesVersion;
        public int Version { get; init; } = CurrentVersion;
        public double TickRate { get; init; } = 30.0;
        public double ForestYearSeconds { get; init; } = EnvironmentSystem.SecondsPerForestYear;
        public SoilModelData SoilModel { get; init; }
        public ClimateDefinition Climate { get; init; }
        internal ClimateDefinition ReplayClimate => Version < 9 ? ClimateDefinition.Legacy :
            Climate ?? throw new InvalidOperationException("Save has no climate model.");
        public WorldCheckpointData Checkpoint { get; init; }
        private bool RecentSnapshot => RuntimeRulesVersion is
            "forestycoon-simulation/2026-11-13.1"
            or "forestycoon-simulation/2026-11-20.1"
            or "forestycoon-simulation/2026-11-20.2"
            or "forestycoon-simulation/2026-11-20.3"
            or "forestycoon-simulation/2026-11-28.1"
            or "forestycoon-simulation/2026-11-28.2"
            or "forestycoon-simulation/2026-11-28.3"
            or "forestycoon-simulation/2026-12-03.1"
            or "forestycoon-simulation/2026-12-12.1"
            or "forestycoon-simulation/2026-12-12.2"
            or "forestycoon-simulation/2026-12-12.3"
            or "forestycoon-simulation/2026-12-12.4"
            or "forestycoon-simulation/2026-12-15.1"
            or "forestycoon-simulation/2026-12-15.2";
        internal WorldCheckpointData ReplayCheckpoint {
            get {
                var state = Version < 18 && Checkpoint != null
                    ? Checkpoint with { DeliveredTimber = Checkpoint.Logistics?.Mills?.Sum(m => m?.Received ?? 0) ?? Checkpoint.DeliveredTimber } : Checkpoint;
                if (state?.Vehicles?.Vehicles == null || RuntimeRulesVersion is CurrentRuntimeRulesVersion or "forestycoon-simulation/2026-12-01.1" || RecentSnapshot) return state;
                // Earlier non-physical shuttles could stop just beyond an endpoint. Keep their timber at the actual loading stop.
                return state with { Vehicles = state.Vehicles with { Vehicles = state.Vehicles.Vehicles.Select(v => {
                    if (v.Physics || v.Transit || v.SourceTiles == null || v.State is not (VehicleTransportState.Loading or VehicleTransportState.Waiting or VehicleTransportState.Unloading)) return v;
                    double last = v.Route.Length - 1;
                    if (last <= 0) return v;
                    double position = Math.Floor(v.Position / (2 * last)) * 2 * last + (v.State == VehicleTransportState.Unloading ? last : 0);
                    return v with { Position = position, PreviousPosition = position };
                }).ToArray() } };
            }
        }
        internal SoilLandscapeDefinition ReplaySoilModel => Version < 7 ? SoilLandscapeDefinition.Legacy :
            (SoilModel ?? throw new InvalidOperationException("Save has no soil model.")).ToDefinition();
        internal double ReplayForestYearSeconds => Version == 4 ? EnvironmentSystem.SecondsPerForestYear : ForestYearSeconds;
        internal bool ReplayLegacyTerrainEdits => Version < 6;
        // In v6 the previously unused elevation Flag identifies historical v4/v5 edit semantics.
        internal WorldCommandRecord ReplayCommand(WorldCommandRecord record) =>
            ReplayLegacyTerrainEdits && record.Kind == WorldCommandKind.EditElevation ? record with { Flag = true } : record;
        public ulong Tick { get; init; }
        public TerrainSettingsData Terrain { get; init; } = new TerrainSettingsData();
        public List<WorldCommandRecord> Commands { get; init; } = new List<WorldCommandRecord>();

        public void Validate()
        {
            if (Version != 4 && Version != 5 && Version != 6 && Version != 7 && Version != 8 && Version != 9 && Version != 10 && Version != 11 && Version != 12 && Version != 13 && Version != 14 && Version != 15 && Version != 16 && Version != 17 && Version != 18 && Version != 19 && Version != CurrentVersion)
                throw new NotSupportedException($"Save version {Version} is not supported; expected {CurrentVersion}.");
            // The new clocks are opt-in. Old commands replay with a calendar multiplier of one.
            bool migratedRuntime = (Version == 19 && RuntimeRulesVersion == "forestycoon-simulation/2026-12-01.1")
                || (Version == 12 && RuntimeRulesVersion == "forestycoon-simulation/2026-10-10.1")
                || (Version == 13 && RuntimeRulesVersion is "forestycoon-simulation/2026-10-10.2" or "forestycoon-simulation/2026-10-10.3")
                || (Version == 14 && RuntimeRulesVersion == "forestycoon-simulation/2026-10-10.4")
                || (Version == 15 && RuntimeRulesVersion == "forestycoon-simulation/2026-10-10.5");
            // Older runtimes can import complete states; never replay their history under changed simulation semantics.
            bool previousSnapshot = Version is >= 16 and <= CurrentVersion && (RecentSnapshot || RuntimeRulesVersion is "forestycoon-simulation/2026-10-10.6" or "forestycoon-simulation/2026-10-16.1" or "forestycoon-simulation/2026-10-17.1" or "forestycoon-simulation/2026-10-19.1" or "forestycoon-simulation/2026-10-19.2" or "forestycoon-simulation/2026-10-19.3" or "forestycoon-simulation/2026-10-21.1" or "forestycoon-simulation/2026-10-30.1" or "forestycoon-simulation/2026-10-31.1" or "forestycoon-simulation/2026-10-31.2" or "forestycoon-simulation/2026-10-31.3" or "forestycoon-simulation/2026-10-31.4")
                && Checkpoint != null && Checkpoint.Tick == Tick;
            if (Version >= 12 && !migratedRuntime && !previousSnapshot && !string.Equals(RuntimeRulesVersion, CurrentRuntimeRulesVersion, StringComparison.Ordinal))
                throw new NotSupportedException($"Simulation rules runtime '{RuntimeRulesVersion ?? "missing"}' is not supported; expected '{CurrentRuntimeRulesVersion}'.");
            if (!EnvironmentSystem.IsValidForestYearSeconds(ReplayForestYearSeconds))
                throw new InvalidOperationException("Save forest year duration must be between 120 and 1200 seconds.");
            if (!double.IsFinite(TickRate) || TickRate <= 0.0)
                throw new InvalidOperationException("Save tick rate must be positive.");
            if (Terrain == null) throw new InvalidOperationException("Save has no terrain settings.");
            if (Commands == null) throw new InvalidOperationException("Save has no command journal.");
            _ = ReplaySoilModel;
            _ = ReplayClimate;
            if (Checkpoint != null) {
                if (Version >= 19) CheckpointGuard.Require(Checkpoint.Vehicles?.Physics != null, "sampled truck physics");
                if (Checkpoint.Vehicles?.Physics != null) _ = Checkpoint.Vehicles.Physics.Restore();
                if (Checkpoint.Scene != null) {
                    CheckpointGuard.Require(Checkpoint.Scene.InitialState == null, "nested scene snapshot");
                    Checkpoint.Scene.Validate();
                }
                if (Version >= 13) CheckpointGuard.Require(Checkpoint.Ecology?.Environment?.Snow != null, "seasonal snow checkpoint");
                if (Checkpoint.Tuning != null) _ = GameTuning.FromOverrides(Checkpoint.Tuning);
                if (Version >= 14 && Checkpoint.Behaviors == null) throw new InvalidOperationException("Save has no behavior model.");
                var dynamics = new DynamicsRuntime(Checkpoint.Dynamics ?? new DynamicsModel(), SimulationWorld.RuleWorldFields, _ => 0);
                if (Checkpoint.DynamicsValues != null) dynamics.Restore(Checkpoint.DynamicsValues);
                if (Version >= 17 && (Checkpoint.Dynamics == null || Checkpoint.DynamicsValues == null)) throw new InvalidOperationException("Save has no dynamics state.");
                if (Checkpoint.Behaviors != null) {
                    var project = SimulationWorld.CheckpointProject(Checkpoint);
                    _ = new WorldBehaviorPolicy(project.Behaviors, DynamicsRuntime.Keys(dynamics.Document, SimulationWorld.RuleWorldFields), dynamics.Read);
                }
                if (Version >= 15 && Checkpoint.BehaviorStates == null) throw new InvalidOperationException("Save has no controller state.");
                CheckpointGuard.Require(Version >= 8 && Checkpoint.Version is 1 or 2 &&
                    (Version < 11 || Checkpoint.Version == 2), "world snapshot version");
                CheckpointGuard.Require(double.IsFinite(Checkpoint.RoadWeatherSeconds) && Checkpoint.RoadWeatherSeconds >= 0 &&
                    Checkpoint.RoadWeatherSeconds < 0.5, "road weather remainder");
                CheckpointGuard.Require(Checkpoint.Tick <= Tick && Checkpoint.CommandCursor >= 0 && Checkpoint.PendingCommands >= 0 &&
                    (long)Checkpoint.CommandCursor + Checkpoint.PendingCommands <= Commands.Count, "world snapshot cursor");
                CheckpointGuard.Require(Checkpoint.Terrain != null && Checkpoint.Ecology != null && Checkpoint.Wildlife != null &&
                    Checkpoint.Logistics != null && Checkpoint.Vehicles != null && Checkpoint.Effects != null, "world snapshot systems");
            }
        }

        internal void ValidateReplay()
        {
            Validate();
            if (!double.IsFinite(1.0 / TickRate)) throw new InvalidOperationException("Save tick duration must be finite.");
            ulong previousTick = 0;
            for (int i = 0; i < Commands.Count; i++)
            {
                var record = Commands[i];
                if (record.Tick > Tick || (i > 0 && record.Tick < previousTick))
                    throw new System.IO.InvalidDataException("Save commands are not in deterministic tick order.");
                WorldCommandFactory.Create(record);
                previousTick = record.Tick;
            }
        }
    }
}
