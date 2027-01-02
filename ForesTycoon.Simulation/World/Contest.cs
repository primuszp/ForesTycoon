using System;
using System.Collections.Generic;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>Takes a bankrupt rival off the map: its machines and buildings go, its land falls to the state.</summary>
sealed record DissolveEstateCommand : IWorldCommand
{
    public WorldCommandRecord ToRecord(ulong tick) => new(tick, WorldCommandKind.DissolveEstate, 0, 0, 0, 0, false);
}

internal sealed partial class ForestryLogistics
{
    /// <summary>What the acting estate's machines and plants cost new, thousand forints.</summary>
    internal double Equipment() =>
        OwnMachines.Sum(m => PurchasePrice(m.Skidder ? FleetVehicleType.Skidder : m.Kind == ForestMachineKind.Harvester ? FleetVehicleType.Processor : FleetVehicleType.Forwarder)) +
        OwnTrucks.Sum(t => PurchasePrice(t.Kind switch {
            TruckKind.Semi => FleetVehicleType.Semi, TruckKind.Old => FleetVehicleType.OldTruck, TruckKind.CraneRear => FleetVehicleType.CraneRear, _ => FleetVehicleType.Truck })) +
        Mills.Where(m => m.Works != null && Mine(m.Estate)).Sum(m => PlantPrice(m.Kind));
}

/// <summary>The contest between the estates of a map that has more than one: what each is worth, a rival's bankruptcy, and the winner.</summary>
partial class SimulationWorld
{
    internal const int ContestYears = 25;

    internal bool Contest => Logistics?.Estates.Count > 1;

    /// <summary>Who was worth the most when the last year of the contest closed; null before that.</summary>
    internal Estate ContestWinner => Contest && Logistics.Estates.All(e => e.Worth.Count >= ContestYears) ? Logistics.Estates.MaxBy(e => e.Worth[ContestYears - 1]) : null;

    /// <summary>Money, the wood standing on its land, and half of what its machines and plants cost, thousand forints.</summary>
    internal (double Worth, double Balance) WorthOf(Estate estate)
    {
        if (estate.Dissolved) return default;
        int before = Logistics.Acting.Number;
        Logistics.Act(estate.Number);
        try {
            double wood = Logistics.Land is not { } land ? 0 : Enumerable.Range(0, land.Owners.Length).Where(p => land.Owners[p] == estate.Number).SelectMany(land.Tiles).Sum(WoodValue);
            return (Balance + wood + Logistics.Equipment() / 2, Balance);
        } finally { Logistics.Act(before); }
    }

    internal void CloseContestYear(long closed)
    {
        if (!Contest) return;
        foreach (var estate in Logistics.Estates) {
            var (worth, balance) = WorthOf(estate);
            // A contest whose first years were not recorded, in an older save, begins with what the estate is worth now.
            while (estate.Worth.Count < closed) estate.Worth.Add(worth);
            if (estate.Number == 0 || estate.Dissolved) continue;   // the player's bankruptcy is the host's to announce
            bool atLimit = balance <= -Tuning[Tune.CreditLimit];
            if (atLimit && estate.Warned) Enqueue(new EstateOrder(new DissolveEstateCommand(), estate.Number));
            estate.Warned = atLimit;
        }
    }

    private IEnumerable<int> DissolveEstateWork()
    {
        var l = Logistics; var estate = l.Acting;
        if (estate.Number == 0 || estate.Dissolved) yield break;
        estate.Dissolved = true; estate.Forester = null;
        l.Sites.RemoveAll(s => s.Estate == estate.Number);
        var plan = new BulldozePlan([], [], [], [], [.. l.OwnStacks.Select(s => s.Tile)], [], [.. l.Mills.Where(m => m.Works != null && m.Estate == estate.Number)], [.. l.OwnDepots], [], [], 0, 0, 0);
        foreach (int unit in l.DemolishWork(plan, -1)) yield return unit;
        foreach (int tile in roadMaintenance.Where(r => r.Value.Estate == estate.Number).Select(r => r.Key).ToArray()) roadMaintenance.Remove(tile);
        if (l.Land is { } land) for (int p = 0; p < land.Owners.Length; p++) if (land.Owners[p] == estate.Number) land.Owners[p] = LandRegister.State;
        l.Status = "Csődbe ment.";
    }
}
