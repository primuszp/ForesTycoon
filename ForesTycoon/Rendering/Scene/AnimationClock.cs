namespace ForesTycoon
{
    /// <summary>Real-time animation clock: stops with the pause, ignores the forest calendar speed.</summary>
    internal static class AnimationClock
    {
        internal static double Seconds(in ForesTycoon.Rendering.RenderContext context) => context.SimulationTimeSeconds / ForestCalendar.OperationalPace;
    }
}
