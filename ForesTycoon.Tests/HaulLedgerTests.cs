using System.Linq;
using System.Text.Json;

namespace ForesTycoon.Tests;

/// <summary>Every truck and rail line keeps its own yearly account: what its deliveries earned and what running it cost.</summary>
public partial class FleetTests
{
    private static (Scene Scene, FleetTruck Truck) HauledToTheMill()
    {
        var s = Build();
        var l = s.Logistics;
        var truck = l.Trucks.Single();
        l.StackAt(RoadStack).Add(4, 400);
        Assert.True(l.AssignTruck(truck, l.StackAt(RoadStack), Mill), l.Status);
        Run(s, 400);
        Assert.Equal(4, l.Mills.Single().Received, 2);
        return (s, truck);
    }

    [Fact]
    public void ATruckIsCreditedWhatItsDeliveryEarned()
    {
        var (s, truck) = HauledToTheMill();
        Assert.True(s.Logistics.Income > 0);
        Assert.Equal(s.Logistics.Income, truck.Ledger.Earned, 6);
        Assert.Equal(4, truck.Ledger.Moved, 2);
        Assert.InRange(truck.Ledger.Cost, 1e-6, s.Logistics.RunningCosts + 1e-9);
        Assert.Equal(truck.Ledger.Earned - truck.Ledger.Cost, truck.Ledger.Profit, 9);
    }

    [Fact]
    public void ATruckCarryingBetweenStacksEarnsNothingButCountsItsLoad()
    {
        var s = Build();
        var l = s.Logistics;
        var truck = l.Trucks.Single();
        Assert.True(l.PlaceStack(163), l.Status);
        l.StackAt(RoadStack).Add(4, 400);
        Assert.True(l.AssignTruck(truck, l.StackAt(RoadStack), 163), l.Status);
        Run(s, 400);
        Assert.Equal(4, l.StackAt(163).Volume, 2);
        Assert.Equal(0, truck.Ledger.Earned);
        Assert.Equal(4, truck.Ledger.Moved, 2);
    }

    [Fact]
    public void TheYearTurnMovesThisYearToLastYear()
    {
        var (s, truck) = HauledToTheMill();
        var before = truck.Ledger;
        s.Logistics.CloseHaulYear();
        Assert.Equal(new HaulLedger(0, 0, 0, before.Earned, before.Cost, before.Moved), truck.Ledger);
        Assert.Equal(before.Profit, s.Logistics.LastHaulProfit, 9);
    }

    [Fact]
    public void TheLedgerSurvivesASaveAndAnOldSaveStartsFromZero()
    {
        Assert.DoesNotContain("Ledger", JsonSerializer.Serialize(Build().Logistics.Capture()));
        var (s, truck) = HauledToTheMill();
        var l = s.Logistics;
        l.SendHome(truck);
        Run(s, 400);
        Assert.Equal(TruckPhase.Parked, truck.Phase);
        var ledger = truck.Ledger;
        var saved = l.Capture();
        l.Restore(saved);
        Assert.Equal(ledger, l.Trucks.Single().Ledger);
        l.Restore(saved with { Trucks = saved.Trucks.Select(t => t with { Ledger = default }).ToArray() });
        Assert.Equal(default, l.Trucks.Single().Ledger);
    }

    [Fact]
    public void OpeningDensityIsNetworkMetresPerHectareOfLand()
    {
        var bare = new TerrainMap(Settings, (_, _) => 4);
        Assert.Equal(0, new ForestryLogistics(bare, new ForestSystem(bare, new ForestStand[bare.Tiles.Count])).OpeningDensity());
        var s = Build();
        int network = Enumerable.Range(0, s.Map.Tiles.Count).Count(s.Map.IsNetworkTile);
        var geometry = ((ForesTycoon.Ecology.IForestHabitat)s.Map).GetForestTileGeometry(0);
        double expected = network * geometry.Width / (s.Map.Tiles.Count * geometry.Width * geometry.Height / 10000);
        Assert.Equal(expected, s.Logistics.OpeningDensity(), 3);
        Assert.True(expected > 0);
    }

    [Fact]
    public void OnlyTimberHaulsCountAndACutLineKeepsItsYear()
    {
        var l = Build().Logistics;
        var year = new HaulLedger(0, 0, 0, 9, 4, 20);
        // A supply train from the depot burns fuel but sells for its plant: it is no timber haul.
        l.Railways.Add(new RailLine { From = Depot, To = Mill, Tiles = [1, 2, 3], Ledger = year });
        Assert.Equal(0, l.LastHaulProfit);
        l.Railways.Add(new RailLine { From = RoadStack, To = Mill, Tiles = [5, 6, 7, 8, 9, 10], Ledger = year });
        Assert.Equal(5, l.LastHaulProfit);
        var cut = l.CutTracks(new HashSet<int> { 8 }, _ => false);
        Assert.Equal(year, cut.Single(piece => piece.From == RoadStack).Ledger);
        Assert.Equal(default, cut.Single(piece => piece.From == -1 && piece.To == Mill).Ledger);
    }

    [Fact]
    public void ASavedLedgerHoldsOnlyWhatWasBooked()
    {
        var ledger = new HaulLedger(1, 2, 3, 4, 5, 6);
        string json = JsonSerializer.Serialize(ledger);
        Assert.DoesNotContain("Profit", json);
        Assert.Equal(ledger, JsonSerializer.Deserialize<HaulLedger>(json));
    }

    // A forest machine sells nothing: its account is what the extraction cost and how far it carried each cubic metre.
    [Fact]
    public void AForestMachineKeepsItsOwnYearOfCostVolumeAndCarry()
    {
        var s = Build();
        var l = s.Logistics;
        var forwarder = Forwarder(s);
        l.StackAt(ForestStack)!.Add(20, 20 * 30);
        Assert.True(l.AssignForwarder(forwarder, l.StackAt(ForestStack), Mill), l.Status);
        Run(s, 800);

        var year = forwarder.Ledger;
        Assert.Equal(20, year.Moved, 2);
        Assert.Equal(0, year.Earned);
        Assert.True(year.Cost > 0 && year.MeanCarry >= 1, $"cost {year.Cost:F1}, mean carry {year.MeanCarry:F1} tiles");
        Assert.Equal(l.RunningCosts, l.Machines.Sum(m => m.Ledger.Cost) + l.Trucks.Sum(t => t.Ledger.Cost), 6);

        var copy = Build();
        copy.Logistics.Restore(l.Capture());
        Assert.Equal(year, Forwarder(copy).Ledger);

        l.CloseHaulYear();
        Assert.Equal(new HaulLedger(0, 0, 0, 0, year.Cost, year.Moved, 0, year.Work), forwarder.Ledger);
        Assert.Equal(year.MeanCarry * l.TileMetres, l.LastExtractionMetres, 6);
        Assert.Equal(0, l.LastHaulProfit);   // extraction is no haul: the year review's haul result leaves it out
    }
}
