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
    public void ASceneStoresItsPassingPlaceAndCanRemoveItAgain()
    {
        var project = RuleProject.CreateDefault();
        project.World = new();
        string original = project.ToSceneJson();
        project.World.PassingPlaces.Add(new() { From = 50, To = 146 });
        var copy = RuleProject.FromProjectJson(project.ToSceneJson());
        var section = Assert.Single(copy.World.PassingPlaces);
        Assert.Equal((50, 146), (section.From, section.To));
        copy.World.PassingPlaces.Clear();
        Assert.Equal(original, copy.ToSceneJson());
    }

    [Fact]
    public void UnknownBaseIsRejected() =>
        Assert.Throws<InvalidDataException>(() => RuleProject.FromJson("""{"schema":"forest-rule-project","version":23,"base":"other"}"""));

    // A scene that carries a copy of the shipped rules misses every later fix to them.
    [Theory]
    [InlineData("opening")]
    [InlineData("erdoev")]
    [InlineData("kettos-gerinc")]
    [InlineData("palyafutas")]
    [InlineData("tolgyes-fuvar")]
    [InlineData("tolgyes-telepites")]
    public void ShippedScenesStoreOnlyTheirDifferences(string scene)
    {
        string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content/Scenes", scene + ".project.json"));
        var project = RuleProject.FromProjectJson(text);
        Assert.Contains("\"base\": \"default\"", text);
        Assert.Equal(project.ToSceneJson().ReplaceLineEndings("\n").TrimEnd(), text.ReplaceLineEndings("\n").TrimEnd());
    }

    [Theory]
    [InlineData("""{"tuning":7,"rules":{"$items":[{"name":"x"}]}}""")]
    [InlineData("""{"rules":{"$items":[{"id":"a"},{"id":"a"}]}}""")]
    [InlineData("""{"rules":{"$remove":[7]}}""")]
    public void DamagedDifferencesAreRefused(string differences)
    {
        string scene = """{"schema":"forest-rule-project","version":23,"base":"default",""" + differences[1..];
        Assert.Throws<InvalidDataException>(() => RuleProject.FromProjectJson(scene));
    }

    [Fact]
    public void AParkedMachineDoesNotWearWhileItWaitsForItsSeason()
    {
        var rules = new LogisticsRuleEvaluator();
        double Upkeep(string kind, double state, double allow, double broken = 0) => rules.Evaluate(null, "control.upkeep", kind, 1,
            new(MachineState: state, MachineWorking: 1, DecisionAllow: allow, MachineBroken: broken));
        foreach (string kind in new[] { "logisticsProcessor", "logisticsForwarder" }) {
            Assert.Equal(0, Upkeep(kind, state: 0, allow: 1));
            Assert.Equal(2, Upkeep(kind, state: 1, allow: 1));
            Assert.Equal(2, Upkeep(kind, state: 0, allow: 0, broken: 1));
        }
    }
}
