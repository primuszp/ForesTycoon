using System;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon;

/// <summary>The career: what the estate may already buy and build. Without one (free play, older saves) everything is open.</summary>
partial class SimulationWorld
{
    internal CareerProgress Career { get => Logistics?.Acting.Career; private set => Logistics.Acting.Career = value; }

    internal void StartCareer(double funds)
    {
        Career = new(funds, DevelopmentTree.Nodes.Where(n => n.Parent == null).Select(n => n.Id).ToHashSet(StringComparer.Ordinal));
        if (Logistics.Acting.Number == 0) estateYear = estateYear with { OpeningBalance = Balance };   // the starting money is not the first year's earning
    }

    private void RestoreCareer(CareerCheckpoint saved)
    {
        Career = null;
        if (saved == null) return;
        CheckpointGuard.NonNegative(saved.Funds, "career funds");
        CheckpointGuard.Require(saved.PlantedTiles >= 0 && saved.Sawn >= 0 && saved.Paper >= 0 && saved.Open != null && saved.Open.All(id => DevelopmentTree.Find(id) != null), "development tree");
        StartCareer(saved.Funds);
        Career.Open.UnionWith(saved.Open);
        (Career.PlantedTiles, Career.Sawn, Career.Paper) = (saved.PlantedTiles, saved.Sawn, saved.Paper);
    }

    internal bool Opened(string id) => Career == null || id == null || Career.Open.Contains(id);

    /// <summary>Why something of this element cannot be bought or built yet; null when it can.</summary>
    internal string Locked(string id) => Opened(id) ? null : $"Még nem elérhető. Előbb nyisd meg a Fejlődés ablakban: {DevelopmentTree.Find(id).Name}.";

    /// <summary>How far the estate is with the deed an element asks for, in the deed's own unit.</summary>
    internal double DeedValue(DevelopmentNode node) => node.Deed switch {
        DevelopmentDeed.Delivered => DeliveredTimber,
        DevelopmentDeed.Planted => (Career?.PlantedTiles ?? 0) * TileArea / 10000,
        DevelopmentDeed.Sawn => Logistics.Mills.Where(m => m.Kind == ForestIndustry.Sawmill && m.Estate == Logistics.Acting.Number).Sum(m => m.Shipped) + (Career?.Sawn ?? 0),
        DevelopmentDeed.Paper => Logistics.Mills.Where(m => m.Kind == ForestIndustry.PaperMill && m.Estate == Logistics.Acting.Number).Sum(m => m.Shipped) + (Career?.Paper ?? 0),
        _ => 0 };

    /// <summary>Ready: only the fee is missing.</summary>
    internal DevelopmentState StateOf(DevelopmentNode node) => Opened(node.Id) ? DevelopmentState.Open
        : Opened(node.Parent) && DeedValue(node) >= node.Target ? DevelopmentState.Ready : DevelopmentState.Waiting;

    /// <summary>The element to aim for: the closest one whose parent is open and whose deed is not done yet.</summary>
    internal DevelopmentNode NextDevelopment() => Career == null ? null : DevelopmentTree.Nodes
        .Where(n => StateOf(n) == DevelopmentState.Waiting && Opened(n.Parent)).OrderBy(n => 1 - DeedValue(n) / n.Target).ThenBy(n => n.Deed).ThenBy(n => n.Target).FirstOrDefault();

    internal void QueueOpenDevelopment(string id) => Enqueue(new OpenDevelopmentCommand(DevelopmentTree.IndexOf(id)));

    private void ExecuteOpenDevelopment(int index)
    {
        if (Career == null || index < 0 || index >= DevelopmentTree.Nodes.Count) return;
        var node = DevelopmentTree.Nodes[index];
        if (StateOf(node) is var now && now != DevelopmentState.Ready) {
            Logistics.Status = now == DevelopmentState.Open ? $"{node.Name}: már megnyitottad." : $"{node.Name}: a feltétele még nem teljesült.";
            return;
        }
        if (!CanAfford(node.Fee)) { Logistics.Status = Economy.NoFunds; return; }
        Career.Open.Add(node.Id);
        Expenses += node.Fee;
        Logistics.Status = $"Megnyitva: {node.Name} · {node.Fee:N0} eFt.";
    }

    /// <summary>The one gate of every purchase and construction order: the refusal of an order whose element is still closed.</summary>
    private string LockedOrder(WorldCommandRecord order)
    {
        if (Career == null) return null;
        if (order.Kind == WorldCommandKind.PlaceSawmill) return "Üzemet csak saját beruházásként építhetsz: Épít · Üzemek.";
        return Locked(order.Kind switch {
            WorldCommandKind.BuyFleetVehicle => DevelopmentTree.For((FleetVehicleType)order.B),
            WorldCommandKind.PlaceDepot => Logistics.Depots.Exists(d => d.Estate == Logistics.Acting.Number) ? DevelopmentTree.SecondDepot : null,
            WorldCommandKind.PlaceParking or WorldCommandKind.BuildLandingSiding => DevelopmentTree.Yard,
            WorldCommandKind.PassingPlace => order.Flag ? null : DevelopmentTree.Yard,
            WorldCommandKind.RoadPath => order.Flag ? null : DevelopmentTree.For((RoadPaving)order.C),
            WorldCommandKind.PlaceForestryOffice => DevelopmentTree.Lodge,
            WorldCommandKind.PlaceGameFixture => DevelopmentTree.Game,
            WorldCommandKind.RailBuild => DevelopmentTree.Railway,
            WorldCommandKind.BuildIndustrialPlant => DevelopmentTree.For((ForestIndustry)order.B),
            _ => null });
    }
}
