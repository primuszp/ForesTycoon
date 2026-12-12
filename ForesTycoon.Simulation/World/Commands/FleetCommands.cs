namespace ForesTycoon
{
    enum FleetVehicleType { Processor, Forwarder, Truck, FireTruck, Train }

    sealed record BuyFleetVehicleCommand(int Depot, FleetVehicleType Type) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecuteBuyFleetVehicle(Depot, Type);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.BuyFleetVehicle, Depot, (int)Type, 0, 0, false);
    }

    /// <summary>Sends a fire truck to a burning tile; B holds the target + 1 so that 0 means the nearest fire.</summary>
    sealed record DispatchFireTruckCommand(int Truck, int Target) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecuteDispatchFireTruck(Truck, Target);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.DispatchFireTruck, Truck, Target + 1, 0, 0, false);
    }

    sealed record ScheduleFleetServiceCommand(int Id, bool Truck) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecuteFleetService(Id, Truck);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.ScheduleFleetService, Id, 0, 0, 0, Truck);
    }

    sealed record RepeatHaulCommand(int Truck, bool Repeat) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecuteRepeatHaul(Truck, Repeat);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RepeatHaul, Truck, 0, 0, 0, Repeat);
    }

    sealed record LandingCapacityCommand(int Tile, int Capacity) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecuteLandingCapacity(Tile, Capacity);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SetLandingCapacity, Tile, Capacity, 0, 0, false);
    }

    sealed record BuildIndustrialPlantCommand(int Tile, ForestIndustry Industry) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecutePlantInvestment(Tile, Industry);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.BuildIndustrialPlant, Tile, (int)Industry, 0, 0, false);
    }
    sealed record RenovateIndustrialPlantCommand(int Tile) : IWorldCommand
    {
        public void Execute(IWorldCommandTarget world) => world.ExecutePlantRenovation(Tile);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RenovateIndustrialPlant, Tile, 0, 0, 0, false);
    }

    sealed class PlaceDepotCommand : IWorldCommand
    {
        private readonly int tile;
        internal PlaceDepotCommand(int tile) { this.tile = tile; }
        public void Execute(IWorldCommandTarget world) => world.ExecutePlaceDepot(tile);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PlaceDepot, tile, 0, 0, 0, false);
    }

    /// <summary>
    /// Gives a fleet vehicle its order. Processor: <c>tile</c> is in the site to fell. Forwarder and truck (Flag set for
    /// a truck): <c>tile</c> is the source stack and <c>destination</c> the tile (stack site or sawmill) to carry it to.
    /// </summary>
    sealed class SendVehicleCommand : IWorldCommand
    {
        private readonly int vehicleId, tile, destination;
        private readonly bool truck;
        internal SendVehicleCommand(int vehicleId, int tile, int destination, bool truck)
        { this.vehicleId = vehicleId; this.tile = tile; this.destination = destination; this.truck = truck; }
        public void Execute(IWorldCommandTarget world) => world.ExecuteSendVehicle(vehicleId, tile, destination, truck);
        // C holds destination + 1 so that 0 means "none".
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SendVehicle, vehicleId, tile, destination + 1, 0, truck);
    }

    /// <summary>Marks (Flag false) or removes (Flag true) a stack site.</summary>
    sealed class StackSiteCommand : IWorldCommand
    {
        private readonly int tile;
        private readonly bool remove;
        internal StackSiteCommand(int tile, bool remove) { this.tile = tile; this.remove = remove; }
        public void Execute(IWorldCommandTarget world) => world.ExecuteStackSite(tile, remove);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.StackSite, tile, 0, 0, 0, remove);
    }

    sealed class SendHomeCommand : IWorldCommand
    {
        private readonly int vehicleId;
        private readonly bool truck;
        internal SendHomeCommand(int vehicleId, bool truck) { this.vehicleId = vehicleId; this.truck = truck; }
        public void Execute(IWorldCommandTarget world) => world.ExecuteSendHome(vehicleId, truck);
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SendHome, vehicleId, 0, 0, 0, truck);
    }
}
