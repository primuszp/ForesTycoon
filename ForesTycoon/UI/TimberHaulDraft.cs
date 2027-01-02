namespace ForesTycoon;

internal enum HaulStop { Compartment, Stack, Mill, Review }

internal sealed class TimberHaulDraft
{
    internal TimberHaulOrder Order { get; private set; }
    private bool carrierChosen;
    private (FleetVehicleType Type, int Id) defaultCarrier;
    internal bool FromRailway { get; private set; }
    // A rail line already supplies both stops. A direct run skips the compartment.
    internal (int Current, int Count) Step => FromRailway ? (Next == HaulStop.Compartment ? 1 : 2, 2)
        : Order.Direct ? ((int)Next, 3) : ((int)Next + 1, 4);
    internal HaulStop Next => !Order.Direct && Order.Compartment <= 0 ? HaulStop.Compartment : Order.StackId <= 0 ? HaulStop.Stack :
        Order.MillTile < 0 ? HaulStop.Mill : HaulStop.Review;

    internal void Begin(ForestryLogistics logistics, RailLine line = null)
    {
        carrierChosen = FromRailway = line != null;
        var processor = logistics.OwnMachines.Find(m => m.Kind == ForestMachineKind.Harvester && !m.Working && !m.Upkeep.ServiceBooked)
            ?? logistics.OwnMachines.Find(m => m.Kind == ForestMachineKind.Harvester);
        if (line != null) {
            int stack = logistics.StackAt(line.From).Id;
            Order = new(0, stack, line.To, processor?.Id ?? -1, FleetVehicleType.Train, stack);
            return;
        }
        var truck = logistics.OwnTrucks.Find(t => t.Phase == TruckPhase.Parked && !t.Upkeep.ServiceBooked);
        var forwarder = logistics.OwnMachines.Find(m => m is { Kind: ForestMachineKind.Forwarder, Skidder: false } && !m.Working && !m.Upkeep.ServiceBooked)
            ?? logistics.OwnMachines.Find(m => m is { Kind: ForestMachineKind.Forwarder, Skidder: false });
        if (truck == null && forwarder == null && logistics.OwnTrucks.Count > 0) truck = logistics.OwnTrucks[0];
        // Zero is reserved for an explicitly selected direct order.
        Order = new(-1,0,-1,processor?.Id ?? -1, truck != null ? FleetVehicleType.Truck : FleetVehicleType.Forwarder,
            truck?.Id ?? forwarder?.Id ?? -1);
        defaultCarrier = (Order.Carrier, Order.CarrierId);
    }

    internal void BeginDirect(ForestryLogistics logistics)
    {
        Begin(logistics);
        carrierChosen = true;
        var truck = logistics.OwnTrucks.Find(t => t.Phase == TruckPhase.Parked && !t.Upkeep.ServiceBooked);
        Order = new(0, 0, -1, -1, FleetVehicleType.Truck, truck?.Id ?? -1) { Repeat = true };
    }

    internal void SetRepeat(bool repeat) => Order = Order with { Repeat = repeat };
    internal void ToggleExtra(int id)
    {
        if (id == Order.CarrierId) return;
        var selected = new System.Collections.Generic.SortedSet<int>(Order.AdditionalTrucks ?? []);
        if (!selected.Add(id)) selected.Remove(id);
        Order = Order with { AdditionalTrucks = selected.Count == 0 ? null : [.. selected] };
    }

    internal void SelectProcessor(int id) => Order = Order with { ProcessorId = id };
    internal void Open(TimberHaulOrder active)
    {
        FromRailway = false;
        carrierChosen = true;
        Order = active;
    }
    internal void SelectCarrier(FleetVehicleType kind, int id)
    {
        carrierChosen = true;
        Order = Order with { Carrier = kind, CarrierId = id, AdditionalTrucks = null,
            Repeat = kind == FleetVehicleType.Truck ? Order.Repeat : null };
    }

    internal TimberHaulOrder ToMill(ForestryLogistics logistics, Sawmill mill)
    {
        var proposed = Order with { MillTile = mill.TileId };
        if (carrierChosen) return proposed;
        // Reuse a shuttle already serving these exact stops before diverting another machine.
        if (logistics.Railways.Exists(r => r.Running && r.To == mill.TileId && logistics.StackAt(r.From)?.Id == Order.StackId))
            return proposed with { Carrier = FleetVehicleType.Train, CarrierId = Order.StackId };
        foreach (var t in logistics.OwnTrucks)
            if (logistics.TruckOnHaul(t, Order.StackId, mill.TileId))
                return proposed with { Carrier = FleetVehicleType.Truck, CarrierId = t.Id };
        foreach (var m in logistics.OwnMachines)
            if (m.Kind == ForestMachineKind.Forwarder && m.Source?.Id == Order.StackId && logistics.MillAt(m.Destination) == mill && !m.HomeRequested)
                return proposed with { Carrier = FleetVehicleType.Forwarder, CarrierId = m.Id };
        return proposed;
    }

    internal string Pick(ForestryLogistics logistics, int tile)
    {
        switch (Next) {
            case HaulStop.Compartment:
                if (logistics.CompartmentAt(tile) is not {} parcel) return "Kattints egy bejegyzett erdőrészlet belsejére.";
                if (!HasWorkArea(logistics,parcel))
                    return "Ebben a részletben előbb jelölj ki gyérítést vagy kitermelést.";
                Order = Order with { Compartment = parcel.Number };
                break;
            case HaulStop.Stack:
                if (logistics.StackAt(tile) is not {} stack) return "Kattints a faanyagot fogadó sarangra.";
                Order = Order with { StackId = stack.Id };
                break;
            case HaulStop.Mill:
                if (Order.Direct && logistics.StackAt(tile) is {} target) {
                    if (target.Id == Order.StackId) return "Válassz másik sarangot.";
                    Order = Order with { MillTile = tile };
                    break;
                }
                if (logistics.MillAt(tile) is not {} mill) return "Kattints a fogadóüzem területére.";
                if (!mill.AcceptsWood) return ForestryLogistics.WoodRejected;
                Order = ToMill(logistics,mill);
                break;
        }
        return null;
    }

    internal static bool HasWorkArea(ForestryLogistics logistics, ForestCompartment parcel) => parcel != null &&
        logistics.OwnSites.Exists(site => site.CompartmentNumber == parcel.Number ||
            System.Array.Exists(site.Tiles, t => logistics.CompartmentAt(t) == parcel));

    internal void Back()
    {
        Order = Next switch {
            HaulStop.Review when FromRailway => Order with { Compartment = 0 },
            HaulStop.Review when !carrierChosen => Order with {
                MillTile = -1, Carrier = defaultCarrier.Type, CarrierId = defaultCarrier.Id
            },
            HaulStop.Review => Order with { MillTile = -1 },
            HaulStop.Mill => Order with { StackId = 0 },
            _ => Order with { Compartment = -1 }
        };
    }
}
