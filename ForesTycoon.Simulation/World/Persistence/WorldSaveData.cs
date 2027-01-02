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
        Bulldoze,
        DispatchCrew,
        PassingPlace,
        PlaceParking,
        BuildLandingLoader,
        BuildLandingSiding,
        PlaceGameFixture,
        OpenDevelopment,
        BuyLand,
        DissolveEstate
    }

    readonly record struct WorldCommandRecord(
        ulong Tick,
        WorldCommandKind Kind,
        int A,
        int B,
        int C,
        int D,
        bool Flag,
        string RuleJson = null,
        // The estate that gave the order; 0, the player, is not written.
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Estate = 0);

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
        public const int CurrentVersion = 21;
        // Bump whenever native simulation semantics change. Editable graphs and tuning
        // are stored separately in the checkpoint/journal; this identifies their runtime.
        public const string CurrentRuntimeRulesVersion = "forestycoon-simulation/2027-01-02.1";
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
        public WorldCheckpointData Checkpoint { get; init; }
        public ulong Tick { get; init; }
        public TerrainSettingsData Terrain { get; init; } = new TerrainSettingsData();
        public List<WorldCommandRecord> Commands { get; init; } = new List<WorldCommandRecord>();

        public void Validate()
        {
            if (Version != CurrentVersion)
                throw new NotSupportedException($"Save version {Version} is not supported; expected {CurrentVersion}.");
            if (!string.Equals(RuntimeRulesVersion, CurrentRuntimeRulesVersion, StringComparison.Ordinal))
                throw new NotSupportedException($"Simulation rules runtime '{RuntimeRulesVersion ?? "missing"}' is not supported; expected '{CurrentRuntimeRulesVersion}'.");
            if (!EnvironmentSystem.IsValidForestYearSeconds(ForestYearSeconds))
                throw new InvalidOperationException("Save forest year duration must be between 120 and 1200 seconds.");
            if (!double.IsFinite(TickRate) || TickRate <= 0.0)
                throw new InvalidOperationException("Save tick rate must be positive.");
            if (Terrain == null) throw new InvalidOperationException("Save has no terrain settings.");
            if (Commands == null) throw new InvalidOperationException("Save has no command journal.");
            if (SoilModel == null) throw new InvalidOperationException("Save has no soil model.");
            _ = SoilModel.ToDefinition();
            if (Climate == null) throw new InvalidOperationException("Save has no climate model.");
            if (Checkpoint != null) {
                CheckpointGuard.Require(Checkpoint.Vehicles?.Physics != null, "sampled truck physics");
                if (Checkpoint.Vehicles?.Physics != null) _ = Checkpoint.Vehicles.Physics.Restore();
                if (Checkpoint.Scene != null) {
                    CheckpointGuard.Require(Checkpoint.Scene.InitialState == null, "nested scene snapshot");
                    Checkpoint.Scene.Validate();
                }
                CheckpointGuard.Require(Checkpoint.Ecology?.Environment?.Snow != null, "seasonal snow checkpoint");
                if (Checkpoint.Tuning != null) _ = GameTuning.FromOverrides(Checkpoint.Tuning);
                if (Checkpoint.Behaviors == null) throw new InvalidOperationException("Save has no behavior model.");
                var dynamics = new DynamicsRuntime(Checkpoint.Dynamics ?? new DynamicsModel(), SimulationWorld.RuleWorldFields, _ => 0);
                if (Checkpoint.DynamicsValues != null) dynamics.Restore(Checkpoint.DynamicsValues);
                if ((Checkpoint.Dynamics == null || Checkpoint.DynamicsValues == null)) throw new InvalidOperationException("Save has no dynamics state.");
                if (Checkpoint.Behaviors != null) {
                    var project = SimulationWorld.CheckpointProject(Checkpoint);
                    _ = new WorldBehaviorPolicy(project.Behaviors, DynamicsRuntime.Keys(dynamics.Document, SimulationWorld.RuleWorldFields), dynamics.Read);
                }
                if (Checkpoint.BehaviorStates == null) throw new InvalidOperationException("Save has no controller state.");
                CheckpointGuard.Require(Checkpoint.Version == 2, "world snapshot version");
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
