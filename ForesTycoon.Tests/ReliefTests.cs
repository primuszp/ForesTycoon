namespace ForesTycoon.Tests;

public sealed class ReliefTests
{
    private static GameWorld Build(int maxHeight)
    {
        var project = GameWorld.DefaultRuleProject(); project.Algorithms = null;
        project.World = GameWorld.DefaultScenario(42, 64);
        project.World.MaxHeight = maxHeight;
        project.World.ElevationZones = ElevationZoneDefinition.Defaults(maxHeight);
        return WorldLoader.CreateProject(project);
    }

    [Fact]
    public void ScenesKeepTheirOldReliefAndTheReliefStaysInRange()
    {
        var old = RuleProject.FromJson("{\"schema\":\"forest-rule-project\",\"version\":5,\"name\":\"régi\",\"world\":{\"name\":\"régi pálya\"}}").World;
        Assert.Equal(6, old.MaxHeight);
        Assert.Equal(new[] { 1, 3, 5, 99 }, ElevationZoneDefinition.Defaults(6).Select(z => z.MaxLevel));
        Assert.Equal(new[] { 1, 4, 8, 99 }, ElevationZoneDefinition.Defaults(16).Select(z => z.MaxLevel));
        var scenario = GameWorld.DefaultScenario();
        scenario.MaxHeight = 17;
        Assert.Throws<InvalidDataException>(scenario.Validate);
        scenario.MaxHeight = 3;
        Assert.Throws<InvalidDataException>(scenario.Validate);
    }
}
