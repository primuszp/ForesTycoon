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
    /// <summary>What it was worth at the end of every year, thousand forints; the first entry belongs to year 1.</summary>
    internal readonly List<double> Worth = [];
    /// <summary>At the credit line at the last year close: once more, and a rival is dissolved.</summary>
    internal bool Warned;
    internal bool Dissolved;
    /// <summary>Runs this estate, when it is a rival's.</summary>
    internal ComputerForester Forester;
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
    /// <summary>Acts for <paramref name="estate"/> until the scope ends. Work in slices does not use it: it would have to keep the estate across a yield.</summary>
    internal ActingScope As(int estate) { var scope = new ActingScope(this, Acting.Number); Act(estate); return scope; }
    internal readonly struct ActingScope(ForestryLogistics logistics, int before) : IDisposable { public void Dispose() => logistics.Act(before); }
    internal bool Mine(int estate) => estate == Acting.Number;
    private HarvestSite OwnSiteAt(int tile) => SiteAt(tile) is { } site && Mine(site.Estate) ? site : null;
    /// <summary>The own felling an order for <paramref name="tile"/> means: the one on it, or else the one of its compartment.</summary>
    private HarvestSite OwnFellingFor(int tile) => OwnSiteAt(tile) ?? (CompartmentAt(tile) is { } parcel ? OwnSites.FirstOrDefault(s => s.CompartmentNumber == parcel.Number) : null);

    // What a view of one's own estate lists: everything where there is no other.
    internal List<Depot> OwnDepots => Own(Depots, d => d.Estate);
    internal List<ForestMachine> OwnMachines => Own(Machines, m => m.Estate);
    internal List<FleetTruck> OwnTrucks => Own(Trucks, t => t.Estate);
    internal List<TimberStack> OwnStacks => Own(Stacks, s => s.Estate);
    internal List<HarvestSite> OwnSites => Own(Sites, s => s.Estate);
    internal IEnumerable<Sawmill> OwnPlants => Mills.Where(m => m.Works != null && Mine(m.Estate));
    /// <summary>Its own plants and the buyers open to everybody.</summary>
    internal List<Sawmill> OpenMills => Own(Mills, m => m.Works == null ? Acting.Number : m.Estate);
    private List<T> Own<T>(List<T> all, Func<T, int> estate) => Estates.Count == 1 ? all : all.FindAll(x => Mine(estate(x)));

    internal string Status { get => Acting.Status; set => Acting.Status = value; }
    internal double Income { get => Acting.Income; set => Acting.Income = value; }
    internal double RunningCosts { get => Acting.RunningCosts; set => Acting.RunningCosts = value; }
}

partial class SimulationWorld
{
    // Whose work the unfinished tick and the unfinished order were at when their slice ended.
    private int updateEstate, commandEstate;

    /// <summary>After a completed step: every rival goes on with what it is doing. True when one has given an order.</summary>
    private bool ContinueRivals()
    {
        foreach (var estate in Logistics.Estates) if (estate.Forester?.Continue() == true) return true;
        return false;
    }

    /// <summary>A rival with money of its own; its land, depot and machines come from the scene.</summary>
    internal int FoundEstate(string name, double funds)
    {
        int number = Logistics.Estates.Count;
        Logistics.Estates.Add(new(number, name));
        using (Logistics.As(number)) StartCareer(funds);
        return number;
    }
}
