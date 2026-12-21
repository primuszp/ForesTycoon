using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

public sealed class MissionSentenceTests
{
    [Fact]
    public void ASentenceNamesComparisonTargetUnitAndDeadline()
    {
        var goal = new MissionGoal { Comparison = ">=", Target = 80, DeadlineYear = 3 };
        Assert.Equal("A leszállított faanyag legyen legalább 80 m³ a 3. erdőév végéig.", MissionSentence.Text(goal, "Leszállított faanyag (m³)"));
        goal.DeadlineYear = 5; goal.Comparison = "<=";
        Assert.Equal("Az egyenleg legyen legfeljebb 80 eFt az 5. erdőév végéig.", MissionSentence.Text(goal, "Egyenleg (eFt)"));
    }

    [Fact]
    public void ASentenceWithoutDeadlineSaysSo() =>
        Assert.Equal("A fák száma legyen legalább 12, határidő nélkül.", MissionSentence.Text(new() { Target = 12 }, "Fák száma"));

    [Fact]
    public void AMetricWithoutAUnitLeavesNoGap()
    {
        Assert.Equal(("Gépek: telítettség", ""), MissionSentence.Split("Gépek: telítettség (0–1)"));   // a range, not a unit
        Assert.Equal("A world.sajat legyen legalább 1, határidő nélkül.", MissionSentence.Text(new() { Target = 1 }, "world.sajat"));
    }

    [Fact]
    public void ABlankMetricNameDoesNotBreakTheSentence()
    {
        Assert.Contains("stock.x", MissionSentence.Text(new() { Metric = "stock.x", Target = 1 }, ""));
        Assert.Contains("mérőszám", MissionSentence.Text(new() { Metric = "", Target = 1 }, ""));
    }

    [Fact]
    public void AStockMetricShowsItsUnitAndFallsBackToItsKey()
    {
        var document = new EditorDocument { World = new() };
        string id = document.Dynamics.CreateStock();
        var stock = document.Dynamics.Draft.Stocks.Single(s => s.Id == id);
        stock.Name = "Rönk"; stock.Unit = "m³";
        Assert.Equal("Rönk (m³)", document.Scene.MissionStocks.Single().Name);
        stock.Name = " "; stock.Unit = "1";
        Assert.Equal("stock." + id, document.Scene.MissionStocks.Single().Name);
    }

    [Fact]
    public void AnUnmeasurableGoalIsNotInProgress()
    {
        var goal = new MissionGoal { Title = "Cél", Metric = "stock.nincs", Target = 1 };
        Assert.Equal("nem mérhető", MissionSentence.State(new(goal, double.NaN, MissionState.Active, "nincs ilyen készlet")).Text);
        Assert.Equal("folyamatban", MissionSentence.State(new(goal, 0, MissionState.Active)).Text);
        Assert.Equal("kész", MissionSentence.State(new(goal, 2, MissionState.Reached)).Text);
        Assert.Equal("lejárt", MissionSentence.State(new(goal, 0, MissionState.Failed)).Text);
        Assert.Equal("nem mérhető", MissionSentence.State(new(new() { Title = "Cél", Metric = MissionGoal.Plant, Target = -1 }, 0, MissionState.Reached)).Text);
        goal.Metric = "rossz";   // the scene cannot be saved like this
        Assert.Equal("nem mérhető", MissionSentence.State(new(goal, 0, MissionState.Active)).Text);
    }
}
