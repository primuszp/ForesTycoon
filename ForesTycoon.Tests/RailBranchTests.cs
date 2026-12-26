namespace ForesTycoon.Tests;

// Tiles are u * 16 + v. The road runs along v = 2, the mill covers (12..13, 3..4).
[SpeciesBook]
public sealed class RailBranchTests
{
    private const int Mill = 195, TrunkLanding = 83, BranchLanding = 131, Switch = 150;
    private static readonly int[] Trunk = [84, 85, 86, 102, 118, 134, 150, 166, 182, 198, 197];
    private static readonly int[] Branch = [147, 148, 149, 150, 166, 182, 198, 197];

    private static GameWorld Estate()
    {
        var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        Assert.True(world.Logistics.PlaceMill(Mill), world.Logistics.Status);
        Assert.True(world.Logistics.PlaceStack(TrunkLanding), world.Logistics.Status);
        Assert.True(world.Logistics.PlaceStack(BranchLanding), world.Logistics.Status);
        return world;
    }

    private static void Build(GameWorld world, RailPlan plan)
    {
        Assert.Null(plan.Problem);
        world.QueueRailBuild(plan);
        world.ExecutePendingCommands();
    }

    // A loading line from the landing at (5, 3) down to v = 6 and along it to the dock beside the mill.
    private static GameWorld WithTrunk()
    {
        var world = Estate();
        var l = world.Logistics;
        Build(world, l.PlanTrack(84, 198, RoadBend.VFirst));
        Build(world, l.PlanTrack(198, 197));
        Build(world, l.PlanStation(84, TrunkLanding));
        Build(world, l.PlanStation(197, Mill));
        Assert.Equal(Trunk, Assert.Single(l.Railways).Tiles);
        return world;
    }

    [Fact]
    public void ABarrierKeepsTrafficOutUntilFullyRaisedAndSurvivesLoading()
    {
        using var world = WithTrunk();
        const int crossing = 118;
        world.QueueRoadPath(116, 120, false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        world.Logistics.StackAt(TrunkLanding).Add(6, 90);
        world.QueueRailService(TrunkLanding, true);
        world.ExecutePendingCommands();
        bool down = false, restored = false;
        for (int i = 0; i < 3000; i++) {
            world.Update(1d / 30);
            float arm = world.Logistics.BarrierClosure(crossing);
            if (arm == 1) down = true;
            if (arm > 0) Assert.True(world.Logistics.CrossingClosed(crossing));
            if (!restored && down && arm is > 0 and < 1) {
                using var save = new MemoryStream();
                world.Save(save); save.Position = 0; world.Load(save);
                Assert.Equal(arm, world.Logistics.BarrierClosure(crossing));
                Assert.True(world.Logistics.CrossingClosed(crossing));
                restored = true;
            }
            if (restored && arm == 0) {
                Assert.False(world.Logistics.CrossingClosed(crossing));
                return;
            }
        }
        Assert.Fail("Barrier did not reopen.");
    }

    [Fact]
    public void TrackThroughAPlantationChargesTheClearingOnTopOfTheTrack()
    {
        using var world = Estate();
        var l = world.Logistics;
        double open = l.PlanTrack(84, 86).Cost;
        Assert.Equal(ForestryActionResult.Planted, world.Forest.Plant(85, ForestSpecies.Oak));
        var plan = l.PlanTrack(84, 86);
        Assert.Equal(open + world.Tuning[Tune.BulldozeCostPerTile], plan.Cost, 6);
        Build(world, plan);
        Assert.True(world.Map.IsRail(85), l.Status);
        Assert.False(world.Forest.HasPhysicalObjects(85));
        Assert.Equal(plan.Cost, world.Expenses, 6);
    }

    [Fact]
    public void TrackThroughStandingForestFellsItOntoALandingBesideTheLine()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        var l = world.Logistics;
        var plan = Enumerable.Range(0, 256).Where(t => t % 16 < 13 && world.Forest.AvailableTimber(t + 1) > 0)
            .Select(t => l.PlanTrack(t, t + 2)).First(p => p.Problem == null);
        Build(world, plan);
        Assert.All(plan.Tiles, t => { Assert.True(world.Map.IsRail(t), l.Status); Assert.False(world.Forest.HasPhysicalObjects(t)); });
        var landing = Assert.Single(l.Stacks);
        Assert.True(landing.Volume > 0);
        Assert.DoesNotContain(landing.Tile, plan.Tiles);
        Assert.Contains("sarangon", l.Status);
    }

