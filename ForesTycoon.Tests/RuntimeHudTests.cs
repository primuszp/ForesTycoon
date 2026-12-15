namespace ForesTycoon.Tests;

public sealed class RuntimeHudTests
{
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    public void RoadPreviewKeepsClearOfStatusJournalAndOpenToolStrip(int width, int height)
    {
        var area = RuntimeHud.PlanArea(width, height, 96);
        Assert.True(area.Top > 96 && area.Bottom <= height - 300);
        Assert.True(area.Left > 0 && area.Right < width - 364);
        Assert.True(area.Width >= width * .6 && area.Height >= height * .35);
    }

    [Theory]
    [InlineData(1280, 360, 1060)]
    [InlineData(1920, 360, 1700)]
    [InlineData(1280, 420, 1060)]
    public void DockAndToolsStayBetweenCornerPanels(int width, int tempoRight, int mapLeft)
    {
        var hud = RuntimeHud.Layout(width, tempoRight, mapLeft);
        Assert.True(hud.DockCentre - hud.DockWidth / 2 > tempoRight);
        Assert.True(hud.DockCentre + hud.DockWidth / 2 < mapLeft);
        Assert.True(hud.ToolsCentre - hud.ToolsWidth / 2 >= 16);
        Assert.True(hud.ToolsCentre + hud.ToolsWidth / 2 < mapLeft);
        Assert.True(hud.ToolsWidth >= 10 * 84 + 9 * 8 + 28);
        Assert.True(hud.DockWidth >= 5 * 104 + 4 * 8 + 28);
    }

    [Fact]
    public void ObjectiveFollowsActiveAnnualThenStoryGoalsAndHandlesEmptyScenes()
    {
        MissionProgress Goal(string title, MissionState state) => new(new() { Title = title }, 1, state);
        var reached = Goal("Ültetés", MissionState.Reached);
        var failed = Goal("Út", MissionState.Failed);
        var active = Goal("Szállítás", MissionState.Active);
        var story = Goal("Egyenleg", MissionState.Active);
        Assert.Equal(active, RuntimeHud.Objective([reached, active], [story]));
        Assert.Equal(story, RuntimeHud.Objective([reached], [failed, story]));
        Assert.Null(RuntimeHud.Objective([], [failed, reached]));
        Assert.Null(RuntimeHud.Objective([], []));
    }
}
