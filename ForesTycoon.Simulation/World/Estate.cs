using System;
using System.Collections.Generic;
using System.Linq;

namespace ForesTycoon;

/// <summary>A forestry company: its money, what it has opened in the development tree, and its messages. Number 0 is the player.</summary>
internal sealed class Estate(int number, string name)
{
    internal readonly int Number = number;
    internal readonly string Name = name;
    /// <summary>Money earned at the sawmills, thousand forints.</summary>
    internal double Income;
    /// <summary>Running costs of the fleet (fuel, repairs, service), thousand forints.</summary>
    internal double RunningCosts;
    /// <summary>Building, purchases, planting and road repair, thousand forints.</summary>
    internal double Expenses;
    /// <summary>Wood handed over, m³. The player's is what the world has always counted.</summary>
    internal double Delivered;
    internal CareerProgress Career;
    internal string Status = "";
    internal string TrailRefusal;
}

internal sealed partial class ForestryLogistics
{
    internal readonly List<Estate> Estates = [new(0, "Saját birtok") { Status = "Jelölj ki kitermelési területet, és helyezz el egy fűrészmalmot." }];

    /// <summary>
    /// Whose money, messages and things are meant: the giver of the order being carried out, the owner of the machine being moved.
    /// Between two slices of work it is always the player, so whoever reads the world from outside sees the player's.
    /// </summary>
    internal Estate Acting { get; private set; }
    internal void Act(int estate) => Acting = Estates[estate];
    private bool Mine(int estate) => estate == Acting.Number;
    private HarvestSite OwnSiteAt(int tile) => SiteAt(tile) is { } site && Mine(site.Estate) ? site : null;

    internal string Status { get => Acting.Status; set => Acting.Status = value; }
    internal double Income { get => Acting.Income; set => Acting.Income = value; }
    internal double RunningCosts { get => Acting.RunningCosts; set => Acting.RunningCosts = value; }
}

partial class SimulationWorld
{
    // Whose work the unfinished tick and the unfinished order were at when their slice ended.
    private int updateEstate, commandEstate;

    /// <summary>A rival with money of its own, and with a depot and its first vehicles at the free place nearest to a tile, when one is named.</summary>
    internal int FoundEstate(string name, double funds, int near = -1, params FleetVehicleType[] fleet)
    {
        int number = Logistics.Estates.Count;
        Logistics.Estates.Add(new(number, name));
        int before = Logistics.Acting.Number;
        Logistics.Act(number); StartCareer(funds); Logistics.Act(before);
        if (near < 0) return number;
        int rows = map.Settings.TileRows;
        int place = Enumerable.Range(0, map.Tiles.Count).OrderBy(t => Math.Abs(t / rows - near / rows) + Math.Abs(t % rows - near % rows))
            .Where(t => Logistics.DepotProblem(t) == null).DefaultIfEmpty(-1).First();
        if (place < 0) throw new InvalidOperationException("No free place for a depot beside a road.");
        Logistics.StartingFleet = fleet;
        ExecuteCommandSynchronously(new EstateOrder(new PlaceDepotCommand(place), number));
        return number;
    }
}
