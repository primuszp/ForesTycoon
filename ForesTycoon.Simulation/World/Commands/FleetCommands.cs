namespace ForesTycoon
{
    enum FleetVehicleType { Processor, Forwarder, Truck, FireTruck, Train, Skidder }

    sealed record BuyFleetVehicleCommand(int Depot, FleetVehicleType Type) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.BuyFleetVehicle, Depot, (int)Type, 0, 0, false);
    }

    /// <summary>Sends a fire truck to a burning tile; B holds the target + 1 so that 0 means the nearest fire.</summary>
    sealed record DispatchFireTruckCommand(int Truck, int Target) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.DispatchFireTruck, Truck, Target + 1, 0, 0, false);
    }

    sealed record ScheduleFleetServiceCommand(int Id, bool Truck) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.ScheduleFleetService, Id, 0, 0, 0, Truck);
    }

    sealed record RepeatHaulCommand(int Truck, bool Repeat, bool Machine = false) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RepeatHaul, Truck, Machine ? 1 : 0, 0, 0, Repeat);
    }

    sealed record LandingCapacityCommand(int Tile, int Capacity) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SetLandingCapacity, Tile, Capacity, 0, 0, false);
    }

    sealed record BuildIndustrialPlantCommand(int Tile, ForestIndustry Industry) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.BuildIndustrialPlant, Tile, (int)Industry, 0, 0, false);
    }
    sealed record RenovateIndustrialPlantCommand(int Tile) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.RenovateIndustrialPlant, Tile, 0, 0, 0, false);
    }

    /// <summary><c>front</c>: the side of the gates, 1 to 4; 0 faces the longest road.</summary>
    sealed class PlaceDepotCommand(int tile, int front = 0) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PlaceDepot, tile, front, 0, 0, false);
    }

    /// <summary>Adds four places beside a hall.</summary>
    sealed class PlaceParkingCommand(int tile, int front = 0) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.PlaceParking, tile, front, 0, 0, false);
    }

    /// <summary>
    /// Gives a fleet vehicle its order. Processor: <c>tile</c> is in the site to fell. Forwarder and truck (Flag set for
    /// a truck): <c>tile</c> is the source stack and <c>destination</c> the tile (stack site or sawmill) to carry it to.
    /// </summary>
    sealed class SendVehicleCommand(int vehicleId, int tile, int destination, bool truck) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SendVehicle, vehicleId, tile, destination + 1, 0, truck);
    }

    /// <summary>Marks (Flag false) or removes (Flag true) a stack site.</summary>
    sealed class StackSiteCommand(int tile, bool remove) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.StackSite, tile, 0, 0, 0, remove);
    }

    sealed class SendHomeCommand(int vehicleId, bool truck) : IWorldCommand
    {
        public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.SendHome, vehicleId, 0, 0, 0, truck);
    }
}
