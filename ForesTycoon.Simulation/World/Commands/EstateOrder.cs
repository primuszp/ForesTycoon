using System;

namespace ForesTycoon;

/// <summary>An order of another estate than the player's.</summary>
internal sealed record EstateOrder(IWorldCommand Order, int Estate) : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => Order.ToRecord(tick) with { Estate = Estate };
}

partial class SimulationWorld
{
    /// <summary>The one gate between estates: why the acting one may not give this order, or null.</summary>
    private string ForeignOrder(IWorldCommand command, WorldCommandRecord order)
    {
        var l = Logistics;
        if (l == null || l.Estates.Count == 1) return null;
        int me = l.Acting.Number;
        bool Place(int tile) => (l.StackAt(tile)?.Estate ?? l.DepotAt(tile)?.Estate ?? (l.MillAt(tile) is { Works: not null } plant ? (int?)plant.Estate : null) ?? l.SiteAt(tile)?.Estate ?? me) != me;
        bool Unit(int id, bool truck) => ((truck ? l.Trucks.Find(t => t.Id == id)?.Estate : l.Machines.Find(m => m.Id == id)?.Estate) ?? me) != me;
        bool foreign = command is TimberHaulOrder haul
            ? haul.Carrier != FleetVehicleType.Train && Unit(haul.CarrierId, haul.Carrier == FleetVehicleType.Truck) || Unit(haul.ProcessorId, false) || Place(haul.MillTile) ||
                l.Stacks.Exists(s => s.Id == haul.StackId && s.Estate != me) || haul.AdditionalTrucks != null && Array.Exists(haul.AdditionalTrucks, id => Unit(id, true))
            : order.Kind switch {
                WorldCommandKind.SendVehicle => Unit(order.A, order.Flag) || Place(order.B) || order.C > 0 && Place(order.C - 1),
                WorldCommandKind.SendHome or WorldCommandKind.ScheduleFleetService => Unit(order.A, order.Flag),
                WorldCommandKind.RepeatHaul => Unit(order.A, order.B != 1),
                WorldCommandKind.BuyFleetVehicle or WorldCommandKind.SupplyIndustry or WorldCommandKind.RenovateIndustrialPlant or WorldCommandKind.StackSite or WorldCommandKind.DispatchCrew or
                    WorldCommandKind.SetLandingCapacity or WorldCommandKind.BuildLandingLoader or WorldCommandKind.BuildLandingSiding => Place(order.A),
                WorldCommandKind.Bulldoze => map.IsValidTileId(order.A) && map.IsValidTileId(order.B) && Array.Exists(AreaTiles(order.A, order.B), Place),
                _ => false };
        if (foreign) return "Ez egy másik erdészeté.";
        // shortcut: foresters, compartments, game, railways and fire engines have no owner yet, so only the player has them; give them one when a rival is to use them.
        return me != 0 && (order.Kind is WorldCommandKind.PlaceForestryOffice or WorldCommandKind.HireForester or WorldCommandKind.DefineCompartment or WorldCommandKind.CompartmentOrder or
            WorldCommandKind.RequestSurvey or WorldCommandKind.PlaceGameFixture or WorldCommandKind.RailBuild or WorldCommandKind.RailService or WorldCommandKind.DispatchFireTruck ||
            order.Kind == WorldCommandKind.BuyFleetVehicle && (FleetVehicleType)order.B == FleetVehicleType.FireTruck)
            ? "Ezt egyelőre csak a saját birtokod használhatja." : null;
    }
}
