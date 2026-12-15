using System;

namespace ForesTycoon
{
    /// <summary>
    /// Testable translation from user intent to world commands. Window-system input,
    /// camera gestures and UI capture are handled by the desktop input layer.
    /// </summary>
    sealed class WorldInteractionController
    {
        private readonly IWorldInteractionTarget world;
        private int roadDragStartTileId = -1;
        private int forestryDragStartTileId = -1;
        private int[] hoverScope;
        private int brushSize = 1;
        private int brushStrength = 1;
        private bool tracingCompartment;

        public WorldInteractionController(IWorldInteractionTarget world)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
        }

        public TerrainEditTool ActiveTool { get; private set; } = TerrainEditTool.Inspect;
        public int BrushSize
        {
            get => brushSize;
            set => brushSize = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        public int BrushStrength
        {
            get => brushStrength;
            set => brushStrength = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }
        internal Action<int, int> PreviewAccess { get; set; }
        public bool RemoveMaintenance { get; set; }
        public bool IsRoadDragging => roadDragStartTileId >= 0;
        public int RoadDragStartTileId => roadDragStartTileId;
        public bool IsForestryDragging => forestryDragStartTileId >= 0;
        public bool IsRoadRemoval { get; private set; }
        public bool BuildOwnedPlant { get; set; }
        public ForestIndustry Industry { get; set; } = ForestIndustry.Sawmill;
        public int ThinningPercent { get; set; } = 30;
        public ForestSpecies PlantingSpecies { get; set; } = ForestSpecies.Spruce;
        /// <summary>The tile clicked while the send tool is active (the viewport turns it into a work order).</summary>
        public Action<int> TargetPicked { get; set; }
        public Action<int> HaulStopPicked { get; set; }
        public Action<int, bool> CompartmentPoint { get; set; }
        public Action CompartmentReleased { get; set; }
        public Func<int, int, int, bool> PreviewThinning { get; set; }
        /// <summary>Surface the road tool lays.</summary>
        public RoadPaving RoadSurface { get; set; } = RoadPaving.Macadam;

        public static bool IsRoadTool(TerrainEditTool tool) =>
            tool == TerrainEditTool.Road || tool == TerrainEditTool.RoadRemove || tool == TerrainEditTool.RoadRepair || tool == TerrainEditTool.RoadMaintenance || tool == TerrainEditTool.Canal || IsSkidTrailTool(tool);

        /// <summary>Skid trails are dragged like roads: from the road into the felling.</summary>
        public static bool IsSkidTrailTool(TerrainEditTool tool) =>
            tool == TerrainEditTool.SkidTrail || tool == TerrainEditTool.SkidTrailRemove;

        public static bool IsForestryTool(TerrainEditTool tool) =>
            tool is TerrainEditTool.PlantForest or TerrainEditTool.HarvestForest or TerrainEditTool.ThinForest or TerrainEditTool.TendPlantation;

        public void SelectTool(TerrainEditTool tool)
        {
            CancelGesture();
            ActiveTool = tool;
        }

        public void BeginPrimaryGesture()
        {
            if (world.HoveredTileId < 0) return;
            if (ActiveTool == TerrainEditTool.Compartment) {
                tracingCompartment = true;
                CompartmentPoint?.Invoke(world.HoveredTileId, true);
                return;
            }

            if (IsForestryTool(ActiveTool))
            {
                forestryDragStartTileId = world.HoveredTileId;
                world.SetForestryPreview(forestryDragStartTileId, forestryDragStartTileId,
                    ActiveTool is TerrainEditTool.HarvestForest or TerrainEditTool.ThinForest);
                return;
            }

            if (!IsRoadTool(ActiveTool)) return;
            roadDragStartTileId = world.HoveredTileId;
            IsRoadRemoval = ActiveTool == TerrainEditTool.RoadRemove;
        }

        public void UpdateGesture()
        {
            if (tracingCompartment && world.HoveredTileId >= 0)
                CompartmentPoint?.Invoke(world.HoveredTileId, false);
            if (IsForestryDragging && world.HoveredTileId >= 0)
            {
                world.SetForestryPreview(forestryDragStartTileId, world.HoveredTileId,
                    ActiveTool is TerrainEditTool.HarvestForest or TerrainEditTool.ThinForest);
                return;
            }
            if (IsForestryTool(ActiveTool) && !IsForestryDragging) { HoverScope(); return; }

            if (!IsRoadDragging) return;
            if (ActiveTool == TerrainEditTool.RoadMaintenance) world.SetMaintenancePreview(roadDragStartTileId, world.HoveredTileId);
            else if (ActiveTool == TerrainEditTool.RoadRepair) world.SetRoadRepairPreview(roadDragStartTileId, world.HoveredTileId);
            else if (ActiveTool == TerrainEditTool.Canal) world.SetCanalPreview(roadDragStartTileId, world.HoveredTileId);
            else if (IsSkidTrailTool(ActiveTool))
                world.SetSkidTrailPreview(roadDragStartTileId, world.HoveredTileId, ActiveTool == TerrainEditTool.SkidTrailRemove);
            else world.SetRoadPreview(roadDragStartTileId, world.HoveredTileId, IsRoadRemoval);
        }

        // Before the click, the whole compartment a click would take lights up, like a drag preview does.
        private void HoverScope()
        {
            int tile = world.HoveredTileId;
            int[] scope = tile >= 0 ? world.CompartmentTiles(tile) : null;
            if (scope == hoverScope) return;
            hoverScope = scope;
            if (scope == null) world.ClearForestryPreview();
            else world.SetForestryPreview(tile, tile, ActiveTool is TerrainEditTool.HarvestForest or TerrainEditTool.ThinForest);
        }

        /// <returns>True when the active world-edit tool consumed the release.</returns>
        public bool EndPrimaryGesture(bool hasHoveredNode)
        {
            if (ActiveTool == TerrainEditTool.Compartment) {
                if (tracingCompartment) CompartmentReleased?.Invoke();
                tracingCompartment = false; return true;
            }
            if (ActiveTool == TerrainEditTool.PlaceSawmill) {
                if (world.HoveredTileId >= 0) {
                    if (BuildOwnedPlant && Industry != ForestIndustry.EstateSawmill) world.QueuePlantInvestment(world.HoveredTileId, Industry);
                    else world.QueuePlaceIndustry(world.HoveredTileId, Industry);
                }
                return true;
            }
            if(ActiveTool==TerrainEditTool.PlaceDepot){if(world.HoveredTileId>=0)world.QueuePlaceDepot(world.HoveredTileId);return true;}
            if(ActiveTool==TerrainEditTool.SendVehicle){if(world.HoveredTileId>=0)TargetPicked?.Invoke(world.HoveredTileId);return true;}
            if (ActiveTool == TerrainEditTool.TimberHaul) {
                HaulStopPicked?.Invoke(world.HoveredTileId);
                return true;
            }
            if(ActiveTool is TerrainEditTool.PlaceStack or TerrainEditTool.RemoveStack){if(world.HoveredTileId>=0)world.QueueStackSite(world.HoveredTileId,ActiveTool==TerrainEditTool.RemoveStack);return true;}
            if (IsRoadTool(ActiveTool))
            {
                int endTileId = world.HoveredTileId;
                if (IsRoadDragging && endTileId >= 0)
                {
                    if (ActiveTool == TerrainEditTool.RoadMaintenance) world.QueueRoadMaintenance(roadDragStartTileId, endTileId, !RemoveMaintenance);
                    else if (ActiveTool == TerrainEditTool.RoadRepair) world.QueueRoadRepair(roadDragStartTileId, endTileId);
                    else if (ActiveTool == TerrainEditTool.Canal) world.QueueDigCanal(roadDragStartTileId, endTileId);
                    else if (IsSkidTrailTool(ActiveTool))
                        world.QueueSkidTrailPath(roadDragStartTileId, endTileId, ActiveTool == TerrainEditTool.SkidTrailRemove);
                    else if (IsRoadRemoval) world.QueueRoadPath(roadDragStartTileId, endTileId, true);
                    else if (PreviewAccess != null) PreviewAccess(roadDragStartTileId, endTileId);
                    else world.QueueRoadPath(roadDragStartTileId, endTileId, false, RoadSurface);
                }
                CancelGesture();
                return true;
            }

            if (ActiveTool == TerrainEditTool.Raise || ActiveTool == TerrainEditTool.Lower)
            {
                if (hasHoveredNode && world.SelectedNodeId >= 0)
                {
                    int delta = ActiveTool == TerrainEditTool.Raise ? 1 : -1;
                    world.QueueElevationEdit(world.SelectedNodeId, delta,
                        BrushSize - 1, BrushStrength);
                }
                return true;
            }

            if (IsForestryTool(ActiveTool))
            {
                // A click targets the registered compartment, a drag stays an explicit rectangle.
                int startTileId = IsForestryDragging ? forestryDragStartTileId : world.HoveredTileId;
                int endTileId = world.HoveredTileId;

                if (startTileId >= 0 && endTileId >= 0)
                {
                    if (ActiveTool == TerrainEditTool.ThinForest && PreviewThinning?.Invoke(startTileId, endTileId, ThinningPercent) == true) {
                        CancelGesture(); return true;
                    }
                    if (startTileId == endTileId && world.TryQueueCompartment(endTileId, ActiveTool, PlantingSpecies, ThinningPercent)) {
                        CancelGesture(); return true;
                    }
                    if (ActiveTool == TerrainEditTool.PlantForest)
                    {
                        if (startTileId == endTileId) world.QueuePlantForest(endTileId, PlantingSpecies);
                        else world.QueuePlantForestArea(startTileId, endTileId, PlantingSpecies);
                    }
                    else if (ActiveTool == TerrainEditTool.TendPlantation)
                        world.QueueTendPlantation(startTileId, endTileId);
                    else if (ActiveTool == TerrainEditTool.ThinForest)
                        world.QueueThinForestArea(startTileId, endTileId, ThinningPercent);
                    else
                    {
                        if (startTileId == endTileId) world.QueueHarvestForest(endTileId);
                        else world.QueueHarvestForestArea(startTileId, endTileId);
                    }
                }

                CancelGesture();
                return true;
            }

            return false;
        }

        public void CancelGesture()
        {
            tracingCompartment = false;
            world.ClearRoadPreview();
            world.ClearForestryPreview();
            hoverScope = null;
            roadDragStartTileId = -1;
            forestryDragStartTileId = -1;
            IsRoadRemoval = false;
        }
    }
}
