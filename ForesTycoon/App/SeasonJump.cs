using System.Linq;

namespace ForesTycoon;

/// <summary>Runs the calendar at full speed to the next month in which work opens that is closed now, then gives it back.</summary>
internal sealed class SeasonJump
{
    private long until = -1;   // months since the first year
    private bool running;
    internal bool Active => until >= 0;

    private static long MonthOf(double forestYear) { var date = new ForestWorkCalendar(forestYear); return date.Day / 30; }

    /// <summary>The next month that opens something, and what opens; null while everything is open.</summary>
    internal static (int Month, string Work)? Next((WorkSeason Plant, WorkSeason Care, WorkSeason Thin, WorkSeason Fell) seasons, int month)
    {
        var closed = new[] { (seasons.Plant, "ültetés"), (seasons.Care, "ápolás"), (seasons.Thin, "gyérítés"), (seasons.Fell, "döntés") }
            .Where(s => !s.Item1.Open && s.Item1.NextMonth > 0).ToArray();
        if (closed.Length == 0) return null;
        int Away(int m) => (m - month + 12) % 12;
        int nearest = closed.Min(s => Away(s.Item1.NextMonth));
        var opens = closed.Where(s => Away(s.Item1.NextMonth) == nearest).ToArray();
        return (opens[0].Item1.NextMonth, string.Join(", ", opens.Select(s => s.Item2)));
    }

    internal void Start(SimulationWorld world)
    {
        int now = new ForestWorkCalendar(world.Forest.ForestYear).Month;
        if (Next(ForestYearSurvey.Seasons(world), now) is not { } next) return;
        until = MonthOf(world.Forest.ForestYear) + (next.Month - now + 12) % 12;
        running = false;
        world.QueueCalendarSpeed(ForestCalendar.MaximumSpeed);
    }

    /// <summary>Called every frame. Another speed chosen by the player ends the jump there.</summary>
    internal void Update(SimulationWorld world)
    {
        if (!Active) return;
        if (MonthOf(world.Forest.ForestYear) >= until) { Stop(world); return; }
        if (world.Calendar.Speed == ForestCalendar.MaximumSpeed) running = true;
        else if (running) Cancel();
    }

    /// <summary>Ends the jump here, at normal speed.</summary>
    internal void Stop(SimulationWorld world) { Cancel(); world.QueueCalendarSpeed(1); }

    internal void Cancel() { until = -1; running = false; }
}
