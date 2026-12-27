namespace ForesTycoon
{
    sealed class EditElevationCommand(int nodeId, int delta, int radius, int strength) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) =>
            new(tick, WorldCommandKind.EditElevation, nodeId, delta, radius, strength, false);
    }

    sealed class RoadPathCommand(int startTileId, int endTileId, bool remove, RoadPaving surface = RoadPaving.Asphalt, RoadBend bend = RoadBend.Natural) : IWorldCommand
    {
        internal bool MeasureTraffic { get; init; }
        public WorldCommandRecord ToRecord(ulong tick) =>
            new(tick, WorldCommandKind.RoadPath, startTileId, endTileId, (int)surface, (int)bend, remove);
    }

    sealed class SkidTrailPathCommand(int startTileId, int endTileId, bool remove) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) =>
            new(tick, WorldCommandKind.SkidTrailPath, startTileId, endTileId, 0, 0, remove);
    }

    sealed class RoadRepairCommand(int startTileId, int endTileId) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) =>
            new(tick, WorldCommandKind.RoadRepair, startTileId, endTileId, 0, 0, false);
    }

    sealed record PassingPlaceCommand(int Start, int End, bool Remove) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PassingPlace, Start, End, 0, 0, Remove);
    }

    sealed record RoadMaintenanceCommand(int Start, int End, bool Enabled) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RoadMaintenance, Start, End, 0, 0, Enabled);
    }

    sealed record DigCanalCommand(int Start, int End) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.DigCanal, Start, End, 0, 0, false);
    }

    sealed class SpawnVehicleCommand : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) =>
            new(tick, WorldCommandKind.SpawnVehicle, 0, 0, 0, 0, false);
    }
}
