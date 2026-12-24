namespace ForesTycoon.Tests;

public class StartMenuTests
{
    [Fact]
    public void APlainLaunchOpensTheMenu() => Assert.True(StartMenu.ShowsAtStart([], hasProbe: false));

    [Fact]
    public void TheForestDetailChoiceKeepsTheMenu() => Assert.True(StartMenu.ShowsAtStart(["--forest-detail", "high"], hasProbe: false));

    [Theory]
    [InlineData("--smoke-test")]
    [InlineData("--scene-project")]
    [InlineData("--world")]
    [InlineData("--oak-haul")]
    [InlineData("--capture-frame")]
    [InlineData("--capture-seasons")]
    [InlineData("--profile-frames")]
    public void SwitchesBypassTheMenu(string argument) => Assert.False(StartMenu.ShowsAtStart([argument, "x"], hasProbe: false));

    [Fact]
    public void AProbeBypassesTheMenu() => Assert.False(StartMenu.ShowsAtStart([], hasProbe: true));

    [Fact]
    public void TheForestYearIsTheRecommendedStartAndHasStakes()
    {
        var first = Scenarios.All[0];
        Assert.True(first.Recommended);
        Assert.False(first.FreePlay);
        Assert.Contains("erdoev", first.SceneFile);
        Assert.All(Scenarios.All, scenario => Assert.True(File.Exists(scenario.Path()), scenario.SceneFile));
    }

    [Fact]
    public void AStartedScenarioCarriesItsStakesAndAnUnknownSceneIsFreePlay()
    {
        Assert.False(Scenarios.SessionFor(@"C:\x\Content\Scenes\erdoev.project.json").FreePlay);
        Assert.Equal(Scenarios.All[0].Title, Scenarios.SessionFor("erdoev.project.json").Scene);
        Assert.True(Scenarios.SessionFor("kettos-gerinc.project.json").FreePlay);
        Assert.True(Scenarios.SessionFor("sajat.project.json").FreePlay);
        Assert.True(Scenarios.SessionFor(null).FreePlay);
    }
}
