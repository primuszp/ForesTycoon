namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class CrewDispatchTests
{
    private static GameWorld Mountain()
    {
        // Keep the original fleet budget for the month-bounded dispatch scenarios.
        var world = WorldLoader.CreateStart(
            Path.Combine(AppContext.BaseDirectory, "Content/Scenes", "kettos-gerinc.project.json"), enableRendering: false);
        var tuning = world.Tuning.ToOverrides();
        tuning["VehicleTimeScale"] = 16;
        world.QueueTuning(tuning);
        world.ExecutePendingCommands();
        return world;
    }

    // A felling marked beside the estate's road, where a truck can reach a landing.
    private static int MarkFelling(GameWorld world)
    {
        var l = world.Logistics;
        int rows = world.TileGrid.Rows;
        int centre = Enumerable.Range(16 * rows, 13 * rows).Where(l.CanPlaceStack)
            .First(tile => l.PreviewTruckRoute(tile, l.Mills[0].TileId, l.Trucks[0]) is { Length: >= 8 });
        world.QueueHarvestForestArea(centre - 2 * rows - 2, centre + 2 * rows + 2);
        world.ExecutePendingCommands();
        return Assert.Single(l.Sites).Tiles[0];
    }

    [Fact]
    public void OneOrderSendsTheCrewAndTheFirstLoadReachesTheMill()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFelling(world);
        Assert.Empty(l.Stacks);

        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();

        var landing = Assert.Single(l.Stacks);
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var truck = l.Trucks.Single();
        Assert.True(processor.Working && processor.Target == landing, l.Status);
        Assert.True(truck.OnHaul && truck.Source == landing, l.Status);
        Assert.Contains("Brigád", l.Status);
        Assert.True(l.IsRoadLanding(landing.Tile));
        Assert.StartsWith("felső rakodó", l.StackName(landing));
        Assert.DoesNotContain("állomány közepéig", l.Status);
        Assert.Contains("Várható költség: processzor", l.Status);
        Assert.DoesNotContain("+ forwarder", l.Status);
        Assert.DoesNotContain(l.Machines, m => m.Kind == ForestMachineKind.Forwarder && m.Working);   // beside a road no forwarder is needed

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        for (int step = 0; step < month && world.DeliveredTimber == 0; step++) world.Update(1d / 30);
        Assert.True(world.DeliveredTimber > 0, l.Status);
        Assert.True(world.Income > 0);
    }

    // A young stand holds stems too thin to fell: they are not part of the job, so the job can end.
    [Fact]
    public void TheJobEndsWhenTheFellableTreesAreGoneAndTheCrewGoesHome()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFelling(world);
        var marks = l.Sites[0].MarkedTrees;
        Assert.NotNull(marks);
        Assert.Equal(l.Sites[0].InitialVolume, l.Volume(l.Sites[0]), 3);
        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        bool Done() => l.Sites.Sum(l.Volume) < .001f && !l.Trucks[0].OnHaul && !l.Machines.Exists(m => m.Working);
        for (int step = 0; step < 4 * month && !Done(); step++) world.Update(1d / 30);

        Assert.True(Done(), $"sites {l.Sites.Count}, left {l.Sites.Sum(l.Volume):F1} m³, truck {l.Trucks[0].Phase}, {l.Status}");
        Assert.Equal(0, l.Stacks.Sum(s => s.Volume), 1);
        Assert.True(world.DeliveredTimber > 5);
        Assert.DoesNotContain(l.Sites, l.AwaitsCrew);
    }

    // A 50 cm oak in a closed stand has no direction free of standing crowns: the processor must still fell it.
    [Fact]
    public void ACrewWorksThroughAClosedMatureStand()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int rows = world.TileGrid.Rows;
        world.QueueHarvestForestArea(35 * rows + 42, 41 * rows + 48);
        world.ExecutePendingCommands();
        world.QueueDispatchCrew(Assert.Single(l.Sites).Tiles[0]);
        world.ExecutePendingCommands();
        Assert.Contains("Brigád kiküldve", l.Status);

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        // The processor now accelerates and brakes between individual stems.
        // Check sustained deliveries as well as the final twenty 3 m³ batches.
        for (int step = 1; step <= 24 * month && world.DeliveredTimber < 60 - .0001; step++) {
            world.Update(1d / 30);
            if (step % (6 * month) == 0)
                Assert.True(world.DeliveredTimber >= 12 * (step / (6 * month)) - .0001,
                    $"delivered {world.DeliveredTimber:F1} m³ by month {step / month}, {l.Status}");
        }
        Assert.True(world.DeliveredTimber >= 60 - .0001, $"delivered {world.DeliveredTimber:F1} m³, {l.Status}");
    }

    [Fact]
    public void AFellingCutOffFromTheRoadAsksForASkidTrailAndLeavesNoLanding()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int rows = world.TileGrid.Rows;
        // The richest block of the map lies deep in the forest, away from the estate road.
        var blocks = from u in Enumerable.Range(0, 9) from v in Enumerable.Range(0, 9) select (U: 3 + 7 * u, V: 3 + 7 * v);
        var (cu, cv) = blocks.MaxBy(b => Enumerable.Range(-3, 7).Sum(du => Enumerable.Range(-3, 7).Sum(dv => (double)world.Forest.AvailableTimber((b.U + du) * rows + b.V + dv))));
        world.QueueHarvestForestArea((cu - 3) * rows + cv - 3, (cu + 3) * rows + cv + 3);
        world.ExecutePendingCommands();
        world.QueueDispatchCrew(Assert.Single(l.Sites).Tiles[0]);
        world.ExecutePendingCommands();

        Assert.DoesNotContain(l.Machines, m => m.Working);
        Assert.Contains("közelítőnyom", l.Status);
        Assert.Empty(l.Stacks);
    }

    // The richest stand of the map lies up a slope, eighteen tiles from the road. Its landing is tilted, and the
    // second log on the pile used to touch the first for good: one log went down per truck round, 14 m3 a year.
    [Fact]
    public void ACrewKeepsStackingOnASlopedLanding()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int rows = world.TileGrid.Rows, n = world.Map.Tiles.Count;
        double Fellable(int tile)
        {
            double volume = 0;
            if (world.Forest.IndividualTrees.TryGet(tile, out var patch))
                for (int i = 0; i < patch.Count; i++)
                    if (world.Forest.CanFell(patch.Trees[i])) volume += ForestTree.Volume(patch.Trees[i].At(world.Forest.ForestYear));
            return volume;
        }
        var centres = from u in Enumerable.Range(0, (rows - 7) / 7 + 1) from v in Enumerable.Range(0, (rows - 7) / 7 + 1) select (U: 3 + 7 * u, V: 3 + 7 * v);
        var (cu, cv) = centres.MaxBy(c => Enumerable.Range(-3, 7).Sum(du => Enumerable.Range(-3, 7).Sum(dv => Fellable((c.U + du) * rows + c.V + dv))));
        world.QueueHarvestForestArea((cu - 3) * rows + cv - 3, (cu + 3) * rows + cv + 3);
        world.ExecutePendingCommands();
        var site = Assert.Single(l.Sites);
        int Steps(int a, int b) => Math.Abs(a / rows - b / rows) + Math.Abs(a % rows - b % rows);
        int Road(int tile) => Enumerable.Range(0, n).Where(world.Map.IsRoadTile).MinBy(road => Steps(road, tile));
        int target = site.Tiles.Where(tile => l.DesignatedTimber(tile) > 0).MinBy(tile => Steps(Road(tile), tile));
        // The player's own order of moves: the crew, the refusal, the trail it asks for, the crew again.
        world.QueueDispatchCrew(site.Tiles[0]);
        world.ExecutePendingCommands();
        Assert.Contains("közelítőnyom", l.Status);
        world.QueueSkidTrailPath(Road(target), target, false);
        world.QueueDispatchCrew(site.Tiles[0]);
        world.ExecutePendingCommands();
        Assert.Contains("Brigád kiküldve", l.Status);

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        // Turning between stems and the sloped landing now takes travel time.
        for (int step = 0; step < 8 * month; step++) world.Update(1d / 30);

        // A load at the landing may still be in the grapple at the month boundary.
        // Count only a batch already being unloaded, then verify the crane really clears it.
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        double Stacked() => world.DeliveredTimber + l.Stacks.Sum(stack => stack.Volume);
        double arrived = Stacked() + (processor.State == ForestMachineState.Unloading ? processor.Cargo : 0);
        Assert.True(arrived >= 15 - .0001, $"{arrived:F2} m³ reached the landing in eight months");
        for (int step = 0; step < 120 && processor.State == ForestMachineState.Unloading; step++) world.Update(1d / 30);
        Assert.True(Stacked() >= 15 - .0001, $"Only {Stacked():F2} m³ left the crane");
    }

    [Fact]
    public void ATruckThatComesFreeLaterIsSentAfterTheCrewByTheSameOrder()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFelling(world);
        var truck = l.Trucks.Single();
        l.Trucks.Clear();   // every truck is out on another job
        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();
        Assert.Contains("nincs szabad teherautó", l.Status);
        Assert.False(l.LandingAwaitsTruck);

        l.Trucks.Add(truck);
        Assert.True(l.LandingAwaitsTruck);
        world.QueueDispatchCrew(-1);
        world.ExecutePendingCommands();

        Assert.True(truck.OnHaul && truck.Source == l.Stacks.Single(), l.Status);
        Assert.False(l.LandingAwaitsTruck);
    }

    // The power plant next door burns fuel wood only: a truck sent there with saw logs would wait at the landing for good.
    [Theory]
    [InlineData(20, 1)]
    [InlineData(0, 1)]   // the crew's first logs are still to come
    [InlineData(20, 0)]
    public void TheTruckGoesToTheNearestPlantThatTakesTheWood(int volume, int sawlog)
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(33, 42), (_, _) => 4));
        int At(int u, int v) => u * 32 + v;
        world.Forest.Clear();
        world.QueueRoadPath(At(4, 2), At(4, 28), false);
        world.QueuePlaceDepot(At(5, 4));
        world.QueuePlaceIndustry(At(6, 10), ForestIndustry.PowerPlant); world.QueuePlaceIndustry(At(6, 22), ForestIndustry.EstateSawmill);
        world.ExecutePendingCommands();
        var l = world.Logistics;
        Assert.Equal(2, l.Mills.Count);
        l.Mills[0].Works = new();
        Assert.True(l.PlaceStack(At(3, 10)), l.Status);
        var lot = new TimberLot(volume, volume * 100);
        if (volume > 0) l.Stacks[0].Add(volume, volume * 100, sawlog > 0 ? new(lot, default, default) : new(default, default, lot));
        if (l.Trucks.Count == 0) l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
        SimulationWork.Complete(l.SendCrewTruckWork(l.Stacks[0], new WorkResult<string>()));
        Assert.True(l.Trucks[0].OnHaul, l.Status);
        Assert.Equal(l.Mills[sawlog].TileId, l.Trucks[0].Destination);
    }

    // A buyer close by, a sawmill of the estate's own further on, one truck and a landing with saw logs.
    private static GameWorld OwnSawmill(int labour, out ForestryLogistics l)
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(33, 42), (_, _) => 4));
        int At(int u, int v) => u * 32 + v;
        world.Forest.Clear();
        world.QueueRoadPath(At(4, 2), At(4, 28), false);
        world.QueuePlaceDepot(At(5, 4));
        world.QueuePlaceIndustry(At(6, 13), ForestIndustry.EstateSawmill); world.QueuePlaceIndustry(At(6, 22), ForestIndustry.Sawmill);
        world.ExecutePendingCommands();
        l = world.Logistics;
        l.Mills[1].Works = new();
        l.Mills[1].Labour = labour;
        Assert.True(l.PlaceStack(At(3, 10)), l.Status);
        l.Stacks[0].Add(30, 3000, new(new(30, 3000), default, default));
        l.Trucks.Clear();
        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Truck);
        return world;
    }

    [Theory]
    [InlineData(24, 1)]
    [InlineData(0, 0)]   // nobody works there: the wood would lie in its yard unpaid
    public void TheEstatesOwnSawmillComesBeforeANearerBuyer(int labour, int mill)
    {
        using var world = OwnSawmill(labour, out var l);
        SimulationWork.Complete(l.SendCrewTruckWork(l.Stacks[0], new WorkResult<string>()));
        Assert.True(l.Trucks[0].OnHaul, l.Status);
        Assert.Equal(l.Mills[mill].TileId, l.Trucks[0].Destination);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // the player chose the sawmill: the truck waits for saw logs as told
    public void ACrewsTruckTakesTheOtherWoodWhereItBelongs(bool crew)
    {
        using var world = OwnSawmill(60, out var l);
        var truck = l.Trucks[0];
        var (buyer, own, landing) = (l.Mills[0], l.Mills[1], l.Stacks[0]);
        if (crew) SimulationWork.Complete(l.SendCrewTruckWork(landing, new WorkResult<string>()));
        else Assert.True(l.AssignTruck(truck, landing, own.TileId), l.Status);
        truck.RepeatHaul = true;   // the crew goes on working
        for (int i = 0; i < 30 * 900 && own.Received < 30 - .01; i++) world.Update(1d / 30);
        Assert.InRange(own.Received, 29.9, 30.1);
        landing.Add(30, 1500, new(default, new(30, 1500), default));
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0; world.Load(save);
        for (int i = 0; i < 30 * 900 && world.Logistics.Mills[0].Received < 29.9; i++) world.Update(1d / 30);
        Assert.Equal(crew ? 30 : 0, world.Logistics.Mills[0].Received, 1d);
    }

    [Fact]
    public void WoodLeftAtALandingWaitsForATruckButAMarkedFellingComesFirst()
    {
        using var world = Mountain();
        var l = world.Logistics;
        MarkFelling(world);
        int rows = world.TileGrid.Rows;
        int tile = Enumerable.Range(16 * rows, 13 * rows).Last(t => l.CanPlaceStack(t) && l.PreviewTruckRoute(t, l.Mills[0].TileId, l.Trucks[0]) is { Length: > 1 });
        Assert.True(l.PlaceStack(tile), l.Status);
        l.StackAt(tile).Add(10, 1000);
        Assert.True(l.AwaitsCrew(l.Sites[0]));
        Assert.False(l.LandingAwaitsTruck);

        // That felling is done. A crew at work elsewhere has brought nothing to its landing yet: the truck goes where the wood lies.
        int empty = Enumerable.Range(0, world.Map.Tiles.Count).First(t => l.CanPlaceStack(t) && l.IsRoadLanding(t) && t != tile);
        Assert.True(l.PlaceStack(empty), l.Status);
        l.Machines.Add(new ForestMachine { Id = 90, Kind = ForestMachineKind.Forwarder, Skidder = true, Crew = new(), Site = l.Sites[0], Destination = empty, Path = [tile], TuningSource = l });
        l.Sites.Clear();
        Assert.True(l.LandingAwaitsTruck);
        world.QueueDispatchCrew(-1); world.ExecutePendingCommands();
        Assert.True(l.Trucks.Single().OnHaul && l.Trucks.Single().Source.Tile == tile, l.Status);
    }

    [Fact]
    public void ACrewOrderSurvivesTheCommandLogAndSaysWhatIsMissing()
    {
        using var world = Mountain();
        var l = world.Logistics;
        world.QueueDispatchCrew(l.Mills[0].TileId);
        world.ExecutePendingCommands();
        Assert.Equal("Itt nincs kijelölt kitermelés.", l.Status);

        int site = MarkFelling(world);
        l.Machines.RemoveAll(m => m.Kind == ForestMachineKind.Harvester);
        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();
        Assert.Contains("Nincs szabad processzor", l.Status);
        Assert.Empty(l.Stacks);

        var record = new DispatchCrewCommand(site).ToRecord(7);
        Assert.Equal(site, Assert.IsType<DispatchCrewCommand>(WorldCommandFactory.Create(record)).Tile);
    }

    // The richest stand lies eighteen tiles up a slope from the road: the player draws a skid trail to it.
    internal static int MarkFellingOnATrail(GameWorld world)
    {
        var l = world.Logistics;
        int rows = world.TileGrid.Rows, n = world.Map.Tiles.Count;
        double Fellable(int tile)
        {
            double volume = 0;
            if (world.Forest.IndividualTrees.TryGet(tile, out var patch))
                for (int i = 0; i < patch.Count; i++)
                    if (world.Forest.CanFell(patch.Trees[i])) volume += ForestTree.Volume(patch.Trees[i].At(world.Forest.ForestYear));
            return volume;
        }
        var centres = from u in Enumerable.Range(0, (rows - 7) / 7 + 1) from v in Enumerable.Range(0, (rows - 7) / 7 + 1) select (U: 3 + 7 * u, V: 3 + 7 * v);
        var (cu, cv) = centres.MaxBy(c => Enumerable.Range(-3, 7).Sum(du => Enumerable.Range(-3, 7).Sum(dv => Fellable((c.U + du) * rows + c.V + dv))));
        world.QueueHarvestForestArea((cu - 3) * rows + cv - 3, (cu + 3) * rows + cv + 3);
        world.ExecutePendingCommands();
        var site = Assert.Single(l.Sites);
        int Steps(int a, int b) => Math.Abs(a / rows - b / rows) + Math.Abs(a % rows - b % rows);
        int Road(int tile) => Enumerable.Range(0, n).Where(world.Map.IsRoadTile).MinBy(road => Steps(road, tile));
        int target = site.Tiles.Where(tile => l.DesignatedTimber(tile) > 0).MinBy(tile => Steps(Road(tile), tile));
        world.QueueSkidTrailPath(Road(target), target, false);
        world.ExecutePendingCommands();
        return site.Tiles[0];
    }

    [Fact]
    public void AFellingOnASkidTrailGetsAForwarderBetweenThePileAndTheRoadLanding()
    {
        using var world = Mountain();
        var l = world.Logistics;
        world.QueueDispatchCrew(MarkFellingOnATrail(world));
        world.ExecutePendingCommands();

        Assert.Contains("Brigád kiküldve", l.Status);
        Assert.Matches(@"Várható költség: processzor \d+ m · [\d,.]+ \+ forwarder \d+ m · [\d,.]+ \+ teherautó \d+ m · [\d,.]+ = [\d,.]+ eFt/m³", l.Status);
        Assert.Contains("állomány közepéig", l.Status);   // the trail stops at the edge of the stand: the crew goes, and says what would be better
        Assert.Equal(2, l.Stacks.Count);
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        var forwarder = l.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        var pile = processor.Target;
        var landing = l.Stacks.Single(s => s != pile);
        Assert.False(l.IsRoadLanding(pile.Tile));
        Assert.StartsWith("erdei rakás", l.StackName(pile));
        Assert.True(l.IsRoadLanding(landing.Tile));
        Assert.True(forwarder.Working && forwarder.Source == pile && forwarder.Destination == landing.Tile, l.Status);
        Assert.True(l.Trucks.Single().OnHaul && l.Trucks.Single().Source == landing, l.Status);

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        for (int step = 0; step < 8 * month && world.DeliveredTimber == 0; step++) world.Update(1d / 30);
        Assert.True(world.DeliveredTimber > 0, $"pile {pile.Volume:F1}, landing {landing.Volume:F1}, forwarder {forwarder.State} {forwarder.Cargo:F1}, {l.Status}");
    }

    [Fact]
    public void WithoutAFreeForwarderThePileWaitsAndTheSameOrderSendsItLater()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFellingOnATrail(world);
        var forwarder = l.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder);
        l.Machines.Remove(forwarder);   // out on another job
        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();

        Assert.Contains("nincs szabad forwarder", l.Status);
        Assert.True(l.Machines.Single().Working, l.Status);
        Assert.False(l.Trucks.Single().OnHaul);
        Assert.False(l.PileAwaitsForwarder);

        l.Machines.Add(forwarder);
        Assert.True(l.PileAwaitsForwarder);
        world.QueueDispatchCrew(-1);
        world.ExecutePendingCommands();
        Assert.True(forwarder.Working && l.Trucks.Single().OnHaul, l.Status);
        Assert.False(l.PileAwaitsForwarder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // the felling may be cut off: it does not keep the pile waiting for good
    public void APileLeftBesideATrailIsOfferedToTheFreeForwarder(bool marked)
    {
        using var world = Mountain();
        var l = world.Logistics;
        MarkFellingOnATrail(world);
        if (!marked) l.Sites.Clear();   // the processor has finished there and moved on
        int tile = Enumerable.Range(0, world.Map.Tiles.Count).Last(t => l.CanPlaceStack(t) && !l.IsRoadLanding(t));
        Assert.True(l.PlaceStack(tile), l.Status);
        l.StackAt(tile).Add(10, 1000);
        Assert.Equal(!marked, l.PileAwaitsForwarder);
        Assert.True(l.WoodLeftBehind);
        world.QueueDispatchCrew(-1); world.ExecutePendingCommands();
        Assert.True(l.Machines.Single(m => m.Kind == ForestMachineKind.Forwarder) is { Working: true } forwarder && forwarder.Source.Tile == tile, l.Status);
    }

    // The game steers, it does not forbid: the player may still send the truck up the trail.
    [Fact]
    public void AManualTruckOrderToAForestPileStillHauls()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFellingOnATrail(world);
        l.Machines.RemoveAll(m => m.Kind == ForestMachineKind.Forwarder);
        world.QueueDispatchCrew(site);
        world.ExecutePendingCommands();
        var pile = l.Machines.Single().Target;
        Assert.False(l.IsRoadLanding(pile.Tile));

        Assert.True(l.AssignTruck(l.Trucks.Single(), pile, l.Mills[0].TileId), l.Status);
        Assert.Contains("forwarderrel", l.Status);   // told, not forbidden
        Assert.True(l.Trucks.Single().OnHaul);
        Assert.False(l.PileAwaitsForwarder);
    }

    // Steered, not forbidden: the processor may carry its own loads all the way to the mill, three cubic metres a trip.
    [Fact]
    public void AProcessorSentToTheMillDeliversThereItselfWithoutAnyStack()
    {
        using var world = Mountain();
        var l = world.Logistics;
        MarkFelling(world);
        var processor = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester);
        // A works that stands still takes no logs: the order is refused, like a forwarder's or a truck's.
        l.Mills[0].Works = new() { MaterialNeeded = 1 };
        Assert.Equal(ForestryLogistics.WoodRejected, l.CheckProcessorStack(processor, l.Mills[0].TileId));
        l.Mills[0].Works = null;
        Assert.Null(l.CheckProcessorStack(processor, l.Mills[0].TileId));
        world.QueueSendVehicle(processor.Id, l.Mills[0].TileId, -1, false);
        world.ExecutePendingCommands();

        Assert.Contains("legdrágább", l.Status);
        Assert.True(processor.Working && processor.Target == null, l.Status);
        Assert.Empty(l.Stacks);
        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        for (int step = 0; step < 4 * month && world.DeliveredTimber < 4; step++) world.Update(1d / 30);
        Assert.True(world.DeliveredTimber >= 4, $"{world.DeliveredTimber:F1} m3 delivered, processor {processor.State} with {processor.Cargo:F1} m3, {l.Status}");
        Assert.Empty(l.Stacks);
    }

    [Fact]
    public void AFreeSkidderIsOfferedToAFellingOutOfTheProcessorsReach()
    {
        using var world = Mountain();
        var l = world.Logistics;
        world.QueueDispatchCrew(MarkFelling(world)); world.ExecutePendingCommands();
        int pile = l.Machines.Single(m => m.Kind == ForestMachineKind.Harvester).Target.Tile, rows = world.TileGrid.Rows;
        int far = Enumerable.Range(0, world.Map.Tiles.Count).First(t => Math.Abs(t / rows - pile / rows) > 14 && t % rows < rows - 3 && world.Forest.AvailableTimber(t) > 1);
        world.QueueHarvestForestArea(far, far + 2); world.ExecutePendingCommands();
        var second = l.Sites.Single(s => s.Tiles.Contains(far));
        Assert.False(l.AwaitsCrew(second));   // nobody is free for it
        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Skidder);
        Assert.True(l.AwaitsCrew(second));
        Assert.False(l.AwaitsCrew(l.Sites.Single(s => s != second)));
    }

    [Fact]
    public void WithoutAProcessorTheOrderSendsTheSkidderAndATruckToItsLanding()
    {
        using var world = Mountain();
        var l = world.Logistics;
        int site = MarkFelling(world);
        l.Machines.RemoveAll(m => m.Kind == ForestMachineKind.Harvester);
        world.QueueDispatchCrew(site); world.ExecutePendingCommands();
        Assert.Contains("Nincs szabad processzor vagy vonszoló", l.Status);

        l.AddFleetVehicle(l.Depots[0], FleetVehicleType.Skidder);
        Assert.True(l.AwaitsCrew(l.Sites[0]));
        world.QueueDispatchCrew(site); world.ExecutePendingCommands();
        var skidder = l.Machines.Single(m => m.Skidder);
        Assert.True(skidder.Working && skidder.Site == l.Sites[0], l.Status);
        Assert.Contains("vonszoló", l.Status);
        Assert.False(l.AwaitsCrew(l.Sites[0]));
        Assert.True(l.Trucks.Single().OnHaul && l.Trucks.Single().Source.Tile == skidder.Destination, l.Status);

        int month = (int)Math.Round(world.Environment.ForestYearSeconds * 30 / 12);
        for (int step = 0; step < 3 * month && world.DeliveredTimber == 0; step++) world.Update(1d / 30);
        Assert.True(world.DeliveredTimber > 0, $"{skidder.Crew.Phase} {skidder.State} {skidder.Tile}/{skidder.Crew.Stand} {skidder.Crew.Faller.Task}: {l.Status}");
    }
}
