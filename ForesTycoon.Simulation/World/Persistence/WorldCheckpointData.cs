using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ForesTycoon
{
    internal sealed record RoadGradientCheckpoint(float X, float Y);
    internal sealed record RoadRouteCheckpoint(CheckpointPosition[] Centers, RoadGradientCheckpoint[] Gradients);
    internal sealed record VehicleCheckpoint(int Id, int[] Route, double Speed, float Capacity, bool Physics,
        RoadRouteCheckpoint RoadGeometry, double CurrentSpeed, double Position, double PreviousPosition, float Cargo,
        bool CargoStops, int[] SourceTiles, int Mill, bool Blocked, VehicleTransportState State, float TransferProgress,
        double FuelUsed = 0, double Distance = 0, bool Transit = false, bool TransitArrived = false, bool Broken = false, int LastPassageTile = -1,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        RigState Rig = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IndustryFreight Freight = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TrafficCheckpoint Traffic = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TruckBodyCheckpoint Body = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PoseCorrection Correction = null);
    internal sealed record TrafficCheckpoint(double Wait, int Blocker, double Cooldown, int RouteChanges, PassingMove Passing,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string DockWait = null);
    internal sealed record VehiclesCheckpoint(int NextId, bool RoadPhysics, bool CargoStops, VehicleCheckpoint[] Vehicles,
        TruckPhysicsCheckpoint Physics = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VehicleSystem.RoadDelay[] RoadDelays = null, double DelayClock = 0);
    internal sealed record TruckPhysicsCheckpoint(float EmptyMass, float Power, float MaxTractiveForce, float DragArea,
        float Drivetrain, float TimberDensity, float FuelPerKilowattHour, float IdleFuelPerHour, float Braking,
        float RollingAsphalt, float RollingGravel, float RollingDirt, float RoughnessRolling, RigProfile Geometry = null,
        float StandstillGap = 2, float FollowingTime = 1.7f, float FollowingAcceleration = .3f,
        float ComfortableBraking = 2, float LateralAcceleration = 2)
    {
        internal static TruckPhysicsCheckpoint From(TruckSpec s) => new(s.EmptyMass, s.Power, s.MaxTractiveForce, s.DragArea,
            s.Drivetrain, s.TimberDensity, s.FuelPerKilowattHour, s.IdleFuelPerHour, s.Braking,
            s.RollingAsphalt, s.RollingGravel, s.RollingDirt, s.RoughnessRolling, s.Geometry,
            s.StandstillGap, s.FollowingTime, s.FollowingAcceleration, s.ComfortableBraking, s.LateralAcceleration);
        internal TruckSpec Restore()
        {
            void Check(float value, Tune key) {
                var range = GameTuning.Spec(key);
                CheckpointGuard.Require(float.IsFinite(value) && value >= (float)range.Min && value <= (float)range.Max, "sampled truck physics");
            }
            Check(EmptyMass, Tune.EmptyMass); Check(Power, Tune.Power); Check(MaxTractiveForce, Tune.MaxTractiveForce);
            Check(DragArea, Tune.DragArea); Check(Drivetrain, Tune.Drivetrain); Check(TimberDensity, Tune.TimberDensity);
            Check(FuelPerKilowattHour, Tune.FuelPerKilowattHour); Check(IdleFuelPerHour, Tune.IdleFuelPerHour); Check(Braking, Tune.Braking);
            Check(StandstillGap, Tune.StandstillGap); Check(FollowingTime, Tune.FollowingTime); Check(FollowingAcceleration, Tune.FollowingAcceleration);
            Check(ComfortableBraking, Tune.ComfortableBraking); Check(LateralAcceleration, Tune.LateralAcceleration);
            Check(RollingAsphalt, Tune.RollingAsphalt); Check(RollingGravel, Tune.RollingGravel);
            Check(RollingDirt, Tune.RollingDirt); Check(RoughnessRolling, Tune.RoughnessRolling);
            Geometry?.Validate();
            var geometry = Geometry?.Copy();
            if (geometry != null) VehicleGeometryProfiles.ConfigureTrailerAxles(geometry.Axles, geometry.Trailers.Length);
            return new(EmptyMass, Power, MaxTractiveForce, DragArea, Drivetrain, TimberDensity, FuelPerKilowattHour, IdleFuelPerHour, Braking) {
                RollingAsphalt = RollingAsphalt, RollingGravel = RollingGravel, RollingDirt = RollingDirt, RoughnessRolling = RoughnessRolling,
                StandstillGap = StandstillGap, FollowingTime = FollowingTime, FollowingAcceleration = FollowingAcceleration,
                ComfortableBraking = Math.Min(Braking, ComfortableBraking), LateralAcceleration = LateralAcceleration, Geometry = geometry };
        }
    }
    internal sealed record AnimalCheckpoint(int Id, int Tile, int TargetTile, CheckpointPosition Position,
        CheckpointPosition PreviousPosition, CheckpointPosition Target, float Yaw, float PreviousYaw, float Blend,
        float Hunger, float WanderNeed, double WalkTime, double Age, uint Seed,
        double? PreviousWalkTime = null, double? PreviousAge = null, string Kind = "deer", Dictionary<string, double> Fields = null,
        double DistanceMoved = 0);
    internal sealed record ForageCheckpoint(int Tile, float Depletion);
    internal sealed record WildlifeHabitatCheckpoint(int Tile, CheckpointPosition Position, uint Rank);
    internal sealed record AnimalTypeCheckpoint(string Kind, int DesiredPopulation);
    internal sealed record WildlifeCheckpoint(AnimalCheckpoint[] Animals, ForageCheckpoint[] Forage,
        ulong ForestRevision, ulong SurfaceRevision, int NextAnimalId = 1,
        WildlifeHabitatCheckpoint[] Habitat = null, AnimalTypeCheckpoint[] Types = null);
    internal sealed record PileCheckpoint(int Tile, float Volume);
    internal sealed record HarvestCheckpoint(int[] Tiles, float InitialVolume, int Landing = -1, PileCheckpoint[] Piles = null, float LandingStock = 0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ulong[] MarkedTrees = null, int Food = 0, long LastFedDay = -1, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CompartmentNumber = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double ExtractedVolume = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Thinning = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Estate = 0);
    internal sealed record ForestMachineCheckpoint(int Id, ForestMachineKind Kind, int Site, int[] Path, double Position, double PreviousPosition,
        ForestMachineState State, ForestMachineState Goal, float Cargo, double WorkTime, int Home = -1, bool HomeRequested = false,
        int Source = -1, int Target = -1, int Destination = -1, double CargoValue = 0, double FuelUsed = 0, double UnitPrice = 0,
        UpkeepCheckpoint Upkeep = null, bool HasWork = false, float LogTransferVolume = 0, double LogTransferValue = 0, double LogCycleDuration = 0,
        double LogGripPhase = ForwarderLoading.Grip, double LogReleasePhase = ForwarderLoading.Release,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        RigState Rig = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        ProcessorStem? ProcessorStem = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        PlanPoint? WorkDeparture = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] TimberGrades Grades = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] TimberGrades GrappleGrades = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? EnteredRut = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ForwarderRouteDecision LastLoadedRoute = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LoadedHaulActual? LastHaulActual = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TimberHaulOrder Haul = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ulong FollowedTreeInLoad = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int StemWait = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ulong StemWaitStem = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] HaulLedger Ledger = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float[] PieceDiameters = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Skidder = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CutLog[] Pieces = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CutLog? GrapplePiece = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int PickPosition = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GroundBundle? Bundle = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PassingMove Passing = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool WaitWhenEmpty = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SkidderCrewCheckpoint Crew = null);
    internal sealed record UpkeepCheckpoint(float Wear, bool Broken, float RepairLeft, uint Seed, int Breakdowns,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ServiceBooked = false);
    internal sealed record DepotCheckpoint(int TileId, int[] Footprint, CheckpointPosition Position,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] DepotMove Move = default,
        // One more than the index of a parking lot's hall; 0 for a hall.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Hall = 0,
        // The side of the gates, 1 to 4; 0 follows the longest road.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Front = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Estate = 0);
    internal sealed record TruckCheckpoint(int Id, int Home, TruckPhase Phase, int Vehicle, int Source, int Destination, bool HomeRequested,
        int Target = -1, double CargoValue = 0, double FuelCharged = 0, UpkeepCheckpoint Upkeep = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RepeatHaul = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] TimberGrades Grades = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float PlannedLoad = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double DeliveredOnOrder = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool YieldingBay = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double BayPriority = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] HaulLedger Ledger = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AwaitsLoad = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Craneless = false,
        // Written for the trucks without a trailer only: the other two are told apart by Craneless, as in older saves.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] TruckKind Kind = TruckKind.Crane,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Dispatched = false);
    internal sealed record StackCheckpoint(int Id, int Tile, double Volume, double Value,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Capacity = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] TimberGrades Grades = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CutLog[] Pieces = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Loader = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[] Siding = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Estate = 0);
    internal sealed record MillCheckpoint(int TileId, int[] Footprint, CheckpointPosition Position, double Received, double Stock, double Processed,
        ForestIndustry Kind = ForestIndustry.EstateSawmill, int Labour = 0, int Kaolin = 0, int Chemicals = 0, int Coal = 0, double Progress = 0, double? Output = null, long Shipped = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IndustryAccounts Accounts = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IndustrialWorks Works = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float LogDiameter = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double YearReceived = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[] Lane = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Front = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Estate = 0);
    internal sealed record RailCheckpoint(int From, int To, int[] Tiles, bool Running, bool Returning,
        double Position, float Cargo, double Value, TimberGrades Grades, double Delivered, double Dwell,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool UnderConstruction = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IndustrySupply? Supply = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Speed = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] HaulLedger Ledger = default);
    internal sealed record LogisticsCheckpoint(HarvestCheckpoint[] Sites, MillCheckpoint[] Mills, string Status,
        ForestMachineCheckpoint[] Machines = null, int NextMachineId = 1,
        DepotCheckpoint[] Depots = null, TruckCheckpoint[] Trucks = null, int NextTruckId = 1,
        StackCheckpoint[] Stacks = null, int NextStackId = 1, double Income = 0, double RunningCosts = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[][] Compartments = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[] Fences = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double FenceWearClock = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, double> FenceServicedAt = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[] MaintainedFences = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, StandTreatment> Treatments = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, double> LastSelection = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, TreatmentPlan> Plans = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, TreatmentStep[]> PlanTemplates = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, string> CompartmentNames = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RailCheckpoint[] Railways = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ForestryOfficesCheckpoint ForestryOffices = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, StandSurvey[]> Surveys = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SurveyedYear = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, float> BarrierArms = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, ForesTycoon.Rules.GameFixtureSite> GameFixtures = null,
        // The estates beside the player's, whose own accounts stay where they have always been. Null without a rival.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EstateCheckpoint[] Estates = null,
        // The owner of every parcel of land. Null where all of it is the player's.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[] Land = null,
        // What the player's estate was worth at every year close of a contest. Null without a rival.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[] Worth = null);
    internal sealed record EstateCheckpoint(string Name, double Income, double RunningCosts, double Expenses, double Delivered, string Status, CareerCheckpoint Career,
        // Null for an estate nobody runs.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RivalCheckpoint Forester = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[] Worth = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Warned = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Dissolved = false);
    internal sealed record RivalCheckpoint(int Month, int[] CutOff, int[] Cut, int[] Mended, int[] LostPiles, ForesTycoon.Rules.ForestIndustry[] NoPlace, bool NoParking, bool OutOfWood,
        RivalLevel Level = RivalLevel.Skilled, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BoughtLand = false);
    internal sealed record ForesterJobCheckpoint(int Id, ForesterJobKind Kind, int Compartment, int OfficeId, int Tile, int Work, int Option,
        string Payload, double QueuedYear, string Problem, ulong BlockedAt = ulong.MaxValue);
    internal sealed record ForesterCheckpoint(int Id, ForesterPhase Phase, int Tile, int[] Path, int PathIndex, double Progress, double WorkLeft,
        ForesterJobCheckpoint Job, ulong BlockedAt, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Speed = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RigState Ride = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int ShuttleOffice = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double CruiseLimit = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PassingMove Passing = null);
    internal sealed record OfficeCheckpoint(int Id, int TileId, int[] Footprint, CheckpointPosition Position, ForesterCheckpoint[] Foresters,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Front = 0);
    internal sealed record ForestryOfficesCheckpoint(OfficeCheckpoint[] Offices, ForesterJobCheckpoint[] Jobs, SupervisedOrder[] Ready,
        int NextOffice, int NextForester, int NextJob);
    internal sealed record CareerCheckpoint(double Funds, string[] Open, int PlantedTiles,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long Sawn = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long Paper = 0)
    {
        internal static CareerCheckpoint Of(CareerProgress career) => career == null ? null
            : new(career.Funds, [.. System.Linq.Enumerable.Order(career.Open, StringComparer.Ordinal)], career.PlantedTiles, career.Sawn, career.Paper);
    }
    internal sealed record WorldCheckpointData(int Version, ulong Tick, int CommandCursor, int PendingCommands,
        TerrainCheckpoint Terrain, EcologyCheckpoint Ecology, WildlifeCheckpoint Wildlife, LogisticsCheckpoint Logistics,
        VehiclesCheckpoint Vehicles, float AvailableTimber, double DeliveredTimber, EffectCheckpoint[] Effects,
        ForestryActionResult LastAction, ForestryAreaSummary LastArea, double Expenses = 0,
        Dictionary<string, double> Tuning = null, double RoadWeatherSeconds = 0, BehaviorModel Behaviors = null,
        BehaviorControllerSnapshot[] BehaviorStates = null, DynamicsModel Dynamics = null,
        Dictionary<string, double> DynamicsValues = null, string RuleProjectName = null,
        // Null: the built-in rule book with no custom fields, so older saves and the opening reference stay unchanged.
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        RuleBookCheckpoint RuleBook = null,
        // Null between rule steps; set while a step is spread over ticks (SimulationWorld.WeatherRoads).
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        RuleStepCheckpoint RuleStep = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool PendingForestRateRefresh = false,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        ForesTycoon.Rules.SpeciesDefinition[] Species = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        WorldScenario Scene = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        PresentationBindings Presentation = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<int, RoadMaintenanceState> RoadMaintenance = null,
        // Null in saves made before natural disturbances existed: no fire, endemic insects, no fire trucks.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DisasterCheckpoint Disasters = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ForestCalendar Calendar = null,
        // Forest seconds owed to the day stream; absent in older saves.
        double ForestDebtSeconds = 0,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EstateYear EstateYear = null,
        // Null in free play and in older saves: everything may be bought and built.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CareerCheckpoint Career = null);
}
