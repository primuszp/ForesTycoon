using System.Diagnostics;
using System.Text.Json;

namespace ForesTycoon.Tests;

[SpeciesBook]
public class SavedWorldTransitionTests
{
    [Fact]
    public void CurvedEstateCanBePreparedDuringSlicedSaveLoading()
    {
        var map = new TerrainMap(TerrainSettings.Default.WithNodeSize(9, 77), (_, _) => 4);
        using var terrain = new Terrain(map, deferGeometry: true);
        using var work = terrain.SetCurvedEstateWork(true).GetEnumerator();
        while (SimulationWork.MoveNext(work)) { }
        Assert.True(terrain.CurvedEstate);
    }

    [Fact]
    public void CancellingASessionBeforeTheTickBoundaryLeavesOtherRequestsIntact()
    {
        using var world = new SimulationWorld(TerrainSettings.Default.WithNodeSize(9, 17));
        var original = world.Map;
        Assert.False(world.ContinueUpdate(1d / 30, 1));
        var session = new WorldLoadSession();
        Assert.True(session.Start(world, "cancel-before-read.save"));
        var next = world.RequestScenario(SimulationWorld.DefaultScenario(seed: 42, size: 16));
        session.Cancel();
        Assert.True(session.TryFinish(world, out var outcome));
        Assert.False(outcome.Applied);
        Assert.Null(outcome.Error);
        while (!world.ContinueUpdate(1d / 30, 64)) { }
        Assert.True(world.GenerationPending);
        Assert.Same(original, world.Map);
        world.CancelGeneration();
        Assert.True(next.IsCompletedSuccessfully);
    }

