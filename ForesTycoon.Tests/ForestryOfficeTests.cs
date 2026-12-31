using System.Text.Json;

namespace ForesTycoon.Tests;

[SpeciesBook]
public class ForestryOfficeTests
{
    private static int Rows(GameWorld world) => world.Map.Settings.TileRows;
    private static int Tile(GameWorld world, int x, int y) => x * Rows(world) + y;
    private static int[] Rect(GameWorld world, int x0, int y0, int x1, int y1) =>
        [Tile(world, x0, y0), Tile(world, x1, y0), Tile(world, x1, y1), Tile(world, x0, y1)];

    /// <summary>A flat estate: a gravel road along y = 2, the office above it, a compartment by the road and one far away.</summary>
    private static GameWorld Estate(bool office = true)
    {
        var world = FoundationPersistenceTests.FlatWorld();
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(34, 210, RoadPaving.Macadam);
        if (office) world.QueuePlaceForestryOffice(67);
        world.QueueCompartment(Rect(world, 8, 3, 10, 5));
        world.QueueCompartment(Rect(world, 8, 10, 10, 13));
        world.ExecutePendingCommands();
        return world;
    }

    private static void RunUntilReady(GameWorld world, int maxSteps = 20000)
    {
        for (int i = 0; i < maxSteps && world.Logistics.ReadyOrders.Count == 0; i++) world.Logistics.Update(1d / 30);
    }

    [Fact]
    public void AnOfficeAtACornerCanBeTurnedToEitherRoad()
    {
        using var world = Estate(office: false);
        world.Map.BuildRoadTilePath(Tile(world, 3, 2), Tile(world, 3, 8), RoadPaving.Macadam);
        int site = Tile(world, 4, 3);
        // Sides count from the road below: only the two with a road can be the front.
        Assert.Equal(4, world.NextFront(site, 2, 1)); Assert.Equal(1, world.NextFront(site, 2, 4));
        world.QueuePlaceForestryOffice(site, 4); world.ExecutePendingCommands();
        var office = Assert.Single(world.Logistics.Offices);
        Assert.Equal((2, 3 * MathF.PI / 2), world.Map.PlotAt(office.Position.X, office.Position.Y));
        Assert.All(world.Map.GatesOf(office.Footprint), g => Assert.Equal(3, g.Road / Rows(world)));
        DemolitionTests.AssertSaves(world);
    }

    [Fact]
    public void OfficeIsBuiltByTheRoadWithItsForesters()
    {
        using var world = Estate();
        var office = Assert.Single(world.Logistics.Offices);
        Assert.Equal(2, office.Foresters.Count);
        Assert.True(world.Logistics.SupervisionActive);
        Assert.All(office.Foresters, f => Assert.Equal(ForesterPhase.Parked, f.Phase));
        Assert.Equal(world.Tuning[Tune.ForestryOfficePrice], world.Expenses, 3);
    }

    [Fact]
    public void ConnectedCompartmentOrderWaitsForTheForesterThenRuns()
    {
        using var world = Estate();
        var parcel = world.Logistics.Compartments[0];
        Assert.Equal(CompartmentLink.Connected, world.Logistics.AccessOf(parcel).Link);
        world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.ForesterJobs);
        Assert.DoesNotContain(parcel.Tiles, t => world.Forest.TryGetPlantation(t, out _));

        world.Logistics.Update(1d / 30);
        var forester = Assert.Single(world.Logistics.Foresters, f => f.Job != null);
        Assert.Equal(ForesterPhase.Driving, forester.Phase);
        Assert.Empty(world.Logistics.ForesterJobs);

