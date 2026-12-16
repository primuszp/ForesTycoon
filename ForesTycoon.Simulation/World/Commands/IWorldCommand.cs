namespace ForesTycoon
{
    interface IWorldCommand
    {
        void Execute(IWorldCommandTarget world);
        WorldCommandRecord ToRecord(ulong tick);
    }

    interface IWorldCommandTarget
    {
        void ExecuteForestCalendar(ForestCalendarCommand command) => throw new System.NotSupportedException();
        void ExecuteDefineCompartment(int[] corners) => throw new System.NotSupportedException();
        void ExecuteCompartmentOrder(int tile, CompartmentWork work, int option, string previewMarks = null) => throw new System.NotSupportedException();
        void ExecuteRuleProject(string json) => throw new System.NotSupportedException();
        void ExecuteBehaviors(string json) => throw new System.NotSupportedException();
        void ExecuteTrafficPassage(string json) => throw new System.NotSupportedException();
        void ExecuteTuning(string json) => throw new System.NotSupportedException();
        void ExecuteElevationEdit(int nodeId, int delta, int radius, int strength);
        void ExecuteLegacyElevationEdit(int nodeId, int delta, int radius, int strength) =>
            ExecuteElevationEdit(nodeId, delta, radius, strength);
        void ExecuteRoadPath(int startTileId, int endTileId, bool remove);
        void ExecuteRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface) =>
            ExecuteRoadPath(startTileId, endTileId, remove);
        void ExecuteRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface, RoadBend bend) =>
            ExecuteRoadPath(startTileId, endTileId, remove, surface);
        void ExecuteRoadMaintenance(int start, int end, bool enabled) => throw new System.NotSupportedException();
        void ExecuteRailBuild(RailPlan plan) => throw new System.NotSupportedException();
        void ExecuteRailService(int from, bool running) => throw new System.NotSupportedException();
        void ExecuteRoadRepair(int startTileId, int endTileId) => throw new System.NotSupportedException();
        void ExecuteSkidTrailPath(int startTileId, int endTileId, bool remove) => throw new System.NotSupportedException();
        void ExecuteDigCanal(int startTileId, int endTileId) => throw new System.NotSupportedException();
        void ExecuteBuyFleetVehicle(int depot, FleetVehicleType type) => throw new System.NotSupportedException();
        void ExecuteRepeatHaul(int truck, bool repeat) => throw new System.NotSupportedException();
        void ExecuteTimberHaul(TimberHaulOrder order) => throw new System.NotSupportedException();
        void ExecuteLandingCapacity(int tile, int capacity) => throw new System.NotSupportedException();
        void ExecutePlantInvestment(int tile, ForestIndustry type) => throw new System.NotSupportedException();
        void ExecutePlantRenovation(int tile) => throw new System.NotSupportedException();
        void ExecuteFleetService(int id, bool truck) => throw new System.NotSupportedException();
        void ExecuteDispatchFireTruck(int truck, int target) => throw new System.NotSupportedException();
        void ExecutePlaceDepot(int tileId) => throw new System.NotSupportedException();
        void ExecuteSendVehicle(int vehicleId, int tileId, int destination, bool truck) => throw new System.NotSupportedException();
        void ExecuteStackSite(int tileId, bool remove) => throw new System.NotSupportedException();
        void ExecuteSendHome(int vehicleId, bool truck) => throw new System.NotSupportedException();
        void ExecuteSpawnVehicle();
        void ExecuteSupplyIndustry(int tile, IndustrySupply cargo) => throw new System.NotSupportedException();
        void ExecuteTendPlantation(int from, int to) => throw new System.NotSupportedException();
        void ExecutePlaceSawmill(int tileId, ForestIndustry kind) {
            if (kind != ForestIndustry.EstateSawmill) throw new System.NotSupportedException();
            ExecutePlaceSawmill(tileId);
        }
        void ExecutePlaceSawmill(int tileId) => throw new System.NotSupportedException();
        void ExecuteDisturbance(DisturbanceTrigger kind, int tile) => throw new System.NotSupportedException();
        void ExecuteWeather(WeatherPreset preset,int intensity,int duration) => throw new System.NotSupportedException();
        void ExecutePlantForest(int tileId, ForestSpecies species);
        void ExecuteHarvestForest(int tileId);
        void ExecutePlantForestArea(int startTileId, int endTileId, ForestSpecies species);
        void ExecuteThinForestArea(int start, int end, int percent);
        void ExecuteHarvestForestArea(int startTileId, int endTileId);
    }
}
