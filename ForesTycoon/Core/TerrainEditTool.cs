namespace ForesTycoon
{
    enum TerrainEditTool
    {
        Inspect,
        Raise,
        Lower,
        Road,
        RoadRemove,
        PlantForest,
        HarvestForest,
        PlaceSawmill,
        RoadRepair,
        SkidTrail,
        SkidTrailRemove,
        PlaceDepot,
        /// <summary>Picking the work site of the fleet vehicle chosen in the fleet window.</summary>
        SendVehicle,
        PlaceStack,
        RemoveStack,
        ThinForest,
        TendPlantation,
        RoadMaintenance,
        Compartment,
        TimberHaul,
        /// <summary>Dragging a canal: the bed only falls along the stroke, so water follows it.</summary>
        Canal,
        RailTrack,
        RailStation,
        /// <summary>Placing a forestry office: 2×2 by a road.</summary>
        PlaceForestryOffice,
        /// <summary>Dragging a rectangle to demolish what the filter allows, at once.</summary>
        Bulldoze,
        PassingPlace,
        /// <summary>Placing a parking lot: 2×2 beside a hall and a road.</summary>
        PlaceParking,
        /// <summary>Placing a high seat, a feeder or a salt lick on a treeless tile.</summary>
        PlaceGameFixture
    }
}
