using System.Collections.Generic;

namespace ForesTycoon;

/// <summary>Read buffer for one published forestry inventory. A separate buffer is filled while a tick yields.</summary>
internal sealed class TimberInventory
{
    internal readonly Dictionary<HarvestSite, float> Sites = new();
    internal readonly Dictionary<int, float> Stacks = new();
    internal readonly Dictionary<int, TruckLoad> Trucks = new();
    internal readonly Dictionary<int, MillTimber> Mills = new();
    internal float Remaining;
    internal void Clear()
    {
        Sites.Clear(); Stacks.Clear(); Trucks.Clear(); Mills.Clear();
        Remaining = 0;
    }
}

internal readonly record struct TruckLoad(float Volume, float Fill);
internal readonly record struct MillTimber(double Received, double Stock, double Processed);
