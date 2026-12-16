using System.Text.Json;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class WorldLoaderTests
{
    [Fact]
    public void OpeningIsDeterministicUnderTheAuthoredRules()
    {
        using var world = WorldLoader.CreateOpening(false);
        using var replay = WorldLoader.CreateOpening(false);
        var expected = OpeningSceneReference.Fingerprints(replay);
        var actual = OpeningSceneReference.Fingerprints(world);
        Assert.Equal(expected.Count, actual.Count);
        foreach (var pair in expected) Assert.Equal(pair.Value, actual[pair.Key]);
        Assert.NotEmpty(world.RuleProjectDocument.Rules);
        Assert.False(world.HasPresentation);
    }

    [Fact]
    public void ProjectLoaderMatchesScenarioRestartIncludingPaintAndRules()
    {
        var project = GameWorld.DefaultRuleProject();
        project.World = GameWorld.DefaultScenario(11, 16);
        using var legacy = new GameWorld(GameWorld.ScenarioSettings(project.World), enableRendering: false);
        int dry = Enumerable.Range(0, 256).First(t => t > 70 && legacy.TileSpecies(t) != ForestSpecies.None);
        project.World.ForestPaint[dry] = "Oak";
        project.World.HeightPaint[0] = 0;
        project.World.SoilPaint[dry] = project.World.SoilTypes.Last().Id;
        project.World.Springs[dry] = 2;
        legacy.QueueRuleProject(project); legacy.ExecutePendingCommands();
        legacy.StartScenario(project.World);
        using var loaded = WorldLoader.CreateProject(project);
        Assert.Equal(JsonSerializer.Serialize(legacy.CaptureCheckpoint()), JsonSerializer.Serialize(loaded.CaptureCheckpoint()));
        Assert.Equal(0, loaded.Map.NodeHeight(0));
        Assert.Equal(ForestSpecies.Oak, loaded.TileSpecies(dry));
        Assert.Equal(project.World.SoilTypes.Count - 1, loaded.SoilIndex(dry));
        string original = loaded.RuleProjectDocument.ToJson();
        project.World.ForestPaint.Clear();
        Assert.Equal(original, loaded.RuleProjectDocument.ToJson());
        for (int i = 0; i < 30; i++) { legacy.Update(1d / 30); loaded.Update(1d / 30); }
        Assert.Equal(JsonSerializer.Serialize(legacy.CaptureCheckpoint()), JsonSerializer.Serialize(loaded.CaptureCheckpoint()));
    }

    [Fact]
    public void OpeningSaveRoundTripPreservesState()
    {
        using var original = WorldLoader.CreateOpening(false);
        using var stream = new MemoryStream(); original.Save(stream); stream.Position = 0;
        using var restored = WorldLoader.CreateOpening(false); restored.Load(stream);
        Assert.Equal(OpeningSceneReference.Fingerprints(original).ToArray(), OpeningSceneReference.Fingerprints(restored).ToArray());
    }
}
