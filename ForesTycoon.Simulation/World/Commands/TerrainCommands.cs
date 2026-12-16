namespace ForesTycoon
{
    sealed class EditElevationCommand : IWorldCommand
    {
        private readonly int nodeId;
        private readonly int delta;
        private readonly int radius;
        private readonly int strength;
        private readonly bool legacy;

        public EditElevationCommand(int nodeId, int delta, int radius, int strength, bool legacy = false)
        {
            this.nodeId = nodeId;
            this.delta = delta;
            this.radius = radius;
            this.strength = strength;
            this.legacy = legacy;
        }

        public void Execute(IWorldCommandTarget world)
        {
            if (legacy) world.ExecuteLegacyElevationEdit(nodeId, delta, radius, strength);
            else world.ExecuteElevationEdit(nodeId, delta, radius, strength);
        }
        public WorldCommandRecord ToRecord(ulong tick) =>
            new WorldCommandRecord(tick, WorldCommandKind.EditElevation, nodeId, delta, radius, strength, legacy);
    }

    sealed class RoadPathCommand : IWorldCommand
    {
        private readonly int startTileId;
        private readonly int endTileId;
        private readonly bool remove;
        private readonly RoadPaving surface;
        private readonly RoadBend bend;

        internal bool MeasureTraffic { get; init; }

        public RoadPathCommand(int startTileId, int endTileId, bool remove, RoadPaving surface = RoadPaving.Asphalt, RoadBend bend = RoadBend.Natural)
        {
            this.startTileId = startTileId;
            this.endTileId = endTileId;
            this.remove = remove;
            this.surface = surface;
            this.bend = bend;
        }

        public void Execute(IWorldCommandTarget world) => world.ExecuteRoadPath(startTileId, endTileId, remove, surface, bend);
        // D carries the bend; every stroke before the choice existed recorded 0, the natural one.
        public WorldCommandRecord ToRecord(ulong tick) =>
            new WorldCommandRecord(tick, WorldCommandKind.RoadPath, startTileId, endTileId, (int)surface, (int)bend, remove);
    }

    sealed class SkidTrailPathCommand : IWorldCommand
    {
        private readonly int startTileId;
        private readonly int endTileId;
        private readonly bool remove;

        public SkidTrailPathCommand(int startTileId, int endTileId, bool remove)
        {
            this.startTileId = startTileId;
            this.endTileId = endTileId;
            this.remove = remove;
        }

        public void Execute(IWorldCommandTarget world) => world.ExecuteSkidTrailPath(startTileId, endTileId, remove);
        public WorldCommandRecord ToRecord(ulong tick) =>
            new WorldCommandRecord(tick, WorldCommandKind.SkidTrailPath, startTileId, endTileId, 0, 0, remove);
    }

    sealed class RoadRepairCommand : IWorldCommand
    {
        private readonly int startTileId;
        private readonly int endTileId;

        public RoadRepairCommand(int startTileId, int endTileId)
        {
            this.startTileId = startTileId;
            this.endTileId = endTileId;
        }

        public void Execute(IWorldCommandTarget world) => world.ExecuteRoadRepair(startTileId, endTileId);
        public WorldCommandRecord ToRecord(ulong tick) =>
            new WorldCommandRecord(tick, WorldCommandKind.RoadRepair, startTileId, endTileId, 0, 0, false);
    }

    sealed record RoadMaintenanceCommand(int Start, int End, bool Enabled) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecuteRoadMaintenance(Start, End, Enabled);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RoadMaintenance, Start, End, 0, 0, Enabled);
    }

    sealed record DigCanalCommand(int Start, int End) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecuteDigCanal(Start, End);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.DigCanal, Start, End, 0, 0, false);
    }

    sealed class SpawnVehicleCommand : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecuteSpawnVehicle();
        public WorldCommandRecord ToRecord(ulong tick) =>
            new WorldCommandRecord(tick, WorldCommandKind.SpawnVehicle, 0, 0, 0, 0, false);
    }
}
