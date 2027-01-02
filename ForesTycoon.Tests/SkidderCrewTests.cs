using System.Text.Json;
using System.Text.Json.Nodes;

namespace ForesTycoon.Tests;

/// <summary>The cable skidder and its crew: sent into a marked stand, they bring its timber to the landing as whole stems.</summary>
[SpeciesBook]
public sealed class SkidderCrewTests
{
    // A road runs along u at v = 5 with the yard and the mill beside it. The oak stand lies six tiles off the road.
    private const int Side = 24, Road = 5, Depot = 3 * Side + 6, Mill = 17 * Side + 6;
    private static int Tile(int u, int v) => u * Side + v;
    private static readonly int[] Stand = [.. from u in Enumerable.Range(10, 3) from v in Enumerable.Range(11, 3) select Tile(u, v)];

    private sealed record Scene(TerrainMap Map, ForestSystem Forest, ForestryLogistics Logistics, VehicleSystem Vehicles, ForestMachine Skidder)
    {
        internal SkidderCrew Crew => Skidder.Crew;
        internal HarvestSite Site => Logistics.Sites[0];
    }

    private static Scene Build(bool trail, int thinning = 0, bool mark = true, Dictionary<string, double>? tuning = null, int[]? stand = null)
    {
        stand ??= Stand;
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(Side + 1, 42), (_, _) => 4);
        var stands = new ForestStand[map.Tiles.Count];
        foreach (int id in stand) stands[id] = new ForestStand(ForestSpecies.Oak, 60, 0.7f, 1);
        var forest = new ForestSystem(map, stands);
        map.BuildRoadTilePath(Tile(2, Road), Tile(21, Road), RoadPaving.Macadam);
        if (trail) map.MarkSkidTrailPath(Tile(11, Road), Tile(11, 12));
        var overrides = new Dictionary<string, double> { ["SeasonalForestry"] = 0 };
        foreach (var (key, value) in tuning ?? []) overrides[key] = value;
        var logistics = new ForestryLogistics(map, forest) { Tuning = GameTuning.FromOverrides(overrides) };
        var vehicles = new VehicleSystem(new TimberCargoSystem(), route => VehicleRoadRoute.Create(map, route))
        { SourceLoader = logistics.Load, DestinationReceiver = logistics.Deliver, AreConnected = map.AreNetworkNeighbours };
        vehicles.RoadRouteWorkFactory = (path, result) => VehicleRoadRoute.CreateWork(map, path, result);
        logistics.Vehicles = vehicles;
        Assert.True(logistics.PlaceMill(Mill), logistics.Status);
        Assert.True(logistics.PlaceDepot(Depot), logistics.Status);
        logistics.Machines.Clear();
        logistics.AddFleetVehicle(logistics.Depots[0], FleetVehicleType.Skidder);
        if (mark) SimulationWork.Complete(logistics.DesignateWork(stand, new WorkResult<int>(), thinning));
        return new(map, forest, logistics, vehicles, logistics.Machines[^1]);
    }

    private static void Step(Scene s) { s.Logistics.Update(1d / 30); s.Vehicles.Update(1d / 30); }

    private static bool RunUntil(Scene s, double seconds, Func<bool> done)
    {
        for (int i = 0; i < seconds * 30 && !done(); i++) Step(s);
        return done();
    }

    private static void Run(Scene s, double seconds) => RunUntil(s, seconds, () => false);

    private static string Saved(Scene s) => JsonSerializer.Serialize(s.Logistics.Capture());

    [Fact]
    public void NewNumbersOfTheSkidder()
    {
        var s = Build(trail: true);
        Assert.Equal(7, s.Skidder.Capacity);
        Assert.Equal(.15, s.Logistics.Tuning[Tune.SkidderHourCost]);
        Assert.Equal(45, s.Logistics.Tuning[Tune.SkidderRope]);
        Assert.Equal(3000, s.Logistics.PurchasePrice(FleetVehicleType.Skidder));
        Assert.Equal([CrewRole.Faller, CrewRole.Choker, CrewRole.Bucker], s.Crew.Members.Select(m => m.Role));
    }

    [Fact]
    public void ACrewSurvivesASave()
    {
        var s = Build(trail: true);
        var crew = s.Crew;
        (crew.Phase, crew.Stand, crew.Hooked, crew.Winched, crew.Next) = (SkidderPhase.Winch, Tile(11, 12), 1, .4, Tile(12, 13));
        crew.Choked.AddRange([new(Tile(11, 12), 7), new(Tile(12, 12), 9)]);
        var pieces = new[] { new CutLog(7, 0, 5, new(new(.6, 33, .24), default, default)), new CutLog(7, 5, 3, new(default, new(.2, 11, .06), default)) };
        crew.Landed.Add(new(pieces, new(1, 2), new(3, 9)));
        foreach (var man in crew.Members)
            (man.Task, man.At, man.Yaw, man.Time, man.Goal, man.Stem, man.Tile, man.Angle, man.Side, man.Round, man.Blocked) = (CrewTask.Limb, new(5, 6), 1.5, 2.5, new(8, 9), 11, Tile(11, 12), .7, -1, 2, .5);
        (crew.NoTree, crew.Backing, crew.Exhausted) = (true, true, true);
        crew.Roped.Add(new(7, new(1, 1), new(9, 9), true));
        string before = Saved(s);
        var copy = Build(trail: true);
        copy.Logistics.Restore(JsonSerializer.Deserialize<LogisticsCheckpoint>(before));
        Assert.Equal(before, Saved(copy));
        Assert.Contains("\"Winched\":0.4", before);
    }

    [Fact]
    public void AnOldSkidderOrderIsPutDownAndGoesHome()
    {
        var s = Build(trail: true);
        var l = s.Logistics;
        int from = Tile(12, 6), to = Tile(9, 6);
        Assert.True(l.PlaceStack(from) && l.PlaceStack(to), l.Status);
        l.StackAt(from).Add(6, 600);
        Assert.True(l.AssignForwarder(s.Skidder, l.StackAt(from), to), l.Status);
        Assert.True(RunUntil(s, 300, () => s.Skidder.Cargo > 1.5f), l.Status);
        var old = JsonNode.Parse(Saved(s))!;
        Assert.True(old["Machines"]![0]!.AsObject().Remove("Crew"));

        var loaded = Build(trail: true);
        loaded.Logistics.Restore(old.Deserialize<LogisticsCheckpoint>());
        Assert.Contains("új munkarend", loaded.Logistics.Status);
        float held = loaded.Logistics.Machines[0].Cargo + loaded.Logistics.Machines[0].LogTransferVolume;
        Assert.True(held > 1.5f);
        for (int i = 0; i < 300 * 30 && !loaded.Logistics.Machines[0].AtHome; i++) Step(loaded);
        Assert.True(loaded.Logistics.Machines[0].AtHome, loaded.Logistics.Status);
        Assert.Equal(6, loaded.Logistics.Stacks.Sum(x => x.Volume), 2);
        Assert.True(loaded.Logistics.StackAt(to).Volume > 1.5f);
    }

    private static SkidderPlan Plan(Scene s, int tile)
    {
        var plan = new WorkResult<SkidderPlan>();
        SimulationWork.Complete(s.Logistics.PlanSkidderWork(s.Skidder, tile, plan));
        return plan.Value;
    }

    private static bool Send(Scene s, int tile)
    {
        var sent = new WorkResult<bool>();
        SimulationWork.Complete(s.Logistics.AssignSkidderWork(s.Skidder, tile, sent));
        return sent.Value;
    }

    [Fact]
    public void ADrawnTrailIsUsedAndNoneIsOpened()
    {
        var s = Build(trail: true);
        var plan = Plan(s, Stand[4]);
        Assert.Null(plan.Problem);
        Assert.Empty(plan.NewTrail);
        Assert.True(s.Map.IsSkidTrail(plan.Stand));
        Assert.True(plan.NewLanding && s.Logistics.IsRoadLanding(plan.Landing));
        Assert.InRange(plan.Landing / Side, 7, 15);   // near where the trail meets the road
        Assert.Equal(plan.Stand, plan.Approach[^1]);
    }

    // A truck that waits for its load at the landing would shut the others in the yard.
    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(9)]
    public void TheLandingLeavesTheGateOfTheYardFree(int first)
    {
        var s = Build(trail: false, stand: [.. from u in Enumerable.Range(first, 3) from v in Enumerable.Range(1, 2) select Tile(u, v)]);
        var plan = Plan(s, Tile(first, 1));
        Assert.Null(plan.Problem);
        foreach (var (_, road) in s.Map.GatesOf(s.Logistics.Depots[0].Footprint))
            Assert.DoesNotContain(s.Logistics.DestinationDocks(plan.Landing), dock => Math.Abs(dock / Side - road / Side) + Math.Abs(dock % Side - road % Side) <= 2);
    }

    // The trail runs behind the yard: across it would be the shorter way to the road, through the hall and the parked machines.
    [Fact]
    public void StemsAreDraggedRoundTheYardAndNotThroughIt()
    {
        var s = Build(trail: false, stand: [.. from u in Enumerable.Range(3, 3) from v in Enumerable.Range(11, 2) select Tile(u, v)]);
        s.Map.MarkSkidTrailPath(Tile(12, Road), Tile(12, 9)); s.Map.MarkSkidTrailPath(Tile(12, 9), Tile(4, 9)); s.Map.MarkSkidTrailPath(Tile(4, 9), Tile(4, 8));
        Assert.True(Send(s, Tile(4, 11)), s.Logistics.Status);
        Assert.True(RunUntil(s, 1200, () => s.Skidder is { State: ForestMachineState.Driving, Goal: ForestMachineState.Unloading }), $"{s.Skidder.State} {s.Crew.Phase}");
        Assert.DoesNotContain(s.Skidder.Path, t => s.Logistics.DepotAt(t) != null);
    }

    [Fact]
    public void ATrailIsInUseFromTheMomentAMachineSetsOutAlongIt()
    {
        var s = Build(trail: true);
        foreach (int tile in s.Map.SkidTrailTiles.ToArray()) s.Map.SetSkidTrailState(tile, .2f, 2.95f);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 60, () => s.Skidder.Path.Any(s.Map.IsSkidTrail)));
        Assert.All(s.Skidder.Path.Where(s.Map.IsSkidTrail), tile => Assert.InRange(s.Map.GetSkidTrailIdle(tile), 0, .1f));
    }

    [Fact]
    public void WithoutATrailThePlanReachesTheStandAndOnlyLooks()
    {
        var s = Build(trail: false);
        string before = Saved(s);
        var plan = Plan(s, Stand[4]);
        Assert.Null(plan.Problem);
        Assert.Contains(plan.Stand, Stand);
        Assert.Contains(plan.Stand, plan.NewTrail);
        Assert.Equal(0, s.Map.SkidTrailCount);
        Assert.Equal(before, Saved(s));
    }

    [Fact]
    public void AnUnmarkedForestIsRefused()
    {
        var s = Build(trail: true, mark: false);
        Assert.Equal("Előbb jelöld ki vágásra.", Plan(s, Stand[4]).Problem);
        Assert.False(Send(s, Stand[4]));
        Assert.Equal("Előbb jelöld ki vágásra.", s.Logistics.Status);
    }

    [Fact]
    public void AStandThatNothingReachesIsRefusedAndNothingChanges()
    {
        var s = Build(trail: false);
        // A belt of buildings across the map between the road and the stand.
        s.Map.SetBuildingFootprint([.. Enumerable.Range(0, Side).Select(u => Tile(u, 9))]);
        string before = Saved(s);
        Assert.False(Send(s, Stand[4]));
        Assert.Contains("nem lehet nyomot nyitni", s.Logistics.Status);
        Assert.Equal(0, s.Map.SkidTrailCount);
        Assert.Empty(s.Logistics.Stacks);
        Assert.False(s.Skidder.Working);
    }

    [Fact]
    public void TheStandWithMostTimberInReachWins()
    {
        var s = Build(trail: true);
        var best = new WorkResult<int>();
        SimulationWork.Complete(s.Logistics.BestStandWork(s.Site, Tile(11, Road), best));
        var timber = new List<ForestryLogistics.StandTimber>();
        SimulationWork.Complete(s.Logistics.StandTimberWork(s.Site, timber));
        double Reach(int tile) => timber.Where(t => s.Logistics.InRope(tile, t)).Sum(t => (double)t.Volume);
        Assert.True(Reach(best.Value) > 0);
        Assert.All(s.Map.SkidTrailTiles, tile => Assert.True(Reach(tile) <= Reach(best.Value) + .001));
        Assert.Equal(s.Site.InitialVolume, timber.Sum(t => t.Volume), 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneClickSendsTheSkidderToTheStand(bool trail)
    {
        var s = Build(trail);
        double expenses = s.Logistics.RunningCosts;
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.Equal(expenses, s.Logistics.RunningCosts);
        int[] opened = trail ? [] : [.. s.Map.SkidTrailTiles];
        Assert.All(opened, tile => Assert.True(s.Map.GetSkidTrailWear(tile) >= .3f));
        Assert.True(trail || opened.Length > 0);
        Assert.True(RunUntil(s, 200, () => s.Crew.Phase == SkidderPhase.AwaitStems), $"{s.Skidder.State} {s.Skidder.Tile}: {s.Logistics.Status}");
        Assert.Equal(s.Crew.Stand, s.Skidder.Tile);
        foreach (var man in new[] { s.Crew.Faller, s.Crew.Choker }) {
            Assert.NotEqual(CrewTask.Aboard, man.Task);
            Assert.InRange((man.At - s.Skidder.Kinematics.Units[0].Axle).Length, 1.5, 6);
        }
        Assert.Equal(CrewTask.Aboard, s.Crew.Bucker.Task);
        Assert.Contains("Döntésre vár", ForestryLogistics.SkidderStatus(s.Skidder));
    }

    [Fact]
    public void ASkidderNoLongerTakesAStack()
    {
        var s = Build(trail: true);
        Assert.True(s.Logistics.PlaceStack(Tile(14, 6)));
        Assert.False(Send(s, Tile(14, 6)));
        Assert.False(s.Skidder.Working);
        Assert.Equal("Előbb jelöld ki vágásra.", s.Logistics.Status);
    }

    [Fact]
    public void ALandingIsClearedWhereTheRoadRunsThroughTheWood()
    {
        int[] wood = [.. from u in Enumerable.Range(2, 20) from v in new[] { 3, 4, 6, 7, 8 } where !(v < 9 && v > 5 && (u < 7 || u > 15)) select Tile(u, v)];
        var s = Build(trail: false, stand: wood);
        int target = Tile(11, 8);
        float marked = s.Site.InitialVolume;
        Assert.True(Send(s, target), s.Logistics.Status);
        var landing = Assert.Single(s.Logistics.Stacks);
        Assert.False(s.Forest.HasPhysicalObjects(landing.Tile));
        Assert.True(landing.Volume > 0);
        Assert.Equal(marked, landing.Volume + s.Logistics.Volume(s.Site), 1);
    }

    private static List<ForestryLogistics.StandTimber> Timber(Scene s)
    {
        var timber = new List<ForestryLogistics.StandTimber>();
        SimulationWork.Complete(s.Logistics.StandTimberWork(s.Site, timber));
        return timber;
    }

    [Fact]
    public void TheFallerFellsAndLimbsTheMarkedTrees()
    {
        var s = Build(trail: true);
        int standing = Timber(s).Count(t => t.Standing);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 600, () => s.Logistics.ReadyStems(s.Skidder, Timber(s)).Count() >= 2), $"{s.Crew.Phase} {s.Crew.Faller.Task} {s.Logistics.Status}");
        var after = Timber(s);
        Assert.Equal(standing, after.Count);
        Assert.Equal(s.Site.InitialVolume, after.Sum(t => t.Volume), 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    public void NobodyStandsWhereATreeFallsAndUnmarkedTreesStay(int thinning)
    {
        var s = Build(trail: true, thinning: thinning);
        var marks = s.Site.MarkedTrees;
        var unmarked = s.Forest.IndividualTrees.Patches.SelectMany(p => p.Value.Trees.Take(p.Value.Count)).Select(t => t.Id).Where(id => !marks.Contains(id)).ToHashSet();
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        int falls = 0; var task = CrewTask.Aboard;
        for (int i = 0; i < 700 * 30; i++) {
            Step(s);
            var man = s.Crew.Faller;
            if (man.Task == CrewTask.StandClear && task != CrewTask.StandClear) {
                falls++;
                Assert.Contains(man.Stem, marks);
                Assert.True(s.Forest.IndividualTrees.TryGet(man.Tile, out var patch));
                var log = patch.Logs.Single(l => l.Tree.Id == man.Stem);
                Assert.True(s.Map.TryGetTileCenter(man.Tile, out _));
                TerrainMap.SurfacePoint(s.Map.Tiles[man.Tile], log.Tree.U, log.Tree.V, out float x, out float y, out _);
                var stump = new PlanPoint(x, y) * (1 / WorldScale.MetresToWorld);
                Assert.True(s.Logistics.FallIsSafe(stump, man.Angle, log.Tree.Dimensions.Height));
                Assert.True((man.At - stump).Dot(PlanPoint.Forward(man.Angle)) < 0);
            }
            task = man.Task;
        }
        Assert.True(falls >= 2, $"{falls} trees, {s.Crew.Faller.Task} {s.Logistics.Status}");
        var living = s.Forest.IndividualTrees.Patches.SelectMany(p => p.Value.Trees.Take(p.Value.Count)).Select(t => t.Id).ToHashSet();
        Assert.All(unmarked, id => Assert.Contains(id, living));
    }

    [Fact]
    public void AVanishedTreeIsReplacedByAnother()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 200, () => s.Crew.Faller is { Task: CrewTask.Walk, Stem: > 0 }));
        ulong first = s.Crew.Faller.Stem; int tile = s.Crew.Faller.Tile;
        SimulationWork.Complete(s.Forest.CutStemWork(tile, first, null, 0, new WorkResult<bool>()));
        SimulationWork.Complete(s.Forest.ExtractTimberWork(tile, 100, new WorkResult<float>(), target: first));
        Assert.True(RunUntil(s, 60, () => s.Crew.Faller is { Stem: > 0 } man && man.Stem != first), s.Logistics.Status);
    }

    [Fact]
    public void TheFallerWalksRoundTrunksAtAWalkersPace()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 200, () => s.Crew.Phase == SkidderPhase.AwaitStems));
        var last = s.Crew.Faller.At; double walked = 0, nearest = 9;
        for (int i = 0; i < 400 * 30; i++) {
            Step(s);
            var man = s.Crew.Faller; double step = (man.At - last).Length; last = man.At; walked += step;
            Assert.True(step <= 1.4 / 30 + 1e-6, $"{step * 30:0.0} m/s while {man.Task}");
            if (man.Task != CrewTask.Walk) continue;
            foreach (var (id, patch) in s.Forest.IndividualTrees.Patches)
                for (int t = 0; t < patch.Count; t++) {
                    TerrainMap.SurfacePoint(s.Map.Tiles[id], patch.Trees[t].U, patch.Trees[t].V, out float x, out float y, out _);
                    nearest = Math.Min(nearest, (new PlanPoint(x, y) * (1 / WorldScale.MetresToWorld) - man.At).Length - patch.Trees[t].At(s.Forest.ForestYear).Diameter / 2);
                }
        }
        Assert.True(walked > 20);
        Assert.True(nearest >= .3, $"{nearest:0.00} m from a trunk");
    }

    [Fact]
    public void OutOfSeasonHeWaits()
    {
        var s = Build(trail: true, tuning: new() { ["SeasonalForestry"] = 1 });
        while (new ForestWorkCalendar(s.Forest.ForestYear).Month != 7) s.Forest.Update(ForestSystem.DefaultSecondsPerYear / 48);
        Assert.False(s.Logistics.CampOpen(s.Site));
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Run(s, 200);
        Assert.Equal(SkidderPhase.AwaitStems, s.Crew.Phase);
        Assert.Equal(CrewTask.Idle, s.Crew.Faller.Task);
        Assert.True(s.Skidder.Working);
        Assert.Equal("Idényen kívül szünetel", s.Logistics.SkidderWait(s.Skidder));

        // Another felling, closed for the season as well, does not take it away: it would go to and fro between the two.
        s.Logistics.Sites.Add(new HarvestSite { Tiles = [.. s.Site.Tiles[..2]], InitialVolume = 1 });
        s.Site.Tiles = s.Site.Tiles[2..];
        Assert.False(s.Logistics.AwaitsCrew(s.Logistics.Sites[1]));
    }

    private static double AllWood(Scene s) => s.Logistics.Sites.Sum(site => (double)s.Logistics.Volume(site)) + s.Skidder.Cargo
        + ForestryLogistics.LandedVolume(s.Skidder) + s.Logistics.Stacks.Sum(x => x.StoredVolume);

    private static string Where(Scene s) => $"{s.Crew.Phase}, {s.Skidder.State} on {s.Skidder.Tile} of {s.Crew.Stand}, {string.Join(", ", s.Crew.Members.Select(m => $"{m.Role} {m.Task} {m.Time:0.0}"))}, "
        + $"cargo {s.Skidder.Cargo:0.0}, landed {s.Crew.Landed.Count}, stack {s.Logistics.Stacks.Sum(x => x.Volume):0.0}, left {(s.Logistics.Sites.Count > 0 ? s.Logistics.Volume(s.Site) : 0):0.0}, {s.Logistics.Status}";

    [Fact]
    public void AFullLoadOfWholeStemsLeavesForTheLanding()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        double wood = AllWood(s);
        Assert.True(RunUntil(s, 900, () => s.Crew.Phase == SkidderPhase.Choke), Where(s));
        var lengths = s.Crew.Choked.ToDictionary(c => c.Id, c => { Assert.True(s.Forest.IndividualTrees.TryGet(c.Tile, out var p)); return p.Logs.Single(l => l.Tree.Id == c.Id).RemainingMetres; });
        var ready = s.Logistics.ReadyStems(s.Skidder, Timber(s)).ToList();
        double chosen = ready.Where(t => lengths.ContainsKey(t.Id)).Sum(t => (double)t.Volume);
        Assert.All(ready.Where(t => !lengths.ContainsKey(t.Id)), t => Assert.True(chosen + t.Volume > 7));
        Assert.True(RunUntil(s, 400, () => s.Crew.Phase == SkidderPhase.Winch && s.Skidder.Cargo > 0), Where(s));
        var from = ForestryLogistics.Fairlead(s.Skidder);
        while (s.Crew.Phase == SkidderPhase.Winch && s.Crew.Winched < 1) {
            foreach (var rope in s.Crew.Roped) {
                var near = rope.TipFirst ? rope.Tip : rope.Butt; var line = near - from;
                double t = Math.Clamp((s.Crew.Choker.At - from).Dot(line) / line.Dot(line), 0, 1);
                Assert.True((s.Crew.Choker.At - (from + line * t)).Length >= 3, Where(s));
            }
            Step(s);
        }
        Assert.True(RunUntil(s, 120, () => s.Crew.Phase == SkidderPhase.ToLanding), Where(s));
        Assert.True(s.Skidder.Cargo <= 7.001f || lengths.Count == 1);
        foreach (var stem in ForestryLogistics.Stems(s.Skidder.Pieces))
            Assert.InRange(stem.Sum(p => p.Length) - lengths[stem[0].TreeId], -.05, .05);
        Assert.Equal(lengths.Count, ForestryLogistics.Stems(s.Skidder.Pieces).Count());
        Assert.InRange(AllWood(s) - wood, -.01, .01);
    }

    [Fact]
    public void AGiantStemIsHauledAlone()
    {
        var s = Build(trail: true, tuning: new() { ["SkidderCapacity"] = 1 });
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 900, () => s.Crew.Phase == SkidderPhase.ToLanding), Where(s));
        Assert.Single(ForestryLogistics.Stems(s.Skidder.Pieces));
        Assert.True(RunUntil(s, 300, () => s.Logistics.Stacks.Sum(x => x.Volume) > .1f), Where(s));
    }

    [Fact]
    public void TheFallerWorksWhileTheMachineIsAway()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        bool worked = false;
        RunUntil(s, 1500, () => worked |= s.Crew.Phase is SkidderPhase.ToLanding or SkidderPhase.Unhook && s.Crew.Faller.Task is CrewTask.Fell or CrewTask.Limb);
        Assert.True(worked, Where(s));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 40)]
    public void AMarkedStandEndsOnTheLanding(bool trail, int thinning)
    {
        var s = Build(trail, thinning);
        double wood = AllWood(s);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        double lane = AllWood(s) - wood;   // unmarked trees of the opened lane come on top
        for (int i = 0; i < 9000 * 30 && (s.Skidder.Working || !s.Skidder.AtHome); i++) {
            Step(s);
            if (i % 300 == 0) Assert.InRange(AllWood(s) - wood - lane, -.05, .05);
        }
        Assert.True(s.Skidder.AtHome, Where(s));
        Assert.Equal(0, s.Logistics.Volume(s.Site), 2);
        var landing = Assert.Single(s.Logistics.Stacks);
        Assert.InRange(landing.StoredVolume - wood - lane, -.05, .05);
        Assert.All(landing.Pieces, p => Assert.True(p.Length <= CutLog.Metres + .001f));
        Assert.All(s.Crew.Members, m => Assert.Equal(CrewTask.Aboard, m.Task));
        Assert.False(s.Skidder.Working);
    }

    [Fact]
    public void AFullLandingStopsTheWorkAndEmptyingItGoesOn()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        var landing = s.Logistics.Stacks[0]; landing.Capacity = 5;
        Assert.True(RunUntil(s, 3000, () => s.Logistics.SkidderWait(s.Skidder) != null), Where(s));
        Assert.Equal("A rakodó megtelt, ürítésre vár", s.Logistics.SkidderWait(s.Skidder));
        Run(s, 120);
        Assert.InRange(landing.Volume, 3, 5.6);
        double before = AllWood(s);
        landing.Take(landing.Volume); landing.Pieces = []; landing.Capacity = 0;
        Assert.True(RunUntil(s, 600, () => landing.Volume > 6), Where(s));
        Assert.True(before > 5);
    }

    [Fact]
    public void ARemovedTrailIsExplainedAndRepairable()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 1200, () => s.Crew.Phase == SkidderPhase.ToLanding && s.Skidder.State == ForestMachineState.Driving), Where(s));
        int gap = Tile(11, 7);
        Assert.True(s.Map.RemoveSkidTrail(gap));
        Assert.True(RunUntil(s, 300, () => s.Skidder.PathBlocked), Where(s));
        s.Map.MarkSkidTrailPath(Tile(11, 6), Tile(11, 8));
        Assert.True(RunUntil(s, 400, () => s.Logistics.Stacks.Sum(x => x.Volume) > 1), Where(s));
    }

    // A trail grows over under a machine that stands on it for years: a new one goes up to the machine itself.
    [Fact]
    public void ATrailCanBeDrawnUnderAStandingMachine()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 1200, () => s.Crew.Phase == SkidderPhase.Winch), Where(s));
        int stand = s.Crew.Stand;
        foreach (int tile in s.Map.SkidTrailTiles.ToArray()) Assert.True(s.Map.RemoveSkidTrail(tile));
        Assert.True(RunUntil(s, 600, () => s.Skidder.PathBlocked), Where(s));
        Assert.Equal(stand, s.Skidder.Tile);
        var drawn = new WorkResult<int[]>();
        SimulationWork.Complete(s.Map.MarkConnectedSkidTrailPathWork(Tile(11, Road), stand, drawn));
        Assert.Contains(stand, drawn.Value);
        Assert.True(RunUntil(s, 400, () => s.Logistics.Stacks.Sum(x => x.Volume) > 1), Where(s));
    }

    [Fact]
    public void HomeRequestFinishesTheLoad()
    {
        var s = Build(trail: true);
        double wood = AllWood(s);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 1200, () => s.Crew.Phase == SkidderPhase.Winch && s.Skidder.Cargo > 0), Where(s));
        s.Logistics.SendHome(s.Skidder);
        Assert.True(RunUntil(s, 1200, () => s.Skidder.AtHome), Where(s));
        Assert.True(s.Logistics.Stacks.Sum(x => x.Volume) > 1);
        Assert.Equal(0, ForestryLogistics.LandedVolume(s.Skidder));
        Assert.InRange(AllWood(s) - wood, -.05, .05);
    }

    [Fact]
    public void ANewOrderWaitsForTheLoadInHand()
    {
        int[] two = [.. Stand, Tile(18, 11), Tile(18, 12)];
        var s = Build(trail: true, stand: two, mark: false);
        SimulationWork.Complete(s.Logistics.DesignateWork(Stand, new WorkResult<int>()));
        SimulationWork.Complete(s.Logistics.DesignateWork([Tile(18, 11), Tile(18, 12)], new WorkResult<int>()));
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 1200, () => s.Crew.Phase == SkidderPhase.Winch && s.Skidder.Cargo > 0), Where(s));
        Assert.True(Send(s, Tile(18, 11)), s.Logistics.Status);
        // Its new trail and landing fell trees: while a forest day still walks the tree lists, it waits.
        bool day = true;
        s.Forest.StructureHeld = () => day && s.Crew.Next >= 0 && s.Crew.Phase == SkidderPhase.Finished;
        Assert.False(RunUntil(s, 1500, () => s.Skidder.Site == s.Logistics.SiteAt(Tile(18, 11))), Where(s));
        Assert.Equal(SkidderPhase.Finished, s.Crew.Phase);
        day = false;
        Assert.True(RunUntil(s, 5, () => s.Skidder.Site == s.Logistics.SiteAt(Tile(18, 11))), Where(s));
        Assert.True(s.Logistics.Stacks.Sum(x => x.Volume) > 1);
        Assert.Equal(0, s.Skidder.Cargo);
    }

    [Fact]
    public void EverySaveContinuesTheSameWork()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        var seen = new HashSet<(SkidderPhase, CrewTask, CrewTask, CrewTask)>();
        int saves = 0;
        var due = new Queue<(int Step, string Saved, object Moment)>();
        for (int i = 0; i < 2400 * 30; i++) {
            Step(s);
            // The world that was never interrupted is the measure.
            if (due.TryPeek(out var next) && next.Step == i) { Assert.True(Saved(s) == next.Saved, $"{next.Moment}"); due.Dequeue(); }
            var now = (s.Crew.Phase, s.Crew.Faller.Task, s.Crew.Choker.Task, s.Crew.Bucker.Task);
            if (i % 40 != 0 || !seen.Add(now)) continue;
            saves++;
            // The road vehicles' own state is empty here, so the logistics and the ground are the whole world.
            var copy = Build(trail: true);
            copy.Forest.Restore(s.Forest.Capture());
            copy.Map.RestoreSkidTrails(s.Map.CaptureSkidTrails());
            copy.Logistics.Restore(JsonSerializer.Deserialize<LogisticsCheckpoint>(Saved(s)));
            var twin = copy with { Skidder = copy.Logistics.Machines[0] };
            for (int k = 0; k < 20 * 30; k++) Step(twin);
            due.Enqueue((i + 20 * 30, Saved(twin), now));
        }
        Assert.True(saves > 15, $"{saves} different moments");
        Assert.Contains(seen, x => x.Item1 == SkidderPhase.Unhook);
    }

    [Fact]
    public void EveryTaskOfEveryRoleHasAClip()
    {
        var tasks = new Dictionary<CrewRole, CrewTask[]> {
            [CrewRole.Faller] = [CrewTask.Idle, CrewTask.Walk, CrewTask.Fell, CrewTask.StandClear, CrewTask.Limb],
            [CrewRole.Choker] = [CrewTask.Idle, CrewTask.Walk, CrewTask.HaulRope, CrewTask.Choke],
            [CrewRole.Bucker] = [CrewTask.Idle, CrewTask.Walk, CrewTask.Unhook, CrewTask.Buck] };
        foreach (var (role, all) in tasks) {
            var model = AnimatedGlbModel.Load(ContentFiles.Find("Assets/Models/" + CrewRenderer.FileOf(role)));
            Assert.Contains(model.Nodes, n => n.Name == "handR");
            foreach (var task in all) foreach (bool moving in new[] { true, false })
                Assert.True(model.Clips.ContainsKey(CrewRenderer.ClipOf(role, task, moving).Clip), $"{role} {task}");
        }
    }

    private static Scene Second(Scene s)
    {
        s.Logistics.AddFleetVehicle(s.Logistics.Depots[0], FleetVehicleType.Skidder);
        return s with { Skidder = s.Logistics.Machines[^1] };
    }

    private static bool InTrail(Scene s) => s.Map.IsSkidTrail(s.Skidder.Tile);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoSkiddersShareAStand(bool trail)
    {
        int[] large = [.. from u in Enumerable.Range(9, 5) from v in Enumerable.Range(10, 5) select Tile(u, v)];
        var s = Build(trail, stand: large);
        double wood = AllWood(s);
        Assert.True(Send(s, Tile(11, 12)), s.Logistics.Status);
        var other = Second(s);
        Assert.True(Send(other, Tile(11, 12)), s.Logistics.Status);
        double lane = AllWood(s) - wood;
        bool first = false, second = false; int waited = 0;
        for (int i = 0; i < 20000 * 30 && (s.Skidder.Working || other.Skidder.Working || !s.Skidder.AtHome || !other.Skidder.AtHome); i++) {
            Step(s);
            first |= s.Skidder.Cargo > 1; second |= other.Skidder.Cargo > 1;
            if (i % 30 != 0) continue;
            if (s.Logistics.SkidderWait(other.Skidder)?.Contains("másik vonszoló") == true && waited++ == 0) {
                var copy = Build(trail, stand: large);
                copy.Logistics.Restore(JsonSerializer.Deserialize<LogisticsCheckpoint>(Saved(s)));
                Assert.Equal(Saved(s), Saved(copy));
            }
            Assert.False(InTrail(s) && InTrail(other), Where(s) + " || " + Where(other));
            Assert.Empty(s.Crew.Choked.Select(c => c.Id).Intersect(other.Crew.Choked.Select(c => c.Id)));
            Assert.True(s.Crew.Faller.Stem == 0 || s.Crew.Faller.Stem != other.Crew.Faller.Stem);
        }
        Assert.True(s.Skidder.AtHome && other.Skidder.AtHome, Where(s) + " || " + Where(other));
        Assert.True(first && second && waited > 0);
        Assert.Equal(0, s.Logistics.Sites.Sum(x => (double)s.Logistics.Volume(x)), 1);
        Assert.InRange(s.Logistics.Stacks.Sum(x => x.StoredVolume) - wood - lane, -.1, .1);
    }

    [Fact]
    public void SkiddersThatWaitForATrailStandOneBehindTheOther()
    {
        int[] large = [.. from u in Enumerable.Range(9, 5) from v in Enumerable.Range(10, 5) select Tile(u, v)];
        var s = Build(trail: true, stand: large);
        Scene[] all = [s, Second(s), Second(s), Second(s)];
        foreach (var one in all) Assert.True(Send(one, Tile(11, 12)), s.Logistics.Status);
        int most = 0;
        for (int i = 0; i < 3000 * 30; i++) {
            Step(s);
            if (i % 30 != 0) continue;
            var waiting = all.Where(x => !x.Skidder.AtHome && x.Skidder.State == ForestMachineState.Parked && s.Map.IsRoadTile(x.Skidder.Tile)).Select(x => x.Skidder.Tile).ToList();
            most = Math.Max(most, waiting.Count);
            Assert.Equal(waiting.Count, waiting.Distinct().Count());
        }
        Assert.True(most > 1);
        Assert.True(all.Count(x => x.Skidder.Ledger.Moved > 5) > 1 && s.Logistics.Stacks.Sum(x => x.Volume) > 50, string.Join(" || ", all.Select(Where)));
    }

    // The road goes on past the trail: whoever waits there for its turn stands on the verge.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATruckGetsPastASkidderThatWaitsForItsTrail(bool fromTheWest)
    {
        int[] large = [.. from u in Enumerable.Range(9, 5) from v in Enumerable.Range(10, 5) select Tile(u, v)];
        var s = Build(trail: true, stand: large);
        var other = Second(s);
        Assert.True(Send(s, Tile(11, 12)) && Send(other, Tile(11, 12)), s.Logistics.Status);
        bool Waits(Scene x) => !x.Skidder.AtHome && x.Crew is { Backing: true, Phase: SkidderPhase.ToStand } && x.Skidder.State == ForestMachineState.Parked && s.Map.IsRoadTile(x.Skidder.Tile);
        Assert.True(RunUntil(s, 3000, () => Waits(s) || Waits(other)), Where(s) + " || " + Where(other));
        int[] way = [.. Enumerable.Range(2, 20).Select(u => Tile(u, Road))];
        var truck = s.Vehicles.SpawnTransit(fromTheWest ? way : [.. way.Reverse()]);
        s.Vehicles.IsNarrow = _ => true;   // as at a junction
        bool met = false; double held = 0; string? why = null;
        for (int i = 0; i < 300 * 30 && !truck.TransitArrived; i++) {
            Step(s);
            foreach (var x in new[] { s, other }) met |= Waits(x) && (x.Skidder.Kinematics.Units[0].Axle - truck.BodyPoint(0)).Length < 5;
            if (truck.TrafficWait > held) (held, why) = (truck.TrafficWait, $"{truck.TrafficReason} at {truck.RoutePosition:F2} {truck.BodyPoint(0)}, {Where(s)} {s.Skidder.Kinematics?.Units[0].Axle} || {Where(other)} {other.Skidder.Kinematics?.Units[0].Axle}");
        }
        Assert.True(held < 30, $"held up for {held:F0} s: {why}");
        Assert.True(truck.TransitArrived, $"truck {truck.RoutePosition:F2} {truck.TrafficReason} {truck.TrafficWait:F0}, {Where(s)} || {Where(other)}");
        Assert.True(met || !fromTheWest, "nobody was in the way");
    }

    [Fact]
    public void ABrokenSkidderLeavesTwoLoadsAtMost()
    {
        int[] large = [.. from u in Enumerable.Range(9, 5) from v in Enumerable.Range(10, 5) select Tile(u, v)];
        var s = Build(trail: true, stand: large);
        Assert.True(Send(s, Tile(11, 12)), s.Logistics.Status);
        Assert.True(RunUntil(s, 200, () => s.Crew.Phase == SkidderPhase.AwaitStems), Where(s));
        (s.Skidder.Upkeep.Broken, s.Skidder.Upkeep.RepairLeft) = (true, 1e6f);
        Run(s, 2500);
        Assert.True(s.Skidder.Upkeep.Broken);
        double ready = s.Logistics.ReadyStems(s.Skidder, Timber(s)).Sum(t => (double)t.Volume);
        Assert.InRange(ready, 7, 14 + 6);
        Assert.Equal(CrewTask.Idle, s.Crew.Faller.Task);
    }

    [Fact]
    public void AnotherMachineTakingTheStemsDoesNotStopIt()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 900, () => s.Crew.Phase == SkidderPhase.Choke), Where(s));
        foreach (var stem in s.Crew.Choked)
            SimulationWork.Complete(s.Forest.ExtractTimberWork(stem.Tile, 1000, new WorkResult<float>(), target: stem.Id));
        Assert.True(RunUntil(s, 900, () => s.Skidder.Cargo > 1), Where(s));
    }

    [Fact]
    public void FastForwardBringsTheSameWood()
    {
        double[] landed = [0, 0];
        for (int run = 0; run < 2; run++) {
            var s = Build(trail: true);
            Assert.True(Send(s, Stand[4]), s.Logistics.Status);
            double wood = AllWood(s), step = run == 0 ? 1d / 30 : 48d / 30;
            for (double t = 0; t < 9000 && (s.Skidder.Working || !s.Skidder.AtHome); t += step) { s.Logistics.Update(step); s.Vehicles.Update(step); }
            Assert.True(s.Skidder.AtHome && !s.Skidder.Working, Where(s));
            landed[run] = s.Logistics.Stacks.Sum(x => x.StoredVolume);
            Assert.InRange(landed[run] - wood, -.1, .1);
        }
        Assert.Equal(landed[0], landed[1], 1);
    }

    [Fact]
    public void AStandThatBecomesARoadIsGivenUpForAnother()
    {
        int[] large = [.. from u in Enumerable.Range(9, 5) from v in Enumerable.Range(10, 5) select Tile(u, v)];
        var s = Build(trail: true, stand: large);
        Assert.True(Send(s, Tile(11, 12)), s.Logistics.Status);
        int[] way = [.. Enumerable.Range(Road, 8).Select(v => Tile(11, v))];
        Assert.True(RunUntil(s, 6000, () => s.Crew.Phase == SkidderPhase.Unhook && s.Crew.Stand == way[^1] && !way.Any(t => !s.Map.IsRoadTile(t) && s.Map.HasMobileObject(t))), Where(s));
        s.Map.BuildRoadTilePath(way[0], way[^1], RoadPaving.Macadam);
        Assert.True(s.Map.IsRoadTile(s.Crew.Stand) && s.Logistics.Volume(s.Site) > 20, Where(s));
        Assert.True(RunUntil(s, 20000, () => s.Skidder.AtHome && !s.Skidder.Working), Where(s));
        Assert.Equal(0, s.Logistics.Sites.Sum(x => (double)s.Logistics.Volume(x)), 1);
    }

    [Fact]
    public void NobodyWorksAcrossTheWater()
    {
        int[] far = [.. from u in Enumerable.Range(10, 3) from v in Enumerable.Range(14, 3) select Tile(u, v)];
        var s = Build(trail: false, stand: far);
        s.Map.MarkSkidTrailPath(Tile(11, Road), Tile(11, 11));
        Assert.True(Plan(s, far[4]).Problem == null);
        s.Map.Restore(s.Map.Capture() with { StandingWater = [.. Enumerable.Range(0, Side).Select(u => Tile(u, 12))] });
        Assert.False(s.Map.IsDryForestFloor(Tile(11, 12)));
        Assert.False(Send(s, far[4]));
        Assert.Contains("nem lehet nyomot nyitni", s.Logistics.Status);
    }

    [Fact]
    public void ASkidderWhoseGroundIsClearedAwayLeavesItsWoodOnceOnly()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        double wood = AllWood(s);
        // Under way with a load while the bucker still has stems of the one before.
        Assert.True(RunUntil(s, 3000, () => s.Skidder.State == ForestMachineState.Driving && s.Skidder.Cargo > 0 && s.Skidder.PathPosition > 1 && s.Map.IsSkidTrail(s.Skidder.Tile) && !Stand.Contains(s.Skidder.Tile)), Where(s));
        int under = s.Skidder.Tile;
        Assert.True(s.Map.RemoveSkidTrail(under));
        SimulationWork.Complete(s.Logistics.DemolishWork(new([], [], [], [under], [], [], [], [], [], [], 0, 0, 0), s.Skidder.Destination));
        Assert.True(s.Skidder.AtHome && s.Skidder.Pieces.Length == 0 && s.Crew.Landed.Count == 0, Where(s));
        Assert.InRange(AllWood(s) - wood, -.1, .1);
        s.Map.MarkSkidTrailPath(Tile(11, Road), Tile(11, 12));
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 9000, () => s.Skidder.AtHome && !s.Skidder.Working), Where(s));
        Assert.InRange(AllWood(s) - wood, -.1, .1);
    }

    [Fact]
    public void ACrewCutOffFromItsStandStillGoesHome()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 200, () => s.Map.IsRoadTile(s.Skidder.Tile)), Where(s));
        Assert.True(s.Map.RemoveSkidTrail(Tile(11, 7)));
        Assert.True(RunUntil(s, 200, () => s.Skidder.PathBlocked), Where(s));
        for (int i = 0; i < 400; i++) { Step(s); Assert.True(s.Skidder.WorkTime >= 0); }   // below it the saved game would not load
        s.Skidder.WorkTime = -.03;   // as older versions saved it
        s.Logistics.Restore(s.Logistics.Capture());
        s = s with { Skidder = s.Logistics.Machines[0] };
        Assert.Equal(0, s.Skidder.WorkTime);
        s.Logistics.SendHome(s.Skidder);
        Assert.True(RunUntil(s, 300, () => s.Skidder.AtHome), Where(s));
    }

    // Its people fell on while it hauls. When the way back to them is gone, they used to stay in the wood for good and the machine with them.
    [Fact]
    public void PeopleCutOffInTheWoodWalkOutToTheMachineThatIsCalledHome()
    {
        var s = Build(trail: true);
        Assert.True(Send(s, Stand[4]), s.Logistics.Status);
        Assert.True(RunUntil(s, 1200, () => s.Crew.Phase == SkidderPhase.Unhook), Where(s));
        Assert.NotEqual(CrewTask.Aboard, s.Crew.Faller.Task);
        Assert.True(s.Map.RemoveSkidTrail(Tile(11, 7)));
        Assert.True(RunUntil(s, 600, () => s.Skidder.PathBlocked), Where(s));
        s.Logistics.SendHome(s.Skidder);
        Assert.True(RunUntil(s, 900, () => s.Skidder.AtHome), Where(s));
    }

    [Fact]
    public void ANewLandingLeavesAStraightRunAndKeepsOffTheYards()
    {
        var s = Build(trail: true);
        var plan = Plan(s, Stand[4]);
        Assert.True(plan.NewLanding);
        Assert.InRange(Math.Abs(plan.Landing / Side - 11), 3, 5);
        Span<int> beside = stackalloc int[4];
        foreach (int next in beside[..s.Map.GetTileNeighbours(plan.Landing, beside)]) Assert.False(s.Map.IsBuildingTile(next));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    public void TheEstimateMatchesWhatTheCrewReallyCosts(int tiles)
    {
        int[] stand = [.. from u in Enumerable.Range(10, 3) from v in Enumerable.Range(Road + tiles - 1, 3) select Tile(u, v)];
        // Repairs come on top of the estimate, as with the other machines.
        var s = Build(trail: false, stand: stand, tuning: new() { ["WearPerSecond"] = 0 });
        s.Map.MarkSkidTrailPath(Tile(11, Road), Tile(11, Road + tiles));
        double cost = 0;
        s.Logistics.FleetCostBooked += (kind, booked) => { if (kind != null) cost += booked; };
        Assert.True(Send(s, Tile(11, Road + tiles)), s.Logistics.Status);
        double wood = s.Logistics.Volume(s.Site);
        Assert.True(RunUntil(s, 9000, () => !s.Skidder.Working), Where(s));
        Assert.InRange(HaulEconomics.Skidder(s.Logistics.Tuning, tiles) / (cost / wood), .75, 1.25);
    }
}
