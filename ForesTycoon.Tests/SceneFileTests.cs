namespace ForesTycoon.Tests;

public sealed class SceneFileTests
{
    [Fact]
    public void UnchangedSceneStoresOnlyItsIdentity()
    {
        var shipped = RuleProject.CreateDefault();
        string scene = shipped.ToSceneJson();
        Assert.True(scene.Length < 300, scene);
        Assert.Equal(shipped.ContentRevision(), RuleProject.FromJson(scene).ContentRevision());
    }

    [Fact]
    public void EditedSceneRoundTripsThroughItsDifferences()
    {
        var project = RuleProject.CreateDefault();
        project.Name = "Próbapálya";
        project.Tuning["PlantingCostPerHa"] = 1234;
        project.Tuning.Remove(project.Tuning.Keys.First());
        project.Rules[0].Enabled = !project.Rules[0].Enabled;
        project.Rules.RemoveAt(1);
        project.Rules.Add(new WorldRule { Id = "proba.uj" });
        project.Behaviors.Graphs[3].Kind += "-x";
        project.Behaviors.Graphs.RemoveAt(5);
        (project.Rules[2], project.Rules[3]) = (project.Rules[3], project.Rules[2]);
        project.Rules.Insert(4, new WorldRule { Id = "proba.kozepen" });

        string scene = project.ToSceneJson();

        Assert.True(scene.Length < project.ToJson().Length / 2);
        Assert.Equal(project.ContentRevision(), RuleProject.FromJson(scene).ContentRevision());
    }

    [Fact]
    public void ProjectWithoutSeasonsKeepsEveryMonthOpen()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(RuleProject.CreateDefault().ToJson())!;
        json["tuning"]!["SeasonalForestry"] = 0;
        json["tuning"]!["ForestWorkReach"] = 0;

        var project = RuleProject.FromJson(json.ToJsonString());

        Assert.DoesNotContain("SeasonalForestry", project.Tuning.Keys);
        Assert.DoesNotContain("ForestWorkReach", project.Tuning.Keys);
        foreach (var (hook, value) in new[] { ("forest.plantSeason", 1d), ("forest.fellSeason", 1d), ("forest.campRation", 0d) }) {
            var graph = Assert.Single(project.Behaviors.Graphs, g => g.Hook == hook);
            Assert.Equal(value, Assert.Single(graph.Nodes).Value);
        }
        Assert.Equal(RuleProject.CreateDefault().Behaviors.Graphs.Single(g => g.Hook == "forest.careSeason").Nodes.Count,
            project.Behaviors.Graphs.Single(g => g.Hook == "forest.careSeason").Nodes.Count);
    }

    [Fact]
    public void UnknownBaseIsRejected() =>
        Assert.Throws<InvalidDataException>(() => RuleProject.FromJson("""{"schema":"forest-rule-project","version":23,"base":"other"}"""));
}
