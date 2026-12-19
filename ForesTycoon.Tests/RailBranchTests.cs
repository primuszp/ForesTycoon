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
    public void ATrainWaitsForATruckOnALevelCrossingThatThenStaysClosedForIt()
    {
        using var world = WithTrunk();
        var l = world.Logistics;
        world.QueueRoadPath(116, 120, false, RoadPaving.Macadam);
        l.StackAt(TrunkLanding).Add(30, 450);
        world.QueueRailService(TrunkLanding, true);
        world.ExecutePendingCommands();
        var train = l.Railways.Single();
        const int crossing = 118, at = 4; // the trunk's index of the crossing
        // A truck breaks down on the crossing.
        var truck = l.Vehicles.SpawnTransit([116, 117, 118, 119, 120]);
        for (int i = 0; i < 300 && !l.Vehicles.Occupies(crossing); i++) world.Update(1d / 30);
        truck.Broken = true;
        double reach = ForestryLogistics.TrainReach + .5;
        for (int i = 0; i < 30 * 120; i++) {
            world.Update(1d / 30);
            Assert.True(at - train.Position > reach, $"the train ran onto the crossing at step {i}");
        }
        Assert.True(train.Cargo > 0 && l.CrossingClosed(crossing), "a loaded train stands closing the crossing");

        // Repaired, the truck clears the crossing and the train runs over it; a second truck now stops before it.
        truck.Broken = false;
        Vehicle? second = null;
        bool stopped = false;
        for (int i = 0; i < 30 * 600 && train.Delivered == 0; i++) {
            world.Update(1d / 30);
            if (second == null && truck.TransitArrived) second = l.Vehicles.SpawnTransit([120, 119, 118, 117, 116]);
            bool covered = Math.Abs(at - train.Position) <= reach;
            Assert.False(covered && l.Vehicles.Occupies(crossing), $"a truck and the train on the crossing at step {i}");
            stopped |= second != null && covered && second.TrafficReason == "Zárt sorompó" && second.CurrentSpeed == 0;
        }
        Assert.True(train.Delivered > 0);
        Assert.True(stopped, "the second truck waited at the closed crossing");
    }
}
