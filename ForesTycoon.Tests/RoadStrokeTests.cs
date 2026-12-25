namespace ForesTycoon.Tests;

/// <summary>The road and rail tools turn where the player asks and chain strokes like a city builder.</summary>
[SpeciesBook]
public sealed class RoadStrokeTests
{
    // 17 nodes: 16 tiles a row, tile = u * 16 + v. From (2,2) to (6,5) the natural route turns at (6,2).
    private const int Start = 34, End = 101, NaturalCorner = 98, CrossCorner = 37;

    private static SimulationWorld OpenGround()
    {
        var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        world.Forest.Clear();
        return world;
    }

    [Fact]
    public void BendChoosesWhichLegComesFirstAndNaturalKeepsTheOldRoute()
    {
        using var world = OpenGround();
        var map = world.Map;
        Assert.Equal(RoadBend.UFirst, map.ResolveBend(Start, End, RoadBend.Natural));
        Assert.Equal(RoadBend.VFirst, map.BendToward(Start, Start + 1));
        Assert.Equal(RoadBend.UFirst, map.BendToward(Start, Start + 16));
        Assert.Equal(RoadBend.Natural, map.BendToward(Start, Start + 17));
        Assert.True(map.StrokeBends(Start, End));
        Assert.False(map.StrokeBends(Start, Start + 5));

        Assert.Equal(map.BuildRoadPlan(map.Tiles[Start], map.Tiles[End]).Select(s => s.TileId),
            map.BuildRoadPlan(map.Tiles[Start], map.Tiles[End], bend: RoadBend.UFirst).Select(s => s.TileId));
        var crossed = map.BuildRoadPlan(map.Tiles[Start], map.Tiles[End], bend: RoadBend.VFirst);
        Assert.Contains(crossed, s => s.TileId == CrossCorner);
        Assert.DoesNotContain(crossed, s => s.TileId == NaturalCorner);
        Assert.Equal(8, crossed.Count);

        world.QueueRoadPath(Start, End, false, RoadPaving.Macadam, RoadBend.VFirst);
        world.ExecutePendingCommands();
        Assert.True(map.IsRoadTile(CrossCorner));
        Assert.False(map.IsRoadTile(NaturalCorner));
        // The corner joins both legs: one curve, no stubs.
        Assert.Equal(2, System.Numerics.BitOperations.PopCount((uint)map.GetNetworkEdges(CrossCorner)));
        // The builders stand at the road's end, looking along its last leg; taking a road away brings none.
        map.TryGetRoadTileCenter(End, out var end); map.TryGetRoadTileCenter(CrossCorner, out var corner);
        var works = world.PresentedEffects.Active.Single(e => e.Kind == ForesTycoon.Effects.WorldEffectKind.RoadWorks);
        Assert.Equal(end, works.Position);
        Assert.True(OpenTK.Mathematics.Vector2.Dot(works.Heading.Xy, (end.Xy - corner.Xy).Normalized()) > .99f);
        world.QueueRoadPath(Start, End, true, RoadPaving.Macadam, RoadBend.VFirst);
        world.ExecutePendingCommands();
        Assert.Single(world.PresentedEffects.Active, e => e.Kind == ForesTycoon.Effects.WorldEffectKind.RoadWorks);
    }

    [Fact]
    public void BendSurvivesTheCommandJournalAndOldRecordsStayNatural()
    {
        var command = new RoadPathCommand(Start, End, false, RoadPaving.Dirt, RoadBend.VFirst);
        var record = command.ToRecord(7);
        Assert.Equal((int)RoadBend.VFirst, record.D);
        Assert.Equal(record, WorldCommandFactory.Create(record).ToRecord(7));
        // Strokes recorded before the choice existed carry D = 0 and keep their route.
        var old = new WorldCommandRecord(7, WorldCommandKind.RoadPath, Start, End, (int)RoadPaving.Asphalt, 0, false);
        Assert.Equal(old, WorldCommandFactory.Create(old).ToRecord(7));
        Assert.Throws<InvalidOperationException>(() => WorldCommandFactory.Create(old with { D = 9 }));
    }

    [Fact]
    public void RemovalFollowsTheSameBendAsTheRoadItTakesAway()
    {
        using var world = OpenGround();
        var map = world.Map;
        world.QueueRoadPath(Start, End, false, RoadPaving.Macadam, RoadBend.VFirst);
        world.ExecutePendingCommands();
        Assert.DoesNotContain(map.BuildRoadPlan(map.Tiles[Start], map.Tiles[End], remove: true, bend: RoadBend.UFirst),
            s => s.TileId == NaturalCorner);
        world.QueueRoadPath(Start, End, true, RoadPaving.Asphalt, RoadBend.VFirst);
        world.ExecutePendingCommands();
        Assert.Equal(0, world.Map.RoadCount);
    }

    [Fact]
    public void RailTrackTakesTheChosenBendAndOldPlansOmitIt()
    {
        using var world = OpenGround();
        var natural = world.Logistics.PlanTrack(Start, End);
        var crossed = world.Logistics.PlanTrack(Start, End, RoadBend.VFirst);
        Assert.Null(natural.Problem);
        Assert.Null(crossed.Problem);
        Assert.Contains(NaturalCorner, natural.Tiles);
        Assert.Contains(CrossCorner, crossed.Tiles);
        Assert.Equal(RoadBend.VFirst, crossed.Edit!.Bend);
        Assert.DoesNotContain("Bend", System.Text.Json.JsonSerializer.Serialize(natural));
        string json = System.Text.Json.JsonSerializer.Serialize(crossed);
        Assert.Equal(RoadBend.VFirst, System.Text.Json.JsonSerializer.Deserialize<RailPlan>(json)!.Edit!.Bend);
    }
}
