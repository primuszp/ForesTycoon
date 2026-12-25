namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class HaulEconomicsTests
{
    private static readonly GameTuning T = GameTuning.Default;

    [Fact]
    public void EachMachineIsTheCheapOneInItsOwnRange()
    {
        double change = HaulEconomics.ForwarderPaysFromTiles(T);
        Assert.InRange(change, 2, 10);   // the processor carries a few tiles, not across the estate
        // Short: the processor alone. Long: a short carry to the pile, then the forwarder.
        Assert.True(HaulEconomics.Processor(T, 2) < HaulEconomics.Processor(T, 0) + HaulEconomics.Forwarder(T, 2));
        Assert.True(HaulEconomics.Processor(T, 12) > HaulEconomics.Processor(T, 0) + HaulEconomics.Forwarder(T, 12));
        // On a road the truck beats the forwarder over a long leg, and the better the road the cheaper the trip.
        Assert.True(HaulEconomics.Truck(T, 30, RoadSurface.Gravel) < HaulEconomics.Forwarder(T, 30));
        Assert.True(HaulEconomics.Truck(T, 30, RoadSurface.Asphalt) < HaulEconomics.Truck(T, 30, RoadSurface.Gravel));
        Assert.True(HaulEconomics.Truck(T, 30, RoadSurface.Gravel) < HaulEconomics.Truck(T, 30, RoadSurface.Dirt));
    }

    [Fact]
    public void TheSkidderIsCheapNearThePileAndTheForwarderOverDistance()
    {
        double change = HaulEconomics.SkidderPaysUpToTiles(T);
        Assert.InRange(change, 1, 8);   // a short drag, not the estate
        Assert.True(HaulEconomics.Skidder(T, 1) < HaulEconomics.Forwarder(T, 1));
        Assert.True(HaulEconomics.Skidder(T, 12) > HaulEconomics.Forwarder(T, 12));
        // Two to four stems a turn (measured 1.9–3.4 m³), and far cheaper to buy than the forwarder.
        Assert.InRange(T[Tune.SkidderCapacity] / ForwarderLoading.LogVolume, 2, 4.01);
    }

    [Fact]
    public void ARoadPaysOnlyAfterEnoughTimberAndADearerRoadNeedsMore()
    {
        double dirt = HaulEconomics.RoadPaysFromVolume(T, RoadPaving.Dirt), macadam = HaulEconomics.RoadPaysFromVolume(T, RoadPaving.Macadam);
        Assert.True(dirt > 0 && double.IsFinite(macadam));
        Assert.True(dirt < macadam && macadam < HaulEconomics.RoadPaysFromVolume(T, RoadPaving.Asphalt));
    }

    [Fact]
    public void FreeMachineTimeLeavesOnlyFuelInThePrice()
    {
        var free = GameTuning.FromOverrides(new Dictionary<string, double> { ["ProcessorHourCost"] = 0, ["ForwarderHourCost"] = 0, ["TruckHourCost"] = 0 });
        Assert.True(HaulEconomics.Processor(free, 10) < HaulEconomics.Processor(T, 10));
        Assert.Equal(0, HaulEconomics.Truck(free, 30, RoadSurface.Gravel));
    }

    [Fact]
    public void AMachineOutOnAJobPaysForItsTimeAndAnIdleFleetPaysNothing()
    {
        using var world = WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content/Scenes", "kettos-gerinc.project.json"), enableRendering: false);
        var l = world.Logistics;
        int rows = world.TileGrid.Rows;
        double machines = 0, any = 0;
        l.FleetCostBooked += (kind, cost) => { any += cost; if (kind == ForestMachineKind.Harvester) machines += cost; };
        for (int step = 0; step < 60; step++) world.Update(1d / 30);
        Assert.Equal(0, any);

        int centre = Enumerable.Range(16 * rows, 13 * rows).Where(l.CanPlaceStack)
            .First(tile => l.PreviewTruckRoute(tile, l.Mills[0].TileId, l.Trucks[0]) is { Length: >= 8 });
        world.QueueHarvestForestArea(centre - 2 * rows - 2, centre + 2 * rows + 2);
        world.ExecutePendingCommands();
        world.QueueDispatchCrew(l.Sites[0].Tiles[0]);
        world.ExecutePendingCommands();
        const int steps = 150;
        for (int step = 0; step < steps; step++) world.Update(1d / 30);
        double seconds = steps / 30d * world.Tuning[Tune.VehicleTimeScale];
        Assert.True(machines >= .8 * seconds * world.Tuning[Tune.ProcessorHourCost], $"{machines:F1} eFt over {seconds:F0} vehicle seconds, {l.Status}");
    }
}
