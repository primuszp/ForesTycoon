using System.Diagnostics;
using System.Text.Json;

namespace ForesTycoon.Tests;

[Collection("SpeciesBook")]
public class SavedWorldTransitionTests
{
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
            var failed = live.RequestLoad(path);
            Finish(live);
            Assert.Null(await failed);
            Assert.NotEmpty(live.GenerationError);
            Assert.Same(original, live.Map);
            live.Update(1d / 30);
            Assert.Equal(2UL, live.SimulationTick);
            SaveGameFile.Write(path, stream => live.Save(stream));
            var retried = live.RequestLoad(path);
            Finish(live);
            Assert.Same(live.Map, await retried);
            Assert.NotSame(original, live.Map);
            Assert.Equal(2UL, live.SimulationTick);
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
            var link = new RuleProjectLink(path, bootstrapAlgorithms: false);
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
