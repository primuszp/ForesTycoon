namespace ForesTycoon
{
    /// <summary>How many forest years a toppling tree takes, so it falls in about 1.2 real seconds at any calendar speed.</summary>
    internal static class ForestFall
    {
        internal const double RealSeconds = 1.2;
        // shortcut: a speed change mid-fall makes the fall jump once; store real fall start times if that shows.
        internal static float Years(int calendarSpeed, double forestYearSeconds) =>
            (float)(RealSeconds * ForestCalendar.OperationalPace * calendarSpeed / forestYearSeconds);
    }
}
