namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class EstateGoalTests
{
    const string Planted = "world.annualPlantedHectares", Tended = "world.annualTendedHectares",
        Delivered = "world.annualDeliveredTimber", Access = "world.connectedCompartments";

    private static GameWorld Open() => WorldLoader.CreateStart(
        Path.Combine(AppContext.BaseDirectory, "Content/Scenes/erdoev.project.json"), enableRendering: false);

    private static void Reload(GameWorld world)
    {
        using var buffer = new MemoryStream();
        world.Save(buffer);
        buffer.Position = 0;
        world.Load(buffer);
    }

    [Fact]
    public void AppliedAreaOnlyCountsOnceAndIsPreservedByAQueuedSave()
    {
        using var w = ForestCycleTests.Estate(false);
        double ha = w.TileArea / 10000;
        w.QueuePlantForest(164, ForestSpecies.Oak);
        w.ExecutePendingCommands();
        Assert.Equal(0, w.MissionValue(Planted));
        Assert.True(w.Logistics.PlaceDepot(67));
        w.QueuePlantForestArea(163, 165, ForestSpecies.Oak);
        w.ExecutePendingCommands();
        Assert.Equal(2 * ha, w.MissionValue(Planted), 8);
        w.QueuePlantForest(163, ForestSpecies.Oak);
        w.QueuePlantForest(179, ForestSpecies.Oak);
        w.QueueTendPlantation(163, 165);
        Reload(w);
        w.ExecutePendingCommands();
        Assert.Equal(3 * ha, w.MissionValue(Planted), 8);
        Assert.Equal(2 * ha, w.MissionValue(Tended), 8);
        w.QueueTendPlantation(163, 165);
        w.ExecutePendingCommands();
        Reload(w);
        Assert.Equal(2 * ha, w.MissionValue(Tended), 8);
    }

    [Fact]
    public void AllFourTargetsAreEditableAndRoadDamageReopensTheAccessGoal()
    {
        using var w = Open();
        var goals = w.MissionStatus().ToDictionary(s => s.Goal.Metric);
        foreach (var key in new[] { Planted, Tended, Delivered, Access }) {
            Assert.Contains(GameWorld.MissionMetrics, m => m.Key == key);
            Assert.Null(goals[key].Error);
            Assert.True(goals[key].Goal.Target > 0);
        }
        Assert.Equal(2, goals[Access].Value);
        Assert.Equal(MissionState.Active, goals[Access].State);
        w.QueueSkidTrailPath(50, 55, false);
        w.ExecutePendingCommands();
        Assert.Equal(3, w.MissionValue(Access));
        Assert.Equal(MissionState.Reached, w.MissionStatus().Single(m => m.Goal.Metric == Access).State);
        w.Map.SetRoadCondition(130, .01f);
        w.Update(1d / 30);
        Assert.True(w.MissionValue(Access) < 3);
        Assert.Equal(MissionState.Active, w.MissionStatus().Single(m => m.Goal.Metric == Access).State);
        var document = new EditorDocument();
        document.Load(w.RuleProjectDocument);
        var scene = document.Scene;
        var goal = scene.World.Missions.Single(m => m.Metric == Access);
        Assert.Throws<ArgumentException>(() => scene.SetMissionCondition(goal, ">=", 2.4));
        Assert.Throws<ArgumentException>(() => scene.SetMissionCondition(scene.World.Missions.Single(m => m.Metric == Planted), ">=", -1));
        scene.SetMissionCondition(goal, ">=", 1);
        var saved = RuleProject.FromJson(document.Capture().ToJson());
        Assert.Equal(1, saved.World.Missions.Single(m => m.Metric == Access).Target);
        document.History.Undo();
        Assert.Equal(3, scene.World.Missions.Single(m => m.Metric == Access).Target);
        document.History.Redo();
        Assert.Equal(1, scene.World.Missions.Single(m => m.Metric == Access).Target);
        using var played = WorldLoader.CreateProject(saved, enableRendering: false);
        Assert.Equal(MissionState.Reached, played.MissionStatus().Single(m => m.Goal.Metric == Access).State);
        Assert.Equal(3, goals[Access].Goal.Target);
    }

    [Fact]
    public void TruckAndRailReceiptsCountExactlyOnceAcrossSaves()
    {
        using var w = Open();
        var line = Assert.Single(w.Logistics.Railways);
        w.Logistics.StackAt(line.From).Add(2, 30);
        w.QueueSendVehicle(w.Logistics.Trucks.Single().Id, line.From, line.To, true);
        w.ExecutePendingCommands();
        for (int i = 0; i < 1800 && w.DeliveredTimber == 0; i++) w.Update(1d / 30);
        Assert.InRange(w.DeliveredTimber, .001, 2);
        Assert.Equal(w.DeliveredTimber, w.MissionValue(Delivered));
        Assert.Equal(0, line.Delivered);
        Reload(w);
        for (int i = 0; i < 1800 && w.DeliveredTimber < 1.9999; i++) w.Update(1d / 30);
        Assert.Equal(2, w.MissionValue(Delivered), 4);
        line = Assert.Single(w.Logistics.Railways);
        w.Logistics.StackAt(line.From).Add(6, 90);
        w.QueueRailService(line.From, true);
        w.ExecutePendingCommands();
        for (int i = 0; i < 300 && line.Delivered == 0; i++) w.Update(1d / 30);
        Assert.Equal(6, line.Delivered, 4);
        Reload(w);
        Assert.Equal(8, w.MissionValue(Delivered), 4);
    }

    [Fact]
    public void RoundedAreaMustNotImplyCompletion()
    {
        const double planted = .09765625, target = .098;
        Assert.NotEqual(EstateGoals.Value(Planted, target), EstateGoals.Value(Planted, planted));
        Assert.StartsWith("<", EstateGoals.Value(Delivered, 3.99997, 4));
        Assert.Equal(0.001.ToString("0.000"), EstateGoals.Value(Delivered, .001));
        Assert.DoesNotContain("<", EstateGoals.Value(Delivered, 0, .001));
        Assert.True(EstateGoals.Fraction(MissionState.Active, ">=", planted, target) <= .99f);
        Assert.Equal(1, EstateGoals.Fraction(MissionState.Reached, ">=", target, target));
    }

    [Fact]
    public void TrailWearAndRepairRefreshCoverageEvenWhenTheRoadLayoutIsUnchanged()
    {
        using var w = Open();
        w.QueueSkidTrailPath(50, 55, false);
        w.ExecutePendingCommands();
        Assert.Equal(3, w.MissionValue(Access));
        ulong layout = w.Map.NavigationVersion;
        Assert.True(w.Map.SetSkidTrailState(52, .99f, 0));
        w.Update(1d / 30);
        Assert.Equal(2, w.MissionValue(Access));
        Assert.True(w.Map.SetSkidTrailState(52, 0, 0));
        w.Update(1d / 30);
        Assert.Equal(layout, w.Map.NavigationVersion);
        Assert.Equal(3, w.MissionValue(Access));
    }

    [Fact]
    public void MovingAParcelWhilePausedRefreshesRoadCoverageImmediately()
    {
        using var w = Open();
        Assert.Equal(2, w.MissionValue(Access));
        w.QueueBoundaryChange(w.Logistics.CompartmentAt(56), [84, 100, 101, 85]);
        w.ExecutePendingCommands();
        Assert.Equal(3, w.Logistics.CompartmentAt(84)?.Number);
        Assert.Equal(3, w.MissionValue(Access));
        w.QueueBoundaryChange(w.Logistics.CompartmentAt(84), [56, 72, 73, 57]);
        w.ExecutePendingCommands();
        Assert.Equal(2, w.MissionValue(Access));
    }

    [Fact]
    public void LoadingALegacyReceiptCounterStartsWithNoCreditForEarlierYears()
    {
        using var w = Open();
        var line = Assert.Single(w.Logistics.Railways);
        w.Logistics.StackAt(line.From).Add(6, 90);
        w.QueueRailService(line.From, true);
        w.ExecutePendingCommands();
        for (int i = 0; i < 300 && line.Delivered == 0; i++) w.Update(1d / 30);
        using var data = new MemoryStream();
        w.Save(data);
        var json = System.Text.Json.Nodes.JsonNode.Parse(data.ToArray())!;
        Assert.True(json["checkpoint"]!.AsObject().Remove("estateYear"));
        using var old = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()));
        w.Load(old);
        Assert.Equal(6, w.DeliveredTimber, 4);
        Assert.Equal(0, w.MissionValue(Delivered));
        w.Logistics.StackAt(line.From).Add(2, 30);
        for (int i = 0; i < 300 && w.DeliveredTimber < 8; i++) w.Update(1d / 30);
        Reload(w);
        Assert.Equal(2, w.MissionValue(Delivered), 4);
        Assert.Equal(8, w.DeliveredTimber, 4);
    }

    [Fact]
    public void GoalShortcutsFindWorkBeyondTheTwoDiaryCardsAndNeverPlaceAnOrder()
    {
        using var w = Open();
        var advice = ForestYearTests.Read(w);
        Assert.Equal(ForestJob.Plant, advice.GoalAction(Planted)?.Job);
        Assert.Null(advice.GoalAction(Tended));
        Assert.Equal(ForestJob.Thin, advice.GoalAction(Delivered)?.Job);
        var link = Assert.IsType<ForestTask>(advice.GoalAction(Access));
        Assert.Equal(ForestJob.Connect, link.Job);
        Assert.Contains(link.Tile, w.Logistics.Compartments[2].Tiles);
        Assert.Empty(w.Logistics.Sites);
        Assert.False(w.HasQueuedOrRunningCommands);
        w.QueueCompartmentOrder(163, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        w.QueueCompartmentOrder(136, CompartmentWork.Thin, 30);
        w.ExecutePendingCommands();
        advice = ForestYearTests.Read(w);
        Assert.Equal(ForestJob.Haul, advice.GoalAction(Delivered)?.Job);
        Assert.Equal(ForestJob.Tend, advice.GoalAction(Tended)?.Job);
        Assert.False(w.Logistics.Railways.Single().Running);
    }

    [Fact]
    public void MarchResetsWorkAndReceiptsButKeepsTheRoadsAndLifetimeDeliveries()
    {
        using var w = Open();
        w.QueueCompartmentOrder(163, CompartmentWork.Plant, (int)ForestSpecies.Oak);
        w.QueueCompartmentOrder(163, CompartmentWork.Tend);
        var line = Assert.Single(w.Logistics.Railways);
        w.Logistics.StackAt(line.From).Add(6, 90);
        w.QueueRailService(line.From, true);
        w.ExecutePendingCommands();
        w.Update(1d / 30);
        Assert.Equal(6, line.Cargo);
        Assert.Equal(0, w.MissionValue(Delivered));
        for (int i = 0; i < 300 && line.Delivered == 0; i++) w.Update(1d / 30);
        Reload(w);
        Assert.Equal(6, w.MissionValue(Delivered), 4);
        Assert.Equal(6, w.Logistics.Mills.Sum(m => m.YearReceived), 4);
        Assert.Equal(4 * w.TileArea / 10000, w.MissionValue(Planted), 8);
        Assert.Equal(w.MissionValue(Planted), w.MissionValue(Tended));
        w.QueueCalendarSpeed(ForestCalendar.MaximumSpeed);
        w.ExecutePendingCommands();
        for (int i = 0; i < 3600 && new ForestWorkCalendar(w.Forest.ForestYear).YearNumber == 1; i++)
            w.Update(1d / 30);
        Assert.Equal(2, new ForestWorkCalendar(w.Forest.ForestYear).YearNumber);
        var (closed, opened) = w.YearClosing!.Value;
        Assert.Equal((1L, 2L), (closed.Year, opened.Year));
        Assert.Equal(4, closed.PlantedTiles);
        Assert.Equal(6, opened.OpeningDeliveries - closed.OpeningDeliveries, 4);
        Assert.All(w.Logistics.Mills, m => Assert.Equal(0, m.YearReceived));
        Assert.True(w.Expenses > 0);
        // Nothing happened yet this year, so the save leaves the year out; its opening balance is then read back from the money.
        Assert.Null(w.CaptureCheckpoint().EstateYear);
        Reload(w);
        Assert.Null(w.CaptureCheckpoint().EstateYear);
        Assert.Equal(0, w.MissionValue(Planted));
        Assert.Equal(0, w.MissionValue(Tended));
        Assert.Equal(0, w.MissionValue(Delivered));
        Assert.Equal(6, w.DeliveredTimber, 4);
        Assert.Equal(w.Logistics.Compartments.Count - ForestYearTests.Read(w).Disconnected, w.MissionValue(Access));
    }
}
