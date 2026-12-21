using System.Diagnostics;
using ForesTycoon.Editor;

namespace ForesTycoon.Tests;

[SpeciesBook]
public sealed class TrialServiceTests
{
    private static RuleProject Project(int size = 16)
    {
        var project = GameWorld.DefaultRuleProject(); project.World = GameWorld.DefaultScenario(42, size); return project;
    }

    [Fact]
    public void IdenticalProjectsHaveNoDifference()
    {
        var project = Project();
        var result = TrialService.Run(project, project, 10, 2);
        Assert.Equal(new[] { "Átlagos járhatóság", "Nehezen járható burkolatlan csempe", "Elöntött csempe" }, result.Metrics.Select(m => m.Name));
        Assert.All(result.Metrics, m => Assert.Equal(0, m.Difference));
        Assert.Equal(result.Baseline.Water, result.Edited.Water); Assert.Equal(result.Baseline.Traffic, result.Edited.Traffic);
        Assert.True(result.Fits(result.Columns, result.Rows));
    }

    [Fact]
    public void AMissingValueIsADashAndTheDirectionDecidesWhatIsBetter()
    {
        var none = new TrialMetric("Átlagos járhatóság", 2, "", true, double.NaN, .5);
        Assert.Equal("–", none.Show(none.Baseline)); Assert.Equal("–", none.ShowDifference()); Assert.Equal(0, none.Verdict);
        Assert.Equal(1, new TrialMetric("x", 2, "", true, .4, .5).Verdict);
        Assert.Equal(-1, new TrialMetric("x", 0, "", false, 4, 5).Verdict);
        Assert.Equal("+1", new TrialMetric("x", 0, "", false, 4, 5).ShowDifference());
        var hidden = new TrialMetric("x", 2, "", true, .5, .5001);   // reads 0.00, so it is no verdict either
        Assert.Equal("0", hidden.ShowDifference()); Assert.Equal(0, hidden.Verdict);
        TrialMetric Percent(double a, double b) => new("x", 0, "%", false, a, b);   // the row adds up as shown
        Assert.Equal("+1%-pont", Percent(12.4, 12.6).ShowDifference()); Assert.Equal(-1, Percent(12.4, 12.6).Verdict);
        Assert.Equal("0", Percent(12.6, 13.4).ShowDifference()); Assert.Equal(0, Percent(12.6, 13.4).Verdict);
    }

    [Fact]
    public void LessWaterAndBetterTrafficAreGainsAndSmallOnesAreNone()
    {
        TrialSide Side(double traffic, double water, bool unpaved = true) => new([traffic], [water], [unpaved], [false]);
        double Gain(TrialSide a, TrialSide b, bool water) => TrialEditorView.Gain(new(a, b, [], "", 0, 0, 1, 1, ""), 0, water);
        Assert.True(Gain(Side(.4, 60), Side(.6, 20), false) > 0); Assert.True(Gain(Side(.4, 60), Side(.6, 20), true) > 0);
        Assert.True(Gain(Side(.6, 20), Side(.4, 60), false) < 0); Assert.True(Gain(Side(.6, 20), Side(.4, 60), true) < 0);
        Assert.Equal(0, Gain(Side(.5, 20), Side(.505, 20.5), false)); Assert.Equal(0, Gain(Side(.5, 20), Side(.505, 20.5), true));
        // A road or a lake on one side only is a change, just not a better or worse one.
        Assert.True(double.IsNaN(Gain(Side(.1, 0), Side(.9, 0, unpaved: false), false)));
        Assert.True(double.IsNaN(Gain(Side(.1, 0), Side(.1, 0) with { Lake = [true] }, true)));
        Assert.Equal(0, Gain(Side(.1, 0, unpaved: false), Side(.9, 0, unpaved: false), false));
    }

    [Fact]
    public void TheSavedProjectIsReadFromItsFileAndABrokenOneIsAnError()
    {
        string path = Path.GetTempFileName();
        try {
            File.WriteAllText(path, Project().ToJson());
            Assert.Equal(16, TrialEditorView.SavedProject(path).World.Size);
            File.WriteAllText(path, "{ nem json");
            Assert.True(EditorErrors.Expected(Record.Exception(() => TrialEditorView.SavedProject(path))!));
            var rulesOnly = GameWorld.DefaultRuleProject(); rulesOnly.World = null;
            File.WriteAllText(path, rulesOnly.ToJson());
            Assert.Throws<InvalidDataException>(() => TrialEditorView.SavedProject(path));
        } finally { File.Delete(path); }
        Assert.Throws<FileNotFoundException>(() => TrialEditorView.SavedProject(path));
    }

    [Fact]
    public void ABaselineOfAnotherSizeIsRefused()
    {
        using var trials = new TrialService();
        var error = Assert.Throws<InvalidOperationException>(() => trials.Start(Project(32), Project(), 0, 0, "r"));
        Assert.Contains("mérete más", error.Message); Assert.False(trials.IsBusy);
    }

    [Fact]
    public async Task AnEditDuringTheRunKeepsTheResultAndMarksItStale()
    {
        using var trials = new TrialService();
        trials.Start(Project(), Project(), 0, 0, "before");
        var timeout = Stopwatch.StartNew();
        while (trials.IsBusy && timeout.Elapsed < TimeSpan.FromSeconds(30)) { trials.Poll(); await Task.Delay(10); }
        Assert.False(trials.IsStopping); Assert.NotNull(trials.Result); Assert.True(trials.IsStale("after")); Assert.False(trials.IsStale("before"));
    }
}