    [Fact]
    public void FleetRouteQueriesRemainBoundToTheirOwnTerrainAcrossReplacement()
    {
        using var source = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 42), (_, _) => 4));
        source.Map.BuildRoadTilePath(34, 50, RoadPaving.Macadam);
        using var save = new MemoryStream();
        source.Save(save);
        using var live = new SimulationWorld(new TerrainMap(TerrainSettings.Default.WithNodeSize(17, 17), (_, _) => 2));
        var retiredFleet = live.VehicleState;
        save.Position = 0;
        live.Load(save);
        int[] road = [34, 50];
        Assert.Throws<ArgumentException>(() => retiredFleet.RoadRouteFactory(road));
        var expected = source.VehicleState.RoadRouteFactory(road).Sample(0);
        Assert.Equal(expected, live.VehicleState.RoadRouteFactory(road).Sample(0));
        var route = new WorkResult<VehicleRoadRoute>();
        SimulationWork.Complete(live.VehicleState.RoadRouteWorkFactory(road, route));
        Assert.Equal(expected, route.Value.Sample(0));
    }

    [Fact]
    public async Task WorkingHarvesterRestoresAtABoundaryAndContinuesTheSameHaul()
    {
        using var source = WorldLoader.CreateStart(WorldLoader.ResolveSceneProjectPath(OakHaulScenario.ScenePath), false);
        ProcessorPickupProbe.Prepare(source);
        do { source.Update(1d / 30); }
        while (source.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester).Cargo == 0 && source.SimulationTick < 1800);
        Assert.True(source.Logistics.Machines.Single(m => m.Kind == ForestMachineKind.Harvester).Cargo > 0);
        source.QueueElevationEdit(0, 1, 0, 1); // Pending input must survive, without executing during restore.
        string path = Path.GetTempFileName();
        try {
            using (var stream = File.Create(path)) source.Save(stream);
            using var live = new GameWorld(TerrainSettings.Default.WithNodeSize(9, 77), enableRendering: false);
            var original = live.Map;
            Assert.False(live.ContinueUpdate(1d / 30, 1));
            var load = live.RequestLoad(path);
            Assert.False(live.GenerationPending);
            while (!live.ContinueUpdate(1d / 30, 64)) { }
            Assert.True(live.GenerationPending);
            live.ContinueGeneration(1);
            Assert.Same(original, live.Map);
            Finish(live);
            Assert.Same(live.Map, await load);
            Assert.NotSame(original, live.Map);
            Assert.Equal(0UL, live.LastLoadReplayedTicks);
            Assert.Equal(source.SimulationTick, live.SimulationTick);
            Assert.Equal(1, live.CaptureCheckpoint().PendingCommands);
            Assert.Equal(source.ExecutePendingCommands(), live.ExecutePendingCommands());
            for (int i = 0; i < 60; i++) { source.Update(1d / 30); live.Update(1d / 30); }
            Assert.Equal(JsonSerializer.Serialize(source.CaptureCheckpoint()), JsonSerializer.Serialize(live.CaptureCheckpoint()));
        } finally { File.Delete(path); }
    }

    [Fact]
    public async Task CancelAndCorruptSaveKeepTheCurrentEstateUsable()
    {
        using var live = new GameWorld(TerrainSettings.Default.WithNodeSize(9, 17), enableRendering: false);
        var original = live.Map;
        string path = Path.GetTempFileName();
        try {
            SaveGameFile.Write(path, stream => live.Save(stream));
            var cancelled = live.RequestLoad(path);
            live.ContinueGeneration(1);
            live.CancelGeneration();
            Assert.Null(await cancelled);
            Assert.Same(original, live.Map);
            live.Update(1d / 30);
            SaveGameFile.Write(path, stream => stream.WriteByte((byte)'{'));
            var failed = live.BeginLoad(path);
            Finish(live);
            Assert.Null(await failed.Completion);
            Assert.NotEmpty(live.GenerationError);
            Assert.Same(original, live.Map);
            live.Update(1d / 30);
            Assert.Equal(2UL, live.SimulationTick);
            SaveGameFile.Write(path, stream => live.Save(stream));
            string failureMessage = failed.Error;
            Assert.False(string.IsNullOrWhiteSpace(failureMessage));
            var retried = live.BeginLoad(path);
            Finish(live);
            Assert.Same(live.Map, await retried.Completion);
            Assert.True(retried.AppliedTo(live));
            Assert.Null(retried.Error);
            Assert.False(failed.AppliedTo(live));
            Assert.Equal(failureMessage, failed.Error);
            Assert.NotSame(original, live.Map);
            Assert.Equal(2UL, live.SimulationTick);
        } finally { File.Delete(path); }
    }

    [Fact]
    public async Task SavingWaitsForAReaderThatIsAboutToFinish()
    {
        string path = Path.GetTempFileName();
        try {
            var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var release = Task.Run(async () => { await Task.Delay(60); reader.Dispose(); });
            SaveGameFile.Write(path, stream => stream.WriteByte(42));
            await release;
            Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(path));
        } finally { File.Delete(path); }
    }

    [Fact]
    public void RestoredEstateKeepsItsRulesUntilANewEditorPublication()
    {
        string directory = Directory.CreateTempSubdirectory("estate-rules-").FullName;
        try {
            using var world = new GameWorld(TerrainSettings.Default.WithNodeSize(9, 42), enableRendering: false);
            string path = Path.Combine(directory, "scene.project.json");
            using var saved = new MemoryStream();
            world.Save(saved);
            var project = world.RuleProjectDocument;
            project.Name = "Korábban közzétett szabály";
            File.WriteAllText(path, project.ToJson());
            var link = new RuleProjectLink(path);
            link.Poll(world, 1, false);
            world.ExecutePendingCommands();
            Assert.Equal(project.Name, world.ActiveRuleProjectName);

            saved.Position = 0;
            world.Load(saved);
            link.ResumeCheckpoint(world);
            link.Poll(world, 1, false);
            Assert.Equal(0, world.ExecutePendingCommands());
            Assert.NotEqual(project.Name, world.ActiveRuleProjectName);
            project.Name = "Új szabály a betöltött világban";
            File.WriteAllText(path, project.ToJson());
            link.Poll(world, 1, false);
            Assert.Equal(1, world.ExecutePendingCommands());
            Assert.Equal(project.Name, world.ActiveRuleProjectName);
        } finally { Directory.Delete(directory, recursive: true); }
    }

    private static void Finish(GameWorld world)
    {
        var timer = Stopwatch.StartNew();
        while (world.GenerationPending) {
            world.ContinueGeneration(64);
            if (timer.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException(world.GenerationStage);
        }
    }
}
