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
}
internal readonly record struct MillTimber(double Received, double Stock, double Processed, double Output = 0, long Shipped = 0,
    int Labour = 0, int Kaolin = 0, int Chemicals = 0, int Coal = 0, IndustryAccounts Accounts = null, double YearReceived = 0)
{
    internal int SupplyLevel(IndustrySupply cargo) => cargo switch {
        IndustrySupply.Labour => Labour, IndustrySupply.Kaolin => Kaolin, IndustrySupply.Chemicals => Chemicals, IndustrySupply.Coal => Coal,
        _ => throw new System.ArgumentOutOfRangeException(nameof(cargo))
    };
}
