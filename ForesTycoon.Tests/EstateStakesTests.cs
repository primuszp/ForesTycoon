namespace ForesTycoon.Tests;

public class EstateStakesTests
{
    private static readonly EstateSession Staked = new(FreePlay: false);

    [Fact]
    public void TheFirstYearAtTheCreditLineOnlyWarns()
    {
        var (session, outcome) = EstateStakes.AtYearClose(Staked, -30000, 30000);
        Assert.Equal(YearOutcome.Warned, outcome);
        Assert.True(session.Warned);
    }

    [Fact]
    public void ASecondYearAtTheCreditLineIsBankruptcy() =>
        Assert.Equal(YearOutcome.Bankrupt, EstateStakes.AtYearClose(Staked with { Warned = true }, -31000, 30000).Outcome);

    [Fact]
    public void AGoodYearClearsTheWarning()
    {
        var (session, outcome) = EstateStakes.AtYearClose(Staked with { Warned = true }, -29999, 30000);
        Assert.Equal(YearOutcome.Fine, outcome);
        Assert.False(session.Warned);
    }

    [Fact]
    public void FreePlayNeverWarns() =>
        Assert.Equal(YearOutcome.Fine, EstateStakes.AtYearClose(new EstateSession(), -90000, 30000).Outcome);

    [Fact]
    public void AnEstateIsCompletedOnceWhenEveryMissionIsReached()
    {
        var (session, completed) = EstateStakes.Completion(Staked, [MissionState.Reached, MissionState.Reached]);
        Assert.True(completed);
        Assert.False(EstateStakes.Completion(session, [MissionState.Reached, MissionState.Reached]).Completed);
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { (int)MissionState.Reached, (int)MissionState.Active })]
    [InlineData(new[] { (int)MissionState.Reached, (int)MissionState.Failed })]
    public void NoMissionsOrAnOpenOneIsNotCompletion(int[] missions) =>
        Assert.False(EstateStakes.Completion(Staked, missions.Select(state => (MissionState)state).ToArray()).Completed);

    [Fact]
    public void AYearCloseIsJudgedOnce()
    {
        Assert.True(EstateStakes.Due(Staked, closedYear: 1));
        Assert.False(EstateStakes.Due(Staked with { StakesYear = 1 }, closedYear: 1));   // the same close seen again after a load
        Assert.True(EstateStakes.Due(Staked with { StakesYear = 1 }, closedYear: 2));
    }

    [Fact]
    public void TheVerdictNamesTheOutcomeBeforeTheGoals()
    {
        Assert.Contains("csőd", EstateStakes.Verdict(5, 5, 1000, YearOutcome.Bankrupt), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("hitelkeret", EstateStakes.Verdict(5, 5, 1000, YearOutcome.Warned));
        Assert.NotEqual(EstateStakes.Verdict(5, 5, 1000, YearOutcome.Fine), EstateStakes.Verdict(0, 5, -1000, YearOutcome.Fine));
    }
}
