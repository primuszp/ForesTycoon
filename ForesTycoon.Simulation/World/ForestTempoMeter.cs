namespace ForesTycoon;

/// <summary>The calendar speed actually reached: completed forest days over real time, in 1x multiples.</summary>
internal sealed class ForestTempoMeter
{
    internal const double WindowSeconds = 2;
    private double windowStart = double.NaN;
    private int daysAtStart;
    internal double Speed { get; private set; } = 1;

    /// <param name="realSeconds">Unpaused real time.</param>
    internal void Sample(double realSeconds, int daysRun, double daySeconds, int requested)
    {
        if (double.IsNaN(windowStart) || daysRun < daysAtStart) { windowStart = realSeconds; daysAtStart = daysRun; Speed = requested; return; }
        double elapsed = realSeconds - windowStart;
        if (elapsed < WindowSeconds) return;
        // One day lasts daySeconds / OperationalPace real seconds at 1x.
        Speed = (daysRun - daysAtStart) * daySeconds / ForestCalendar.OperationalPace / elapsed;
        windowStart = realSeconds; daysAtStart = daysRun;
    }

    /// <summary>Behind the request by more than a tenth: worth telling the player.</summary>
    internal static bool Lagging(double speed, int requested) => speed < requested * .9;
}
