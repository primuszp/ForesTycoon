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
    public void UnknownBaseIsRejected() =>
        Assert.Throws<InvalidDataException>(() => RuleProject.FromJson("""{"schema":"forest-rule-project","version":23,"base":"other"}"""));
}
