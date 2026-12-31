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
    public void RibbonEndsAtArrowBaseOnASlope()
    {
        OpenTK.Mathematics.Vector3[] points = [new(0,0,0), new(1,0,1), new(2,0,2), new(2.5f,0,2.5f)];
        int last = Terrain.TrimArrow(points, 1);
        Assert.Equal(2, last);
        Assert.Equal(new OpenTK.Mathematics.Vector3(1.5f,0,1.5f), points[last]);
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
        Assert.DoesNotContain(world.PresentedEffects.Active, e => e.Kind == Effects.WorldEffectKind.RoadWorks);
        using var terrain = new Terrain(map, deferGeometry: true);
        terrain.PrepareRoadWorks(world.PresentedEffects, 1);
        Assert.All(crossed, s => Assert.True(terrain.IsPaved(s.TileId)));
        world.QueueRoadPath(Start, End, true, RoadPaving.Macadam, RoadBend.VFirst);
        world.ExecutePendingCommands();
        Assert.False(map.IsRoadTile(CrossCorner));
    }

    private static Effects.RoadWork Preview(SimulationWorld world, int end, int[] fresh)
    {
        var map = world.Map;
        var path = new Effects.RoadWork(map.BuildRoadPlan(map.Tiles[Start], map.Tiles[end], bend: RoadBend.VFirst)
            .Select(s => s.TileId).ToArray(), fresh);
        world.PresentedEffects.Spawn(Effects.WorldEffectKind.RoadWorks, default, path.Duration, road: path);
        return path;
    }

    [Fact]
    public void EditorPreviewFollowsTheChosenBend()
    {
        using var world = OpenGround();
        var map = world.Map;
        world.QueueRoadPath(Start, End, false, RoadPaving.Macadam, RoadBend.VFirst);
        world.ExecutePendingCommands();
        map.TryGetRoadTileCenter(End, out var end);
        var path = Preview(world, End, Enumerable.Range(0, 8).ToArray());
        var (dozer, truck) = path.Positions(.5f);
        Assert.True(dozer > truck && truck > 0);
        Assert.Equal(0, path.Positions(0).Dozer, 4);
        float cruise = path.Positions(.51f).Dozer - dozer;
        Assert.True(path.Positions(.01f).Dozer < cruise * .3f);
        Assert.True(path.Last - path.Positions(.99f).Tipper < cruise * .3f);
        Assert.Equal(path.Tiles.Length - 1, path.Positions(1).Tipper, 4);
        Assert.True(ForestMachineRenderer.TryRoadBuilder(map, path, 0, out var first));
        Assert.True(ForestMachineRenderer.TryRoadBuilder(map, path, 3, out var turn));
        Assert.True(ForestMachineRenderer.TryRoadBuilder(map, path, 7, out var last));
        Assert.True(first.Row0.Y > .99f && last.Row0.X > .99f && turn.Row0.X > .5f && turn.Row0.Y > .5f);
        Assert.Equal(1, turn.Row0.Xyz.Length, 4);
        Assert.Equal(end.Xy, last.Row3.Xy);
        var restored = new ForesTycoon.Effects.WorldEffectSystem();
        restored.Restore(world.PresentedEffects.Capture());
        Assert.Equal(path.Tiles, restored.Active.Single(e => e.Road != null).Road!.Tiles);
        world.VehicleState.Spawn(map.FindNetworkPath(End, Start));
        Assert.False(ForestMachineRenderer.TryRoadBuilder(map, path, 7, out _));
        world.QueueRoadPath(Start, End, true, RoadPaving.Macadam, RoadBend.VFirst);
        world.ExecutePendingCommands();
        Assert.Single(world.PresentedEffects.Active, e => e.Kind == ForesTycoon.Effects.WorldEffectKind.RoadWorks);
        Assert.False(ForestMachineRenderer.TryRoadBuilder(map, path, 7, out _));
    }

    [Fact]
    public void BothRoadBuildersSteerOnTheSameStrokeAndKeepTheirRunningGearOnTheSurface()
    {
        using var world = OpenGround();
        world.QueueRoadPath(Start, End, false, RoadPaving.Macadam, RoadBend.VFirst);
        world.ExecutePendingCommands();
        var road = Preview(world, End, Enumerable.Range(0, 8).ToArray());
        double steering = 0, differential = 0;
        for (int i = 1; i < 100; i++) {
            var (lead, follow) = road.Positions(i / 100f);
            var dozer = road.Rig(true, i / 100f);
            var tipper = road.Rig(false, i / 100f);
            if (dozer != null) {
                Assert.Equal(SteeringGeometry.Tracked, dozer.Profile.Steering);
                var wheels = dozer.Wheels();
                differential = Math.Max(differential, Math.Abs(wheels[0].Roll - wheels[1].Roll));
                Assert.Equal(4, dozer.Capture().Suspension.Length);
            }
            if (tipper != null) {
                steering = Math.Max(steering, Math.Abs(tipper.Steer));
                Assert.Equal(6, tipper.Capture().Suspension.Length);
            }
            if (dozer != null && tipper != null) {
                Assert.True(lead > follow);
                Assert.True((dozer.Units[0].Axle - tipper.Units[0].Axle).Length > 8);
            }
        }
        Assert.True(differential > .3 && steering > .15);
        Assert.Null(road.Rig(false, 0));
    }

    [Fact]
    public void OneTileRoadRepairsUseTheSameRunningGearAfterReload()
    {
        using var world = OpenGround();
        var map = world.Map;
        map.BuildRoadTilePath(Start, Start + 2, RoadPaving.Dirt);
        var road = new Effects.RoadWork([Start + 1], [0]);
        world.PresentedEffects.Spawn(Effects.WorldEffectKind.RoadWorks, default, road.Duration, road: road);
        var copy = new Effects.WorldEffectSystem(map, world.Logistics);
        var state = world.PresentedEffects.Capture();
        copy.Restore(System.Text.Json.JsonSerializer.Deserialize<Effects.EffectCheckpoint[]>(System.Text.Json.JsonSerializer.Serialize(state)));
        var restored = copy.Active.Single(e => e.Road != null).Road;
        foreach (bool blade in new[] { true, false }) {
            float at = road.Progress(blade, .5f);
            var rig = road.Rig(blade, at);
            Assert.NotNull(rig);
            Assert.Equal(rig.Units[0], restored.Rig(blade, at).Units[0]);
            Assert.Contains(rig.Wheels(), w => Math.Abs(w.Roll) > .01);
        }
    }

    [Fact]
    public void ConstructionLeavesTheExistingRoadVisibleAndFollowsBothPasses()
    {
        using var world = OpenGround();
        var map = world.Map;
        map.BuildRoadTilePath(Start, Start + 1);
        world.QueueRoadPath(Start, Start + 4, false, RoadPaving.Asphalt);
        world.ExecutePendingCommands();
        Preview(world, Start + 4, [2, 3, 4]);
        var works = world.PresentedEffects.Active.Single(e => e.Road != null);
        var path = works.Road!;
        Assert.Equal(new[] { 2, 3, 4 }, path.Fresh);
        Assert.True(works.LifetimeSeconds < 4);
        var (dozer, tipper) = path.Positions(.5f);
        Assert.True(dozer > 2 && tipper < 2);
        using var terrain = new Terrain(map, deferGeometry: true);
        world.PresentedEffects.Update(works.LifetimeSeconds * .5);
        terrain.PrepareRoadWorks(world.PresentedEffects, 1);
        Assert.True(terrain.IsPaved(Start + 1));
        Assert.True(terrain.IsGraded(Start + 2));
        Assert.False(terrain.IsPaved(Start + 2));
        Assert.False(terrain.IsGraded(Start + 4));
        world.PresentedEffects.Update(works.LifetimeSeconds);
        terrain.PrepareRoadWorks(world.PresentedEffects, 1);
        Assert.True(terrain.IsPaved(Start + 4));
        Assert.True(ForestMachineRenderer.TryRoadBuilder(map, path, dozer, out var front));
        Assert.True(ForestMachineRenderer.TryRoadBuilder(map, path, tipper, out var rear));
        Assert.True((front.Row3.Xyz - rear.Row3.Xyz).Length > 8 * WorldScale.MetresToWorld);
        Assert.False(ForestMachineRenderer.TryRoadBuilder(map, path, path.Positions(0).Tipper, out _));
    }

    private static int[] Area(TerrainMap map, int tile, int side)
    {
        Assert.True(map.TryGetBuildingFootprint(tile, side, out var area, out _));
        return area;
    }

    [Fact]
    public void ARoadReachesOnlyTheGateCellsOfABuilding()
    {
        using var world = OpenGround();
        var map = world.Map;
        map.BuildRoadTilePath(2, 162);
        int[] hall = Area(map, 51, 3), left = Area(map, 19, 2), right = Area(map, 99, 2), mill = Area(map, 131, 2);
        foreach (var (area, front, of) in new[] { (hall, 0, null), (left, 0, hall), (right, 0, hall), (mill, TerrainMap.EverySide, null) }) {
            map.SetBuildingGates(area, front, of);
            map.SetBuildingFootprint(area);
        }
        // Hall and lots in a row: every other cell is a gate. A plant opens every cell beside its road.
        int[] gates = [18, 50, 82, 114, 130, 146];
        for (int road = 18; road <= 146; road += 16) {
            Assert.Equal(gates.Contains(road) ? RoadEdge.EN : RoadEdge.None, map.GetVisibleArms(road) & RoadEdge.EN);
            Assert.Equal(RoadEdge.None, map.GetNetworkEdges(road) & RoadEdge.EN); // Drawn only: routes do not enter the yard.
        }
        Assert.Equal([50, 82], map.FindNetworkDocks(hall));
        Assert.Equal([18], map.FindNetworkDocks(left));
        map.ClearBuildingFootprint(hall);
        Assert.Equal(map.GetNetworkEdges(50), map.GetVisibleArms(50));
    }

    [Theory]
    [InlineData(114, 162)] [InlineData(162, 165)] [InlineData(117, 165)] [InlineData(114, 117)]
    public void ABuildingItsTimberAndItsGateTurnToTheRoad(int from, int to)
    {
        using var world = OpenGround();
        var map = world.Map;
        Assert.True(map.TryGetBuildingFootprint(131, 2, out var area, out var middle));
        map.BuildRoadTilePath(from, to);
        map.SetBuildingGates(area, TerrainMap.OneGate);
        map.SetBuildingFootprint(area);
        var (cell, road) = Assert.Single(map.GatesOf(area));
        Assert.True(map.TryGetTileCenter(cell, out var gate)); Assert.True(map.TryGetTileCenter(road, out var outside));
        var toRoad = (outside - gate).Normalized();
        var site = TimberFrames.Site(map, middle);
        Assert.Equal(1, OpenTK.Mathematics.Vector3.Dot(-site.Row1.Xyz, toRoad), 3);
        // The gate is at the left end of the front, the timber lies along the front inside the plot.
        Assert.Equal(-.5f * map.TileWidth, OpenTK.Mathematics.Vector3.Dot(gate - middle, site.Row0.Xyz), 3);
        Assert.Equal(.78f * map.TileWidth, OpenTK.Mathematics.Vector3.Dot(TimberFrames.Yard(map, middle).Row3.Xyz - middle, toRoad), 3);
    }

    [Fact]
    public void AYardFollowsTheBestRoadAtItsGatesAndKeepsThemOpen()
    {
        using var world = OpenGround();
        var map = world.Map;
        int[] hall = Area(map, 51, 3), office = Area(map, 131, 2);
        foreach (var (area, front) in new[] { (hall, 0), (office, TerrainMap.OneGate) }) {
            map.SetBuildingGates(area, front);
            map.SetBuildingFootprint(area);
        }
        Assert.Equal(RoadPaving.Dirt, map.YardPaving(hall)); // No road yet.
        foreach (var paving in new[] { RoadPaving.Dirt, RoadPaving.Macadam, RoadPaving.Asphalt }) {
            map.BuildRoadTilePath(2, 162, paving);
            Assert.Equal(paving, map.YardPaving(hall)); Assert.Equal(paving, map.YardPaving(office));
            Assert.Single(map.GatesOf(office));
            var yard = new EstateYards.Shape(map, hall, EstateYards.Plot.Hall, paving);
            Assert.Equal(2, yard.Gates);
            // Each mouth leaves the plot exactly as wide as the road; the verge between them stays green.
            var origin = yard.At(0, 0, 0);
            var border = yard.Ground().Where(v => v.Position.Y - origin.Y < 0).Select(v => (v.Position.X - origin.X) / yard.Tile).ToArray();
            float half = TerrainMap.SurfaceWidth(paving) / yard.Tile / 2;
            foreach (float gate in new[] { .5f, 2.5f }) {
                var mouth = border.Where(x => Math.Abs(x - gate) < .5f).ToArray();
                Assert.Equal(gate - half, mouth.Min(), 3); Assert.Equal(gate + half, mouth.Max(), 3);
            }
            Assert.DoesNotContain(border, x => x > 1 && x < 2);
            var front = yard.Borders().Where(border => border.Side == 0).ToArray();
            Assert.Equal(paving == RoadPaving.Dirt, front.Length == 0);
            Assert.All(front, border => { foreach (float gate in new[] { .5f, 2.5f }) Assert.False(border.From < gate && gate < border.To); });
            Assert.NotEmpty(yard.Edge());
            // The road's shoulder runs out to nothing where it meets the yard, which has none.
            using var terrain = new Terrain(map, deferGeometry: true);
            foreach (var (cell, road) in map.GatesOf(hall)) {
                int size = map.Settings.TileRows, side = cell - road == -1 ? 0 : cell - road == size ? 1 : cell - road == 1 ? 2 : 3;
                Assert.Equal(TerrainMap.SurfaceWidth(paving), terrain.RoadEnds(road, true)[side], 4);
                Assert.Equal(TerrainMap.CrownWidth(paving), terrain.RoadEnds(road, true)[(side + 1) % 4], 4);
            }
        }
        // Beside another building the fences run on past the shared edge until they meet; nothing stands between the two.
        int[] lot = Area(map, hall[^1] + 1, 2);
        map.SetBuildingFootprint(lot);
        var joined = new EstateYards.Shape(map, hall, EstateYards.Plot.Hall, RoadPaving.Asphalt).Borders();
        Assert.Contains(joined, border => border.Side == 1 && border.To > 3);
        var shared = Assert.Single(joined, border => border.Side == 2);
        Assert.InRange(shared.To, 2.01f, 2.1f);
        var plant = new EstateYards.Shape(map, office, EstateYards.Plot.Plant, RoadPaving.Asphalt);
        Assert.Equal(0, plant.Aprons);
        map.SetBuildingGates(office, TerrainMap.EverySide);
        Assert.Equal(1, new EstateYards.Shape(map, office, EstateYards.Plot.Plant, RoadPaving.Asphalt).Aprons);
    }

    [Fact]
    public void ASkidTrailIsNoArmOfTheRoadAndItsTracksRunOnAcrossTiles()
    {
        using var world = OpenGround();
        var map = world.Map;
        map.BuildRoadTilePath(2, 162);
        map.MarkSkidTrailPath(82, 86);
        Assert.Equal(RoadEdge.EN, map.GetNetworkEdges(82) & RoadEdge.EN); // Machines still turn off here.
        Assert.Equal(RoadEdge.NW | RoadEdge.SE, map.GetVisibleArms(82));
        Assert.Equal(RoadEdge.WS, map.GetVisibleArms(83) & RoadEdge.WS);
        using var terrain = new Terrain(map, deferGeometry: true);
        for (int track = 0; track < 5; track++) {
            Assert.Equal(terrain.Wander(83, 2, track), terrain.Wander(84, 0, track));
            Assert.Equal(terrain.Wander(83, 1, track), terrain.Wander(99, 3, track));
        }
        int Tracks(float wear) => Enumerable.Range(0, 5).Count(track => Terrain.TrackStrength(track, wear) > 0);
        Assert.Equal([0, 1, 3, 5], new[] { 0, .02f, .3f, .9f }.Select(Tracks));
    }

    [Fact]
    public void ABuildingNeverLosesARoadItsGatesCannotReach()
    {
        using var world = OpenGround();
        var map = world.Map;
        int[] hall = Area(map, 51, 3);
        map.BuildRoadTilePath(64, 66); // Ends at the middle cell.
        Assert.Equal([(67, 66)], map.FindGates(hall, 0));
        map.BuildRoadTilePath(101, 103); // A separate road touches one cell of another side.
        Assert.Equal([(67, 66), (85, 101)], map.FindGates(hall, 0).OrderBy(gate => gate.Cell));
        map.BuildRoadTilePath(66, 98); map.BuildRoadTilePath(98, 101); // Joined, the front alone is enough.
        Assert.Equal([(83, 82)], map.FindGates(hall, 1));
        Assert.Equal([(83, 99), (85, 101)], map.FindGates(hall, 2).OrderBy(gate => gate.Cell));
    }

    [Fact]
    public void OnlyTheClassAndAPassingPlaceChangeTheDrawnWidth()
    {
        using var world = OpenGround();
        var map = world.Map;
        map.BuildRoadTilePath(34, 210, RoadPaving.Dirt);
        map.BuildRoadTilePath(67, 69, RoadPaving.Asphalt);
        map.BuildRoadTilePath(178, 182, RoadPaving.Macadam);
        using var terrain = new Terrain(map, deferGeometry: true);
        Assert.Equal(3, TerrainMap.CountEdges(map.GetNetworkEdges(66)));
        foreach (int tile in map.RoadTiles)
            if (map.GetRoadPaving(tile).TwoLanes() || !map.RoadTiles.Any(next => map.GetRoadPaving(next).TwoLanes() && map.AreNetworkNeighbours(tile, next)))
                Assert.Equal(new OpenTK.Mathematics.Vector4(TerrainMap.SurfaceWidth(map.GetRoadPaving(tile))), terrain.RoadEnds(tile, false));
        for (int tile = 98; tile <= 146; tile += 16) map.SetPassingPlace(tile, true);
        OpenTK.Mathematics.Vector4 taper = terrain.RoadEnds(98, false), bay = terrain.RoadEnds(114, false);
        Assert.True(taper.Y > taper.W);
        Assert.Equal(taper.Y, bay.W, 5);
        float Width(float t) => Terrain.TransitionWidth(taper.W, taper.Y, t);
        Assert.InRange(Math.Abs(Width(.001f) - Width(0)), 0, .0001f);
        Assert.InRange(Math.Abs(Width(1) - Width(.999f)), 0, .0001f);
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