    [Fact]
    public void ABranchLeavesTheTrunkThroughASwitchAndRunsOnToTheSameMill()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        var plan = l.PlanTrack(Switch, 147);
        Assert.Null(plan.Problem);
        Assert.Equal(-1, plan.To);
        Assert.Equal(-1, plan.From);
        // The switch curve turns towards the mill: the branch track ends on the trunk tile past the switch.
        Assert.Equal([166, 150, 149, 148, 147], plan.Tiles);
        Assert.Equal(world.Tuning[Tune.MacadamBuild] * 1.5 * 3 + world.Tuning[Tune.RailSwitchCost], plan.Cost, 6);
        double before = world.Expenses;
        Build(world, plan);
        Assert.Equal(before + plan.Cost, world.Expenses, 6);
        Assert.Equal(3, l.RailLinks(Switch));
        Assert.Equal(plan.Tiles, Assert.Single(l.UnfinishedTracks).Tiles);

        // The branch's free end takes the second landing and becomes a line of its own over the shared trunk.
        Build(world, l.PlanStation(147, BranchLanding));
        Assert.Empty(l.UnfinishedTracks);
        Assert.Equal(2, l.Railways.Count);
        var line = l.Railways.Single(r => r.From == BranchLanding);
        Assert.Equal(Mill, line.To);
        Assert.Equal(Branch, line.Tiles);

        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        world.ExecutePendingCommands();
        Assert.Equal(2, world.Logistics.Railways.Count);
        Assert.Equal(3, world.Logistics.RailLinks(Switch));
    }

    [Fact]
    public void ABranchCanLeaveATrackThatHasNoStationsYet()
    {
        using var world = Estate();
        var l = world.Logistics;
        Build(world, l.PlanTrack(84, 198, RoadBend.VFirst));
        Build(world, l.PlanTrack(198, 197));
        Build(world, l.PlanTrack(Switch, 147));
        Assert.Equal(3, l.RailLinks(Switch));
        Assert.Equal(2, l.UnfinishedTracks.Count);
        Build(world, l.PlanStation(197, Mill));
        Build(world, l.PlanStation(84, TrunkLanding));
        Build(world, l.PlanStation(147, BranchLanding));
        Assert.Empty(l.UnfinishedTracks);
        Assert.Equal(Trunk, l.Railways.Single(r => r.From == TrunkLanding).Tiles);
        Assert.Equal(Branch, l.Railways.Single(r => r.From == BranchLanding).Tiles);
    }

    [Fact]
    public void ExtendingATrackCannotCrossItselfAndCreateAnUnloadableSave()
    {
        using var world = Estate();
        var l = world.Logistics;
        Build(world, l.PlanTrack(84, 152, RoadBend.VFirst));
        var crossing = l.PlanTrack(84, 121, RoadBend.UFirst);
        Assert.NotNull(crossing.Problem);
        Assert.Equal(120, crossing.Obstacle);
    }

    [Fact]
    public void AStraightTrackCrossesALineSquareOnThroughADiamond()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        // Across the trunk's straight at (7, 6).
        var plan = l.PlanTrack(116, 121);
        Assert.Null(plan.Problem);
        Assert.Equal([116, 117, 118, 119, 120, 121], plan.Tiles);
        Assert.Equal(world.Tuning[Tune.MacadamBuild] * 1.5 * 5, plan.Cost, 6);
        Build(world, plan);
        Assert.Equal(4, l.RailLinks(118));
        Assert.Contains("merőlegesen", l.PlanTrack(70, 87, RoadBend.UFirst).Problem); // turning on the trunk's curve at (5, 6)
        Assert.Contains("három", l.PlanTrack(69, 101).Problem);                       // across (5, 5), next to the landing

        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        world.ExecutePendingCommands();
        Assert.Equal(4, world.Logistics.RailLinks(118));
    }

    [Fact]
    public void RoadsAndTracksCrossSquareOnAtALevelCrossing()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        // A track over the estate road at (10, 2).
        var plan = l.PlanTrack(161, 164);
        Assert.Null(plan.Problem);
        Assert.Equal(world.Tuning[Tune.MacadamBuild] * 1.5 * 4, plan.Cost, 6);
        Build(world, plan);
        Assert.True(world.Map.IsRoadTile(162) && l.IsRail(162));
        Assert.Contains("merőlegesen", l.PlanTrack(130, 178).Problem); // starting on the road, along it

        // A road over the trunk's straight at (7, 6), but not along the trunk.
        world.QueueRoadPath(116, 120, false, RoadPaving.Macadam);
        world.QueueRoadPath(102, 134, false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        Assert.True(world.Map.IsRoadTile(118) && l.IsRail(118));
        Assert.False(world.Map.IsRoadTile(102));

        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        world.ExecutePendingCommands();
        Assert.True(world.Map.IsRoadTile(118) && world.Logistics.IsRail(118) && world.Logistics.IsRail(162));
        Assert.Single(world.Logistics.Railways);
    }

    [Theory]
    [InlineData(86, 70, "egyenes")]      // the trunk turns here
    [InlineData(Switch, 134, "oldalra")] // along the trunk, not off it
    [InlineData(85, 69, "három")]        // too near the trunk's landing
    [InlineData(197, 213, "Csak")]       // the receiving end is not a straight inside the line
    public void ASwitchNeedsAStraightAwayFromTheLandingAndASidewaysBranch(int from, int to, string reason)
    {
        using var world = WithTrunk();
        var plan = world.Logistics.PlanTrack(from, to);
        Assert.Contains(reason, plan.Problem);
        Assert.Equal(from, plan.Obstacle);
    }

    [Fact]
    public void ALandingTooNearTheSwitchIsRefused()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        Assert.True(l.PlaceStack(147), l.Status);
        Build(world, l.PlanTrack(Switch, 148));
        Assert.Contains("váltótól", l.PlanStation(148, 147).Problem);
    }

    [Fact]
    public void OnlyOneTrainAtATimeRunsOnTheSharedTrack()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        Build(world, l.PlanTrack(Switch, 147));
        Build(world, l.PlanStation(147, BranchLanding));
        l.StackAt(TrunkLanding).Add(30, 450);
        l.StackAt(BranchLanding).Add(30, 450);
        world.QueueRailService(TrunkLanding, true);
        world.QueueRailService(BranchLanding, true);
        world.ExecutePendingCommands();
        var trunk = l.Railways.Single(r => r.From == TrunkLanding);
        var branch = l.Railways.Single(r => r.From == BranchLanding);
        // From the switch on, in each line's own tiles: the trunk's index 6, the branch's index 3.
        bool Shared(RailLine line, int from) => line.Position + ForestryLogistics.TrainReach >= from - .5;
        bool waited = false;
        for (int i = 0; i < 30 * 600 && (trunk.Delivered == 0 || branch.Delivered == 0); i++) {
            double t = trunk.Position, b = branch.Position;
            world.Update(1d / 30);
            Assert.False(Shared(trunk, 6) && Shared(branch, 3), $"both trains on the trunk at step {i}");
            // A loaded train standing still before the switch while the other is on the trunk.
            waited |= branch.Cargo > 0 && branch.Dwell == 0 && branch.Position == b && b > 0 && Shared(trunk, 6)
                || trunk.Cargo > 0 && trunk.Dwell == 0 && trunk.Position == t && t > 0 && Shared(branch, 3);
        }
        Assert.True(trunk.Delivered > 0 && branch.Delivered > 0);
        Assert.True(waited, "one train had to wait for the other");
    }

    [Fact]
    public void TruckLoadsWithTheTrailerBesideThePileAndOffTheRails()
    {
        using var world = WithTrunk();
        world.QueueRoadPath(116, 125, false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        var l = world.Logistics;
        Assert.True(l.PlaceDepot(137), l.Status);
        Assert.True(l.PlaceStack(103), l.Status);
        Assert.True(l.PlaceStack(109), l.Status);
        var source = l.StackAt(103);
        source.Add(6, 90);
        var truck = l.Trucks.First();
        Assert.True(l.AssignTruck(truck, source, 109), l.Status);
        for (int i = 0; i < 1200 && truck.Vehicle?.CargoAmount == 0; i++) world.Update(1d / 30);
        Assert.True(truck.Vehicle?.CargoAmount > 0);
        Assert.Equal(120, truck.Vehicle.Route[0]); // 118 crossing, 119 trailer at the pile, 120 cab
        Assert.False(l.Vehicles.Occupies(118));
        using var save = new MemoryStream();
        world.Save(save); save.Position = 0; world.Load(save);
        for (int i = 0; i < 2400 && world.Logistics.StackAt(109).Volume < 5.99; i++) world.Update(1d / 30);
        Assert.InRange(world.Logistics.StackAt(109).Volume, 5.99f, 6.01f);
    }

    [Fact]
    public void TrainWaitsUntilTheForwardersRearHasLeftTheRails()
    {
        using var world = WithTrunk();
        world.QueueRoadPath(116, 120, false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        var l = world.Logistics;
        var train = l.Railways.Single();
        var machine = new ForestMachine { Id = 1, Kind = ForestMachineKind.Forwarder, TuningSource = l,
            Path = [116, 117, 118, 119, 120], PathPosition = 2.8, State = ForestMachineState.Parked };
        l.Machines.Add(machine);
        l.StackAt(TrunkLanding).Add(6, 90);
        world.QueueRailService(TrunkLanding, true);
        world.ExecutePendingCommands();
        for (int i = 0; i < 1200 && !train.Waiting; i++) world.Update(1d / 30);
        Assert.True(train.Waiting);
        Assert.True(train.Position < 4 - ForestryLogistics.TrainReach - .5);
        machine.PathPosition = 4;
        for (int i = 0; i < 2400 && train.Delivered == 0; i++) world.Update(1d / 30);
        Assert.True(train.Delivered > 0);
    }

    [Fact]
    public void ATrainWaitsForATruckOnALevelCrossingThatThenStaysClosedForIt()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        world.QueueRoadPath(116, 120, false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        var train = l.Railways.Single();
        const int crossing = 118, at = 4; // the trunk's index of the crossing
        // A truck breaks down on the crossing.
        var truck = l.Vehicles.SpawnTransit([116, 117, 118, 119, 120]);
        for (int i = 0; i < 300 && !l.Vehicles.Occupies(crossing); i++) world.Update(1d / 30);
        truck.Broken = true;
        l.StackAt(TrunkLanding).Add(30, 450);
        world.QueueRailService(TrunkLanding, true);
        world.ExecutePendingCommands();
        double reach = ForestryLogistics.TrainReach + .5;
        for (int i = 0; i < 30 * 120; i++) {
            world.Update(1d / 30);
            Assert.True(at - train.Position > reach, $"the train ran onto the crossing at step {i}");
        }
        Assert.True(train.Cargo > 0 && l.CrossingClosed(crossing), "a loaded train stands closing the crossing");

        Assert.Equal(0, l.BarrierClosure(crossing)); // red warning, arm clear of the stranded trailer
        // Repaired, the truck clears the crossing and the train runs over it; a second truck now stops before it.
        truck.Broken = false;
        Vehicle? second = null;
        bool stopped = false;
        for (int i = 0; i < 30 * 600 && train.Delivered == 0; i++) {
            world.Update(1d / 30);
            if (second == null && truck.TransitArrived) second = l.Vehicles.SpawnTransit([120, 119, 118, 117, 116]);
            bool covered = Math.Abs(at - train.Position) <= reach;
            if (covered) Assert.Equal(1, l.BarrierClosure(crossing));
            Assert.False(covered && l.Vehicles.Occupies(crossing), $"a truck and the train on the crossing at step {i}");
            stopped |= second != null && covered && second.TrafficReason == "Zárt sorompó" && second.CurrentSpeed == 0;
        }
        Assert.True(train.Delivered > 0);
        Assert.True(stopped, "the second truck waited at the closed crossing");
    }

    // Two stretches shared head-on, with less than a train's length of own track between them.
    [Fact]
    public void TrainsMeetingBetweenTwoSharedStretchesDoNotWaitForEachOtherForEver()
    {
        using var world = Estate();
        var l = world.Logistics;
        RailLine Line(int landing, params int[] tiles)
        {
            l.StackAt(landing).Add(30, 450);
            var line = new RailLine { From = landing, To = Mill, Tiles = tiles, Running = true };
            l.Railways.Add(line);
            return line;
        }
        var a = Line(TrunkLanding, 84, 85, 86, 87, 88, 89, 90, 91, 92);
        var b = Line(BranchLanding, 137, 121, 105, 89, 73, 72, 71, 87, 103, 119, 135);
        bool waited = false;
        for (int i = 0; i < 30 * 200 && (a.Delivered == 0 || b.Delivered == 0); i++) {
            world.Update(1d / 30);
            waited |= a.Waiting || b.Waiting;
        }
        Assert.True(a.Delivered > 0 && b.Delivered > 0, $"stuck at {a.Position} and {b.Position}");
        Assert.True(waited);
    }

    // A train waiting for timber stands over the first three tiles and would keep a crossing there closed all that time.
    [Fact]
    public void ALevelCrossingKeepsClearOfTheStations()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        // Over the trunk at (5, 5), one tile from the landing, and at (12, 6), next to the mill's dock.
        world.QueueRoadPath(69, 101, false, RoadPaving.Macadam);
        world.QueueRoadPath(119, 117, false, RoadPaving.Macadam);
        world.ExecutePendingCommands();
        Assert.False(world.Map.IsRoadTile(85));
        Assert.True(world.Map.IsRoadTile(118)); // four tiles from the landing

        // A track over the estate road at (10, 2) with a landing beside its end.
        Assert.True(l.PlaceStack(177), l.Status);
        Build(world, l.PlanTrack(161, 163));
        Assert.Contains("átjáró", l.PlanStation(161, 177).Problem);
        // Extending a track that has its landing over the road is refused as well.
        Assert.True(l.PlaceStack(145), l.Status);
        Build(world, l.PlanTrack(129, 128));
        Build(world, l.PlanStation(129, 145));
        var over = l.PlanTrack(128, 160);
        Assert.True(over.Problem == null || !over.Tiles.Any(world.Map.IsRoadTile));
    }

    [Fact]
    public void TheBarrierSwingsDownForATrainAndUpAgainAndStaysUpForOneHeldForTrack()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        world.QueueRoadPath(116, 120, false, RoadPaving.Macadam);
        l.StackAt(TrunkLanding).Add(6, 90);
        world.QueueRailService(TrunkLanding, true);
        world.ExecutePendingCommands();
        const int crossing = 118;
        Assert.Equal(0, l.BarrierClosure(crossing));
        bool between = false, down = false;
        for (int i = 0; i < 30 * 200 && !(down && l.BarrierClosure(crossing) == 0); i++) {
            world.Update(1d / 30);
            float closure = l.BarrierClosure(crossing);
            Assert.InRange(closure, 0, 1);
            between |= closure is > 0 and < 1;
            down |= closure == 1;
        }
        Assert.True(between && down);
        Assert.Equal(0, l.BarrierClosure(crossing));
    }

    [Fact]
    public void AStationBesideACompartmentPlacesItsLanding()
    {
        using var world = new GameWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        var l = world.Logistics;
        Assert.True(l.DefineCompartment([164, 180, 181, 165]), l.Status);
        var (tile, end, beyond) = l.Compartments[0].Tiles.SelectMany(t => new[] { 1, -1 }.Select(d => (t, t + d, t + 2 * d)))
            .First(c => l.CompartmentAt(c.Item2) == null && l.CompartmentAt(c.Item3) == null && c.Item3 / 16 == c.t / 16);
        Build(world, l.PlanTrack(end, beyond));
        var plan = l.PlanStation(end, tile);
        Assert.Equal(tile, plan.From);
        Assert.Null(l.StackAt(tile));
        Build(world, plan);
        Assert.NotNull(l.StackAt(tile));
        Assert.Equal(tile, Assert.Single(l.UnfinishedTracks).From);

        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        world.Load(save);
        world.ExecutePendingCommands();
        Assert.Equal(tile, Assert.Single(world.Logistics.UnfinishedTracks).From);
    }

    [Fact]
    public void ThePlanNamesItsSwitchesAndDiamonds()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        Assert.Equal([(Switch, false)], l.PlanTrack(Switch, 147).Junctions);
        Assert.Equal([(118, true)], l.PlanTrack(116, 121).Junctions);
        Assert.Empty(l.PlanTrack(161, 164).Junctions);
    }
}
