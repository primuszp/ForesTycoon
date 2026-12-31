namespace ForesTycoon
{
    interface IWorldInteractionTarget
    {
        bool TryQueueCompartment(int tile, TerrainEditTool tool, ForestSpecies species, int percent) => false;
        /// <summary>The registered compartment a forestry click on this tile would take, or null.</summary>
        int[] CompartmentTiles(int tile) => null;
        void QueuePlantInvestment(int tile, ForestIndustry type, int front = 0) => throw new System.NotSupportedException();
        /// <summary>The tile a plant put down here takes, so that its receiving lane fits.</summary>
        int PlantSite(int tile, int side) => tile;
        void QueuePlaceIndustry(int tile, ForestIndustry kind, int front = 0) => throw new System.NotSupportedException();
        void QueueTendPlantation(int from, int to) => throw new System.NotSupportedException();
        void QueuePlaceDepot(int tileId, int front = 0) => throw new System.NotSupportedException();
        void QueuePlaceParking(int tileId, int front = 0) => throw new System.NotSupportedException();
        /// <summary>The next side with a road, 1 to 4, that a building here can face.</summary>
        int NextFront(int tile, int side, int front) => front;
        /// <summary>The next side, 1 to 4, that a plant put down here can face.</summary>
        int NextPlantFront(int tile, int side, int front) => front;
        void QueuePlaceForestryOffice(int tileId, int front = 0) => throw new System.NotSupportedException();
        void QueueBulldoze(int start, int end, BulldozeFilter filter) => throw new System.NotSupportedException();
        BulldozePlan PlanBulldoze(int start, int end, BulldozeFilter filter) => null;
        void QueueLandingSiding(int tile) => throw new System.NotSupportedException();
        void QueueGameFixture(int tile, ForesTycoon.Rules.GameFixture kind, int front) => throw new System.NotSupportedException();
        void QueueStackSite(int tileId, bool remove) => throw new System.NotSupportedException();
        ulong NavigationVersion { get; }
        int RoadPreviewCount { get; }
        int HoveredTileId { get; }
        int SelectedNodeId { get; }
        void QueueElevationEdit(int nodeId, int delta, int radius, int strength);
        void QueueRoadPath(int startTileId, int endTileId, bool remove, RoadPaving surface, RoadBend bend);
        /// <summary>The bend the first step from <paramref name="start"/> to <paramref name="next"/> asks for.</summary>
        RoadBend BendToward(int start, int next) => RoadBend.Natural;
        /// <summary>The explicit bend <paramref name="bend"/> takes between the two tiles (Natural resolved).</summary>
        RoadBend ResolveBend(int start, int end, RoadBend bend) => bend == RoadBend.Natural ? RoadBend.UFirst : bend;
        void QueuePassingPlace(int start, int end, bool remove) => throw new System.NotSupportedException();
        void SetPassingPlacePreview(int start, int end, bool remove) { }
        void QueueRoadMaintenance(int start, int end, bool enabled) => throw new System.NotSupportedException();
        void SetMaintenancePreview(int start, int end) { }
        void QueueRoadRepair(int startTileId, int endTileId) => throw new System.NotSupportedException();
        void SetRoadRepairPreview(int startTileId, int endTileId) { }
        void QueueSkidTrailPath(int startTileId, int endTileId, bool remove) => throw new System.NotSupportedException();
        void QueueDigCanal(int startTileId, int endTileId) => throw new System.NotSupportedException();
        void SetSkidTrailPreview(int startTileId, int endTileId, bool remove) { }
        void SetCanalPreview(int startTileId, int endTileId) { }
        void QueuePlantForest(int tileId, ForestSpecies species);
        void QueueHarvestForest(int tileId);
        void QueuePlantForestArea(int startTileId, int endTileId, ForestSpecies species);
        void QueueThinForestArea(int start, int end, int percent);
        void QueueHarvestForestArea(int startTileId, int endTileId);
        void SetForestryPreview(int startTileId, int endTileId, bool removal);
        void ClearForestryPreview();
        void SetRoadPreview(int startTileId, int endTileId, bool remove, RoadBend bend, RoadPaving surface);
        void ClearRoadPreview();
    }
}
