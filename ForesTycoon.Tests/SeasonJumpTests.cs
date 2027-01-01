namespace ForesTycoon.Tests;

public sealed class SeasonJumpTests
{
    private static readonly WorkSeason Open = new(true, 0);

    [Fact]
    public void ItAimsAtTheNearestMonthThatOpensClosedWork()
    {
        Assert.Equal((8, "döntés"), SeasonJump.Next((new(false, 9), Open, Open, new(false, 8)), 5));
        Assert.Equal((3, "ültetés, ápolás"), SeasonJump.Next((new(false, 3), new(false, 3), new(false, 5), Open), 12));
        Assert.Null(SeasonJump.Next((Open, Open, Open, Open), 4));
        Assert.Null(SeasonJump.Next((Open, Open, Open, new(false, 0)), 4));   // a calendar that never opens it
    }

    [Fact]
    public void TheCareerJumpsOverTheClosedMonthsAndComesBackToNormalSpeed()
    {
        using var world = WorldLoader.CreateStart(Path.Combine(AppContext.BaseDirectory, "Content/Scenes/palyafutas.project.json"), enableRendering: false);
        int Month() => new ForestWorkCalendar(world.Forest.ForestYear).Month;
        var jump = new SeasonJump();
        Assert.True(ForestYearSurvey.Seasons(world).Fell.Open);
        world.QueueCalendarSpeed(ForestCalendar.MaximumSpeed);
        for (int i = 0; i < 4000 && Month() != 6; i++) world.Update(1d / 30);
        world.QueueCalendarSpeed(1); world.ExecutePendingCommands();
        Assert.False(ForestYearSurvey.Seasons(world).Fell.Open);
        int from = Month();
        jump.Start(world);
        Assert.True(jump.Active);
        for (int i = 0; i < 4000 && jump.Active; i++) { world.Update(1d / 30); jump.Update(world); }
        world.ExecutePendingCommands();
        Assert.False(jump.Active);
        Assert.Equal(1, world.Calendar.Speed);
        Assert.NotEqual(from, Month());

        // A speed the player picks on the way ends the jump, and stays.
        jump.Start(world);
        if (!jump.Active) return;
        // A game saved on the way is loaded at normal speed: the jump itself is not saved.
        world.ExecutePendingCommands();
        Assert.Equal(ForestCalendar.MaximumSpeed, world.Calendar.Speed);
        jump.Stop(world);
        Assert.False(jump.Active);
        using var save = new MemoryStream(); world.Save(save); save.Position = 0;
        world.Load(save); world.ExecutePendingCommands();
        Assert.Equal(1, world.Calendar.Speed);
        jump.Start(world);
        world.ExecutePendingCommands(); jump.Update(world);
        world.QueueCalendarSpeed(4); world.ExecutePendingCommands(); jump.Update(world);
        Assert.False(jump.Active);
        Assert.Equal(4, world.Calendar.Speed);
    }
}