        RunUntilReady(world);
        Assert.Single(world.Logistics.ReadyOrders);
        Assert.Equal(ForesterPhase.Returning, forester.Phase);
        world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.ReadyOrders);
        Assert.Contains(parcel.Tiles, t => world.Forest.TryGetPlantation(t, out _));
    }

    [Fact]
    public void ACompartmentWithinTheBufferZoneOfARoadIsOpenedUp()
    {
        using var world = Estate();
        // Three tiles (47 m) from the macadam road at y = 2: off the network, but inside its 50 m buffer zone.
        world.QueueCompartment(Rect(world, 12, 5, 14, 7));
        world.ExecutePendingCommands();
        var parcel = world.Logistics.Compartments[^1];
        Assert.True(world.Logistics.InOverland(Tile(world, 12, 5)));
        Assert.False(world.Map.IsRoadTile(Tile(world, 12, 4)));
        var access = world.Logistics.AccessOf(parcel);
        Assert.Equal(CompartmentLink.Connected, access.Link);
        Assert.True(world.Map.IsRoadTile(access.Entrance));
        Assert.False(world.Logistics.InOverland(Tile(world, 12, 9)));
        // The reach lens reads the same zones.
        Assert.Equal(TileReach.Network, world.Logistics.ReachOf(Tile(world, 12, 2)));
        Assert.Equal(TileReach.Overland, world.Logistics.ReachOf(Tile(world, 12, 5)));
        Assert.Equal(TileReach.Closed, world.Logistics.ReachOf(Tile(world, 12, 9)));

        world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        RunUntilReady(world);
        world.ExecutePendingCommands();
        Assert.Contains(parcel.Tiles, t => world.Forest.TryGetPlantation(t, out _));
    }

    [Fact]
    public void TheRoadPreviewShowsTheGroundAndCompartmentsTheRoadOpensUp()
    {
        using var world = Estate();
        var l = world.Logistics;
        int count = world.Map.Settings.TileRows * world.Map.Settings.TileColumns;
        var before = Enumerable.Range(0, count).Where(l.InOverland).ToHashSet();
        // A dirt spur from the road at y = 2 to y = 9 reaches the far compartment at y = 10..13.
        int from = Tile(world, 9, 2), to = Tile(world, 9, 9);
        var opens = RoadNetworkPlan.Inspect(world, from, to, RoadPaving.Dirt).Opens;
        Assert.Equal(1, opens.Compartments);
        Assert.True(opens.Tiles > 0);

        world.Map.BuildRoadTilePath(from, to, RoadPaving.Dirt);
        var opened = Enumerable.Range(0, count).Where(t => l.InOverland(t) && !before.Contains(t) && l.ReachOf(t) == TileReach.Overland).ToList();
        Assert.Equal(opens.Tiles, opened.Count);
        Assert.True(l.AccessOf(l.Compartments[1]).Entrance >= 0);
    }

    [Fact]
    public void UnconnectedCompartmentIsRefusedWithTheReason()
    {
        using var world = Estate();
        var far = world.Logistics.Compartments[1];
        Assert.Equal(CompartmentLink.NoRoad, world.Logistics.AccessOf(far).Link);
        world.QueueCompartmentOrder(far.Tiles[0], CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.ForesterJobs);
        Assert.Equal(ForestryActionResult.NoAccess, world.LastForestryAction);
        Assert.Contains("útkapcsolat", world.Logistics.Status);
    }

    [Fact]
    public void ReachLimitsTheOfficeAndANewRoadOpensTheForest()
    {
        using var world = Estate();
        var project = world.RuleProjectDocument;
        project.Tuning["ForesterReachTiles"] = 2;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        Assert.Equal(CompartmentLink.TooFar, world.Logistics.AccessOf(world.Logistics.Compartments[0]).Link);

        var far = world.Logistics.Compartments[1];
        Assert.Equal(CompartmentLink.NoRoad, world.Logistics.AccessOf(far).Link);
        world.Map.BuildRoadTilePath(Tile(world, 9, 2), Tile(world, 9, 9), RoadPaving.Dirt);
        project.Tuning["ForesterReachTiles"] = 80;
        world.QueueRuleProject(project);
        world.ExecutePendingCommands();
        Assert.Equal(CompartmentLink.Connected, world.Logistics.AccessOf(far).Link);
    }

    [Fact]
    public void EstateWithoutOfficeKeepsImmediateOrders()
    {
        using var world = Estate(office: false);
        Assert.False(world.Logistics.SupervisionActive);
        var parcel = world.Logistics.Compartments[0];
        world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.ExecutePendingCommands();
        Assert.Empty(world.Logistics.ForesterJobs);
        Assert.Contains(parcel.Tiles, t => world.Forest.TryGetPlantation(t, out _));
    }

    [Fact]
    public void SaveWithAForesterOnTheRoadRestoresTheSameState()
    {
        using var world = ClassicPace.Apply(Estate());
        var parcel = world.Logistics.Compartments[0];
        world.QueueCompartmentOrder(parcel.Tiles[0], CompartmentWork.Plant, (int)ForestSpecies.Oak);
        world.QueueHireForester(world.Logistics.Offices[0].Id);
        world.ExecutePendingCommands();
        Assert.Equal(3, world.Logistics.Offices[0].Foresters.Count);
        for (int i = 0; i < 10; i++) world.Update(1d / 30);
        Assert.Contains(world.Logistics.Foresters, f => f.Phase == ForesterPhase.Driving);
        using var save = new MemoryStream(); world.Save(save); save.Position = 0;
        using var restored = new GameWorld(TerrainSettings.Default.WithNodeSize(17, 42), enableRendering: false);
        restored.Load(save);
        Assert.Equal(JsonSerializer.Serialize(world.CaptureCheckpoint()), JsonSerializer.Serialize(restored.CaptureCheckpoint()));
        var moving = restored.Logistics.Foresters.Single(f => f.Phase == ForesterPhase.Driving);
        Assert.NotNull(moving.Job);
    }

    [Fact]
    public void InterofficeDriverReturnsAfterReloadAndResumesNormalWorkIfDestinationIsRemoved()
    {
        using var world = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(33, 42), (_, _) => 4));
        world.Forest.Clear();
        world.Map.BuildRoadTilePath(2 * 32 + 5, 28 * 32 + 5, RoadPaving.Asphalt);
        var l = world.Logistics;
        foreach (int x in new[] { 4, 22 }) {
            var placed = new WorkResult<bool>();
            SimulationWork.Complete(l.PlaceOfficeWork(x * 32 + 6, placed));
            Assert.True(placed.Value, l.Status);
        }
        var car = l.Foresters.First();
        car.ShuttleOffice = l.Offices[1].Id;
        car.CruiseLimit = .55;
        for (int i = 0; i < 10; i++) world.Update(1d / 30);
        Assert.Equal(ForesterPhase.Driving, car.Phase);
        using var save = new MemoryStream();
        world.Save(save);
        save.Position = 0;
        using var copy = new SimulationWorld(TerrainSettings.Default.WithNodeSize(17, 42));
        copy.Load(save);
        l = copy.Logistics;
        car = l.Foresters.First();
        Assert.Equal(l.Offices[1].Id, car.ShuttleOffice);
        Assert.Equal(.55, car.CruiseLimit);
        for (int i = 0; i < 3000 && car.Phase != ForesterPhase.Returning; i++) copy.Update(1d / 30);
        Assert.Equal(ForesterPhase.Returning, car.Phase);
        l.RemoveOffice(l.Offices[1]);
        Assert.Equal(0, car.ShuttleOffice);
        Assert.Equal(0, car.CruiseLimit);
        for (int i = 0; i < 3000 && car.Phase != ForesterPhase.Parked; i++) copy.Update(1d / 30);
        Assert.Equal(ForesterPhase.Parked, car.Phase);
    }

    [Fact]
    public void SurveyIsRecordedWhenTheCompartmentIsRegisteredAndOnRequest()
    {
        using var world = Estate(office: false);
        var parcel = world.Logistics.Compartments[0];
        Assert.Single(world.Logistics.SurveysOf(parcel.Number));
        world.QueueSurvey(parcel.Tiles[0]);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.SurveysOf(parcel.Number));   // same forest year: replaced, not duplicated
    }

    [Fact]
    public void ForecastPassesThroughTheSurveyAndGrowsTowardTheSpeciesSize()
    {
        var survey = new StandSurvey(100, 12, 14, 150, 18, 1200, .9f, .05f, 30, ForestSpecies.Oak);
        var plain = StandForecast.Forecast(survey, 50);
        var thinned = StandForecast.Forecast(survey, 50, thinned: true);
        Assert.Equal(51, plain.Count);
        Assert.Equal(12, plain[0].MeanHeight, 3);
        Assert.Equal(14, plain[0].MeanDiameterCm, 3);
        for (int i = 1; i < plain.Count; i++) {
            Assert.True(plain[i].MeanHeight >= plain[i - 1].MeanHeight);
            Assert.True(plain[i].StemsPerHa <= plain[i - 1].StemsPerHa);
        }
        Assert.True(plain[^1].MeanHeight < ForestSpeciesTraits.For(ForestSpecies.Oak).MatureHeight + 12);
        Assert.True(thinned[^1].MeanDiameterCm > plain[^1].MeanDiameterCm);
        Assert.True(thinned[0].StemsPerHa < plain[0].StemsPerHa);
    }

    [Fact]
    public void RecommendationFollowsTheStandState()
    {
        Assert.Null(StandForecast.Recommend(null, false, false, false).Work);
        Assert.Equal(CompartmentWork.Plant, StandForecast.Recommend(new(1, 0, 0, 0, 0, 10, 1, 0, 0, ForestSpecies.None), false, false, false).Work);
        Assert.Equal(CompartmentWork.BuildFence, StandForecast.Recommend(new(1, 3, 2, 5, 1, 3000, .8f, .5f, 5, ForestSpecies.Oak), false, false, false).Work);
        Assert.Equal(CompartmentWork.Tend, StandForecast.Recommend(new(1, 3, 2, 5, 1, 3000, .9f, .05f, 5, ForestSpecies.Oak), false, false, false).Work);
        Assert.Equal(CompartmentWork.Thin, StandForecast.Recommend(new(1, 14, 18, 200, 30, 1500, .9f, .05f, 35, ForestSpecies.Oak), false, false, false).Work);
        Assert.Equal(CompartmentWork.Harvest, StandForecast.Recommend(new(1, 28, 40, 400, 35, 280, .9f, .05f, 90, ForestSpecies.Oak), false, false, false).Work);
    }

    [Fact]
    public void SuggestionsCoverFreeForestWithRegistrableBoundaries()
    {
        using var world = Estate();
        var proposals = CompartmentSuggester.Suggest(world);
        Assert.NotEmpty(proposals);
        var used = new HashSet<int>();
        foreach (var p in proposals) {
            Assert.True(p.Tiles.Length >= CompartmentSuggester.DefaultMinTiles);
            Assert.All(p.Tiles, t => Assert.Null(world.Logistics.CompartmentAt(t)));
            Assert.All(p.Tiles, t => Assert.False(world.IsRoadTile(t)));
            Assert.All(p.Tiles, t => Assert.True(used.Add(t)));
            Assert.True(CompartmentAndFreightTests.Convex(p.Corners, world.Map.Settings.TileRows));
            Assert.Contains(p.Tiles, world.Logistics.InOverland);
        }
        int before = world.Logistics.Compartments.Count;
        var first = proposals[0];
        world.QueueCompartment(first.Corners);
        world.ExecutePendingCommands();
        Assert.Equal(before + 1, world.Logistics.Compartments.Count);
        Assert.Equal(first.Tiles.Order(), world.Logistics.Compartments[^1].Tiles.Order());
        Assert.DoesNotContain(CompartmentSuggester.Suggest(world), p => p.Tiles.Intersect(first.Tiles).Any());
    }

    [Fact]
    public void ConcavePatchSplitsIntoConvexPiecesThatFillBack()
    {
        const int rows = 16;
        // An L: a 4×2 bar along x and a 2×4 leg along y.
        var l = new HashSet<int>();
        for (int x = 2; x < 6; x++) for (int y = 2; y < 4; y++) l.Add(x * rows + y);
        for (int x = 2; x < 4; x++) for (int y = 4; y < 6; y++) l.Add(x * rows + y);
        var pieces = CompartmentSuggester.ConvexPieces(l, 16, rows, 3);
        // The inner corner of the L may stay free; everything else is split without overlap.
        Assert.Equal(pieces.Sum(p => p.Count), pieces.SelectMany(p => p).Distinct().Count());
        Assert.True(pieces.Sum(p => p.Count) >= l.Count - 2);
        Assert.All(pieces.SelectMany(p => p), t => Assert.Contains(t, l));
        foreach (var p in pieces) {
            var corners = ForestBoundary.ConvexHull(p, rows);
            Assert.True(CompartmentAndFreightTests.Convex(corners, rows));
            Assert.True(ForestBoundary.TryFill(corners, 16, rows, out var filled));
            Assert.Equal(p.Order(), filled.Order());
        }
    }

    [Fact]
    public void TileOutlineIsOneClosedInsetLoopWithRoundedCorners()
    {
        const int rows = 16;
        // An L (one inner corner): a 3×1 bar along x and a 1×3 leg along y sharing tile (2,2).
        int[] tiles = [2 * rows + 2, 3 * rows + 2, 4 * rows + 2, 2 * rows + 3, 2 * rows + 4];
        var spans = ForestBoundary.TileOutline(tiles, rows).ToList();
        Assert.All(spans, s => Assert.True(s.U0 is >= 0 and <= 1 && s.V0 is >= 0 and <= 1 && s.U1 is >= 0 and <= 1 && s.V1 is >= 0 and <= 1));
        // Spans stay in the owned tiles, but the inner arc bulges into the empty tile (3,3) across the L's bend.
        Assert.All(spans, s => Assert.Contains(s.Tile, tiles.Append(3 * rows + 3)));
        // Every end meets exactly one other end: one closed loop.
        var ends = spans.SelectMany(s => new[] { (MathF.Round(s.Tile / rows + s.U0, 3), MathF.Round(s.Tile % rows + s.V0, 3)),
            (MathF.Round(s.Tile / rows + s.U1, 3), MathF.Round(s.Tile % rows + s.V1, 3)) }).ToList();
        Assert.All(ends.GroupBy(e => e), g => Assert.Equal(2, g.Count()));
        // The line runs on the tile edges; only an arc leaves them, by a quarter of its radius at most.
        Assert.All(ends, e => Assert.True(Math.Min(Math.Abs(e.Item1 - MathF.Round(e.Item1)), Math.Abs(e.Item2 - MathF.Round(e.Item2))) < .042f));
        // Corners are arcs: the sharp corner of the L's outer bend is not on the line.
        Assert.DoesNotContain(ends, e => Math.Abs(e.Item1 - 2f) < .01f && Math.Abs(e.Item2 - 2f) < .01f);
    }

    [Theory]
    // With inset ε = .002 and r = .15 each arc cuts or adds r²/6 = .00375.
    // A 3×3 square: (3 - 2ε)² less four corner arcs. Its middle tile stays whole.
    [InlineData(new[] { 0, 1, 2, 16, 17, 18, 32, 33, 34 }, 2.996 * 2.996 - 4 * .00375)]
    // The L: a 2.996 × .996 bar and a .996 × 2 leg, five convex arcs cut, the inner arc adds one back.
    [InlineData(new[] { 34, 50, 66, 35, 36 }, 2.996 * .996 + .996 * 2 - 5 * .00375 + .00375)]
    public void InsetFillCoversExactlyTheGroundInsideTheRoundedLine(int[] tiles, double expected)
    {
        const int rows = 16;
        var fill = ForestBoundary.InsetFill(tiles, rows);
        double area = tiles.Length - fill.Keys.Count(tiles.Contains);
        foreach (var triangles in fill.Values) {
            Assert.All(triangles, c => Assert.InRange(c, -1e-4f, 1 + 1e-4f));
            for (int t = 0; t < triangles.Length; t += 6)
                area += Math.Abs((triangles[t+2] - triangles[t]) * (triangles[t+5] - triangles[t+1]) - (triangles[t+3] - triangles[t+1]) * (triangles[t+4] - triangles[t])) / 2;
        }
        // The arcs are six-piece polylines, a few thousandths short of the true curve.
        Assert.Equal(expected, area, .002);
    }

    [Fact]
    public void BulldozerFellsToAStackCutsRoadsAndDemolishesTheDepot()
    {
        using var world = Estate(office: false);
        world.QueuePlaceDepot(67);
        world.ExecutePendingCommands();
        Assert.Single(world.Logistics.Depots);
        int treeTile = Tile(world, 5, 8);
        world.Forest.IndividualTrees.Create(treeTile, new ForestStand(ForestSpecies.Oak, 60, .7f, 1), 0, 42, authoredCount: 1);
        Assert.True(world.Forest.HasPhysicalObjects(treeTile));
        double before = world.Expenses;

        var plan = world.PlanBulldoze(Tile(world, 4, 1), Tile(world, 13, 8), BulldozeFilter.All);
        Assert.True(plan.Risky);
        Assert.Contains(treeTile, plan.Trees);
        Assert.NotEmpty(plan.Roads);
        Assert.Single(plan.Depots);

        world.QueueBulldoze(Tile(world, 4, 1), Tile(world, 13, 8), BulldozeFilter.All);
        world.ExecutePendingCommands();
        Assert.False(world.Forest.HasPhysicalObjects(treeTile));
        Assert.Contains(world.Logistics.Stacks, s => s.Volume > 0);
        Assert.DoesNotContain(plan.Roads, world.IsRoadTile);
        Assert.Empty(world.Logistics.Depots);
        Assert.Empty(world.Logistics.Trucks);
        Assert.Empty(world.Logistics.Machines);
        Assert.All(plan.Depots[0].Footprint, t => Assert.False(world.Map.IsBuildingTile(t)));
        Assert.True(world.Expenses > before);

        var onlyTrees = world.PlanBulldoze(Tile(world, 0, 0), Tile(world, 16, 16), BulldozeFilter.Trees);
        Assert.Empty(onlyTrees.Roads);
    }
}
