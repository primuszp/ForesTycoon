using System.Collections.Generic;

namespace ForesTycoon;

/// <summary>Read buffer for one published forestry inventory. A separate buffer is filled while a tick yields.</summary>
internal sealed class TimberInventory
{
    internal readonly Dictionary<HarvestSite, float> Sites = new();
    internal readonly Dictionary<int, CutLog[]> Pieces = new();
    internal readonly Dictionary<int, float> Stacks = new();
    internal readonly Dictionary<int, TruckLoad> Trucks = new();
    internal readonly Dictionary<int, MillTimber> Mills = new();
    internal float Remaining;
    internal void Clear()
    {
        Sites.Clear(); Stacks.Clear(); Pieces.Clear(); Trucks.Clear(); Mills.Clear();
        Remaining = 0;
    }
}

internal readonly record struct TruckLoad(float Amount, float Fill, IndustryFreight Freight = null, bool Blocked = false)
{
    internal float Volume => Freight == null ? Amount : 0;
    internal VehicleTransportState State { get; init; }
    internal float BatchFill { get; init; }
    internal float Diameter { get; init; }
    internal float Capacity { get; init; }
    internal float SiteVolume { get; init; }
    internal int Site { get; init; }
    /// <summary>It unloads for a plant beside the road, on a heap of its own until it leaves; with a receiving lane on the plant's pile itself.</summary>
    internal bool Yard { get; init; }
    internal bool Intake { get; init; }
    /// <summary>The truck loads with its own crane, or the loader of the landing or plant serves it; freight carriers have neither.</summary>
    internal bool Crane { get; init; }
    internal bool Loader { get; init; }
    internal TruckKind Kind { get; init; }
    /// <summary>The fixed crane that serves it, world units; null beside a loader that drives.</summary>
    internal OpenTK.Mathematics.Vector2? Pedestal { get; init; }

    // Freeze the crane's endpoints and its clock with the cargo, including partial loads.
    internal static TruckLoad Capture(Vehicle v, ForestryLogistics logistics = null)
    {
        var truck = v.FleetOwner;
        bool loading = v.TransportState == VehicleTransportState.Loading;
        float batch = loading && v.LocalCargo ? 1 : v.CargoFill;
        if (v.LocalCargo && loading && truck?.Source != null) {
            float available = logistics?.AvailableFor(truck) ?? truck.Source.Volume;
            float limit = truck.PlannedLoad > 0 ? truck.PlannedLoad : v.CargoCapacity;
            batch = System.Math.Min(limit, v.CargoAmount + available) / v.CargoCapacity;
        }
        if (v.TransportState == VehicleTransportState.Unloading) batch = System.Math.Max(batch, v.UnloadFill);
        var plant = !loading && truck is { Target: null } ? logistics?.MillAt(truck.Destination) : null;
        bool intake = plant?.Lane != null;
        return new(v.CargoAmount, v.VisualCargoFill, v.Freight, v.RouteBlocked) {
            State = v.TransportState, BatchFill = batch, Diameter = v.LogDiameter,
            Capacity = v.CargoCapacity, SiteVolume = intake ? (float)plant.Stock : (loading ? truck?.Source : truck?.Target)?.Volume ?? 0,
            Site = loading
                ? truck?.Source?.Tile ?? (v.SourceTiles is { Length: > 0 } ? v.SourceTiles[0] : v.Route[0])
                : truck?.Destination ?? (v.SawmillTileId >= 0 ? v.SawmillTileId : v.Route[^1]),
            Kind = truck?.Kind ?? default, Yard = !loading && truck?.Target == null && !intake, Intake = intake, Pedestal = intake ? logistics.Pedestal(plant) : null, Crane = truck is { Craneless: false }, Loader = truck is { Craneless: true } && logistics?.AwaitsLoader(truck) != true
        };
    }
}
internal readonly record struct MillTimber(double Received, double Stock, double Processed, double Output = 0, long Shipped = 0,
    int Labour = 0, int Kaolin = 0, int Chemicals = 0, int Coal = 0, IndustryAccounts Accounts = null, double YearReceived = 0)
{
    internal int SupplyLevel(IndustrySupply cargo) => cargo switch {
        IndustrySupply.Labour => Labour, IndustrySupply.Kaolin => Kaolin, IndustrySupply.Chemicals => Chemicals, IndustrySupply.Coal => Coal,
        _ => throw new System.ArgumentOutOfRangeException(nameof(cargo))
    };
}
