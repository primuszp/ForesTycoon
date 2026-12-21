#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

/// <summary>One world at the end of a trial, tile by tile.</summary>
internal sealed record TrialSide(double[] Traffic, double[] Water, bool[] Unpaved, bool[] Lake)
{
    internal bool Holds(long tiles) => Traffic.Length == tiles && Water.Length == tiles && Unpaved.Length == tiles && Lake.Length == tiles;
}

/// <summary>One number of the comparison; NaN when the map has nothing to measure.</summary>
internal sealed record TrialMetric(string Name, int Decimals, string Unit, bool HigherIsBetter, double Baseline, double Edited)
{
    private double Shown(double value) => Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
    /// <summary>Between the values as the table shows them, so the row always adds up.</summary>
    internal double Difference => Math.Round(Shown(Edited) - Shown(Baseline), Decimals);
    /// <summary>1 better, -1 worse, 0 no difference the table would show.</summary>
    internal int Verdict => double.IsNaN(Difference) || Difference == 0 ? 0 : Difference > 0 == HigherIsBetter ? 1 : -1;
    internal string Show(double value) => double.IsNaN(value) ? "–" : Shown(value).ToString("F" + Decimals) + Unit;
    internal string ShowDifference() => double.IsNaN(Difference) ? "–" : Difference == 0 ? "0"
        : (Difference > 0 ? "+" : "") + Difference.ToString("F" + Decimals) + (Unit == "%" ? "%-pont" : Unit);
}

internal sealed record WorldTrialResult(TrialSide Baseline, TrialSide Edited, IReadOnlyList<TrialMetric> Metrics, string BaselineName,
    int Intensity, int Seconds, int Columns, int Rows, string SourceRevision)
{
    internal bool Fits(int columns, int rows) => Columns == columns && Rows == rows
        && Baseline.Holds((long)columns * rows) && Edited.Holds((long)columns * rows);
}

/// <summary>Owns the rain comparison lifecycle; an edit marks the result stale, another project drops it.</summary>
internal sealed class TrialService : IDisposable
{
    private Task<WorldTrialResult>? task;
    private CancellationTokenSource? cancellation;
    private long generation, runningGeneration;
    internal bool IsBusy => task != null;
    internal WorldTrialResult? Result { get; private set; }
    internal string? Error { get; private set; }

    internal void Start(RuleProject baseline, RuleProject edited, int intensity, int seconds, string revision, string baselineName = "")
    {
        ValidateDuration(intensity, seconds);
        if (IsBusy) throw new InvalidOperationException("A próba már folyamatban van.");
        if (baseline.World?.Size != edited.World?.Size) throw new InvalidOperationException(OtherSize);
        var before = baseline.Clone(); var after = edited.Clone();
        cancellation = new(); var token = cancellation.Token;
        runningGeneration = generation; Result = null; Error = null;
        task = Task.Run(() => Run(before, after, intensity, seconds, revision, baselineName, token), token);
    }

    internal void Poll()
    {
        if (task?.IsCompleted != true) return;
        try {
            var result = task.GetAwaiter().GetResult();
            if (runningGeneration == generation) Result = result;
        } catch (OperationCanceledException) { }
        catch (Exception error) { if (runningGeneration == generation) Error = error.GetBaseException().Message; }
        finally { task = null; cancellation?.Dispose(); cancellation = null; }
    }

    internal void Show(WorldTrialResult result) { Invalidate(); Result = result; }
    /// <summary>The document has changed since the shown trial was started.</summary>
    internal bool IsStale(string revision) => Result != null && Result.SourceRevision != revision;
    internal void Invalidate() { generation++; Result = null; Error = null; cancellation?.Cancel(); }
    /// <summary>The run of a project that is no longer open is still winding down.</summary>
    internal bool IsStopping => IsBusy && runningGeneration != generation;
    public void Dispose()
    {
        Invalidate();
        try { task?.GetAwaiter().GetResult(); } catch (OperationCanceledException) { } catch (Exception) { /* Observed by the owner at shutdown. */ }
        task = null; cancellation?.Dispose(); cancellation = null;
    }

    private static void ValidateDuration(int intensity, int seconds)
    {
        if (intensity < 0 || intensity > 40) throw new ArgumentOutOfRangeException(nameof(intensity));
        if (seconds < 0 || seconds > 600) throw new ArgumentOutOfRangeException(nameof(seconds));
    }

    private const string OtherSize = "Az összehasonlítási alap pályájának mérete más, ezért nem hasonlítható össze.";

    /// <summary>Same rain on two projects; the state of every tile at the end.</summary>
    internal static WorldTrialResult Run(RuleProject baseline, RuleProject edited, int intensity, int seconds, string revision = "",
        string baselineName = "", CancellationToken cancellation = default)
    {
        ValidateDuration(intensity, seconds);
        (TrialSide Side, int Columns, int Rows) Run(RuleProject project) => ForestSpeciesBook.WithContext<(TrialSide, int, int)>(null, () => {
            cancellation.ThrowIfCancellationRequested();
            using var world = SimulationLoader.CreateProject(EditorDocument.ForSandbox(project));
            // A zero-rain control must suppress natural weather as well. The weather command's
            // minimum event duration is 20 s; shorter trials sample only the requested prefix.
            world.QueueWeather(intensity == 0 ? ForesTycoon.Ecology.WeatherPreset.Sunny : ForesTycoon.Ecology.WeatherPreset.Rain,
                intensity, Math.Max(20, seconds));
            world.ExecutePendingCommands();
            for (int i = 0; i < seconds * 30; i++) { cancellation.ThrowIfCancellationRequested(); world.Update(1.0 / 30); }
            var (columns, rows) = world.TileGrid; int n = columns * rows;
            var side = new TrialSide(new double[n], new double[n], new bool[n], new bool[n]);
            for (int t = 0; t < n; t++) {
                side.Traffic[t] = world.Trafficability(t); side.Water[t] = world.TileSurfaceWater(t);
                side.Unpaved[t] = world.IsUnpaved(t); side.Lake[t] = world.IsWaterTile(t);
            }
            return (side, columns, rows);
        });
        var a = Run(baseline); var b = Run(edited);
        if (a.Columns != b.Columns || a.Rows != b.Rows) throw new InvalidOperationException(OtherSize);
        static double[] Open(TrialSide side) => side.Traffic.Where((_, t) => side.Unpaved[t]).ToArray();
        TrialMetric Metric(string name, int decimals, string unit, bool higherIsBetter, Func<TrialSide, double> measure) =>
            new(name, decimals, unit, higherIsBetter, measure(a.Side), measure(b.Side));
        var metrics = new[] {
            Metric("Átlagos járhatóság", 2, "", true, s => Open(s).DefaultIfEmpty(double.NaN).Average()),
            Metric("Nehezen járható burkolatlan csempe", 0, "%", false, s => Open(s) is { Length: > 0 } open ? 100.0 * open.Count(v => v < .5) / open.Length : double.NaN),
            Metric("Elöntött csempe", 0, "", false, s => s.Water.Count(w => w > 50)) };
        return new(a.Side, b.Side, metrics, baselineName, intensity, seconds, b.Columns, b.Rows, revision);
    }
}
