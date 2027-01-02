using System;

namespace ForesTycoon
{
    static class WorldCommandFactory
    {
        public static IWorldCommand Create(WorldCommandRecord record) => record.Estate == 0 ? CreateOrder(record) : new EstateOrder(CreateOrder(record), record.Estate);

        private static IWorldCommand CreateOrder(WorldCommandRecord record) => record.Kind switch
        {
            WorldCommandKind.TrafficPassage => new TrafficPassageCommand(System.Text.Json.JsonSerializer.Deserialize<TrafficPassage>(record.RuleJson)),
            WorldCommandKind.SetRuleProject => new SetRuleProjectCommand(RuleProject.FromJson(record.RuleJson)),
            WorldCommandKind.SetBehaviors => new SetBehaviorsCommand(BehaviorModel.FromJson(record.RuleJson)),
            WorldCommandKind.SetTuning => new SetTuningCommand(GameTuning.FromJson(record.RuleJson)),
            WorldCommandKind.EditElevation => new EditElevationCommand(record.A, record.B, record.C, record.D),
            // C carries the surface; old saves have 0, the asphalt every earlier road was built with.
            WorldCommandKind.RoadPath => new RoadPathCommand(record.A, record.B, record.Flag,
                Enum.IsDefined((RoadPaving)record.C) ? (RoadPaving)record.C
                    : throw new InvalidOperationException($"Unknown road surface: {record.C}."),
                record.D is >= 0 and <= (int)RoadBend.VFirst ? (RoadBend)record.D
                    : throw new InvalidOperationException($"Unknown road bend: {record.D}.")),
            WorldCommandKind.PassingPlace => new PassingPlaceCommand(record.A, record.B, record.Flag),
            WorldCommandKind.RoadMaintenance => new RoadMaintenanceCommand(record.A, record.B, record.Flag),
            WorldCommandKind.RailBuild => new RailBuildCommand(System.Text.Json.JsonSerializer.Deserialize<RailPlan>(record.RuleJson)
                ?? throw new InvalidOperationException("Missing railway plan.")),
            WorldCommandKind.RailService => new RailServiceCommand(record.A, record.Flag),
            WorldCommandKind.RoadRepair => new RoadRepairCommand(record.A, record.B),
            WorldCommandKind.SkidTrailPath => new SkidTrailPathCommand(record.A, record.B, record.Flag),
            WorldCommandKind.BuyFleetVehicle => new BuyFleetVehicleCommand(record.A, (FleetVehicleType)record.B),
            WorldCommandKind.ScheduleFleetService => new ScheduleFleetServiceCommand(record.A, record.Flag),
            WorldCommandKind.RepeatHaul => new RepeatHaulCommand(record.A, record.Flag, record.B == 1),
            WorldCommandKind.DispatchCrew => new DispatchCrewCommand(record.A),
            WorldCommandKind.TimberHaul => System.Text.Json.JsonSerializer.Deserialize<TimberHaulOrder>(record.RuleJson)
                ?? throw new InvalidOperationException("Missing timber haul order."),
            WorldCommandKind.SetLandingCapacity => new LandingCapacityCommand(record.A, record.B),
            WorldCommandKind.OpenDevelopment => new OpenDevelopmentCommand(record.A),
            WorldCommandKind.BuyLand => new BuyLandCommand(record.A),
            WorldCommandKind.DissolveEstate => new DissolveEstateCommand(),
            WorldCommandKind.BuildLandingLoader => new BuildLandingLoaderCommand(record.A),
            WorldCommandKind.BuildLandingSiding => new BuildLandingSidingCommand(record.A),
            WorldCommandKind.PlaceGameFixture => new PlaceGameFixtureCommand(record.A, (ForesTycoon.Rules.GameFixture)record.B, record.C),
            WorldCommandKind.BuildIndustrialPlant => new BuildIndustrialPlantCommand(record.A, (ForestIndustry)record.B, record.C),
            WorldCommandKind.RenovateIndustrialPlant => new RenovateIndustrialPlantCommand(record.A),
            WorldCommandKind.PlaceDepot => new PlaceDepotCommand(record.A, record.B),
            WorldCommandKind.PlaceParking => new PlaceParkingCommand(record.A, record.B),
            WorldCommandKind.SendVehicle => new SendVehicleCommand(record.A, record.B, record.C - 1, record.Flag),
            WorldCommandKind.StackSite => new StackSiteCommand(record.A, record.Flag),
            WorldCommandKind.SendHome => new SendHomeCommand(record.A, record.Flag),
            WorldCommandKind.PlaceSawmill => new PlaceSawmillCommand(record.A, (ForestIndustry)record.B, record.C),
            WorldCommandKind.SupplyIndustry => new SupplyIndustryCommand(record.A, (IndustrySupply)record.B),
            WorldCommandKind.DefineCompartment => new DefineCompartmentCommand(System.Text.Json.JsonSerializer.Deserialize<int[]>(record.RuleJson)),
            WorldCommandKind.CompartmentOrder => new CompartmentOrderCommand(record.A, (CompartmentWork)record.B, record.C, record.RuleJson, record.Flag),
            WorldCommandKind.PlaceForestryOffice => new PlaceForestryOfficeCommand(record.A, record.B),
            WorldCommandKind.HireForester => new HireForesterCommand(record.A),
            WorldCommandKind.RequestSurvey => new RequestSurveyCommand(record.A),
            WorldCommandKind.Bulldoze => new BulldozeCommand(record.A, record.B, (BulldozeFilter)record.C),
            WorldCommandKind.TendPlantation => new TendPlantationCommand(record.A, record.B),
            WorldCommandKind.SpawnVehicle => new SpawnVehicleCommand(),
            WorldCommandKind.SetWeather => new SetWeatherCommand((WeatherPreset)record.A,record.B,record.C),
            WorldCommandKind.PlantForest => new PlantForestCommand(record.A, (ForestSpecies)record.B),
            WorldCommandKind.HarvestForest => new HarvestForestCommand(record.A),
            WorldCommandKind.PlantForestArea =>
                new PlantForestAreaCommand(record.A, record.B, (ForestSpecies)record.C),
            WorldCommandKind.ThinForestArea => new ThinForestAreaCommand(record.A, record.B, record.C),
            WorldCommandKind.HarvestForestArea => new HarvestForestAreaCommand(record.A, record.B),
            WorldCommandKind.DigCanal => new DigCanalCommand(record.A, record.B),
            WorldCommandKind.ForestCalendar => new ForestCalendarCommand(record.A, record.Flag, record.B),
            WorldCommandKind.DispatchFireTruck => new DispatchFireTruckCommand(record.A, record.B - 1),
            WorldCommandKind.TriggerDisturbance => new TriggerDisturbanceCommand((DisturbanceTrigger)record.A, record.B),
            _ => throw new InvalidOperationException($"Unknown world command kind: {record.Kind}.")
        };
    }
}
