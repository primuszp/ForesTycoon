namespace ForesTycoon.Tests;

public sealed class RuntimeHudTests
{
    [Fact]
    public void LiveTrafficLabelFollowsTheManoeuvreAndClearsOnRelease()
    {
        var truck = new Vehicle(1, [1, 2], 1);
        Assert.Null(RuntimeHud.TrafficStatus(truck));
        truck.TrafficReason = "Munkagépre vár";
        truck.TrafficWait = 2;
        Assert.Equal("Munkagépre vár", RuntimeHud.TrafficStatus(truck));
        truck.TrafficWait = 0;
        truck.Aside = new(0, 7);
        Assert.Equal("Álló járművet kerül", RuntimeHud.TrafficStatus(truck));
        truck.Aside = null;
        truck.Passing = new(2, 7);
        Assert.Equal("Álló járművet kerül", RuntimeHud.TrafficStatus(truck));
        truck.Passing = null;
        Assert.Null(RuntimeHud.TrafficStatus(truck));
    }

    [Theory]
    [InlineData(720)]
    [InlineData(1080)]
    public void ExpandedToolsLeaveRoomForJournalAndMap(int height)
    {
        float dockTop = height - 86;
        var maximum = RuntimeHud.ToolsHeight(dockTop, 90);
        Assert.True(dockTop - 8 - maximum >= 90 + 220);
        Assert.True(maximum >= 290);
    }

    [Fact]
    public void ResizingTo720pKeepsVisibleRouteAtSameRelativePosition()
    {
        var camera = new IsometricCamera { ScreenX = 12, ScreenY = -8, Zoom = 30, TargetZoom = 30 };
        camera.Resize(1920, 1080, 1280, 720);
        Assert.Equal(360, (30 - camera.ScreenX) * camera.Zoom, 3);
        Assert.Equal(440, (14 - camera.ScreenY) * camera.Zoom, 3);
        Assert.Equal(camera.Zoom, camera.TargetZoom);
        camera.Resize(1280, 720, 1920, 1080);
        Assert.Equal(30, camera.Zoom, 3);
        Assert.Equal(12, camera.ScreenX, 3);
    }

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
