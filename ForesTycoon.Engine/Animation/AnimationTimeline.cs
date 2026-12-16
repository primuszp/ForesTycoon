using System;

namespace ForesTycoon.Engine
{
    /// <summary>
    /// Allocation-free one-shot animation time state. Simulation advances it at fixed steps and
    /// rendering samples between the previous and current state for smooth motion.
    /// </summary>
    public readonly struct AnimationTimeline
    {
        public AnimationTimeline(double durationSeconds) : this(durationSeconds, 0.0, 0.0) { }

        private AnimationTimeline(double durationSeconds, double previousElapsedSeconds, double elapsedSeconds)
        {
            if (!double.IsFinite(durationSeconds) || durationSeconds <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));
            DurationSeconds = durationSeconds;
            PreviousElapsedSeconds = previousElapsedSeconds;
            ElapsedSeconds = elapsedSeconds;
        }

        internal static AnimationTimeline Restore(double duration, double previous, double elapsed)
        {
            CheckpointGuard.Require(double.IsFinite(previous) && previous >= 0 && double.IsFinite(elapsed) &&
                elapsed >= previous && elapsed <= duration, "animation clock");
            return new AnimationTimeline(duration, previous, elapsed);
        }

        public double DurationSeconds { get; }
        public double PreviousElapsedSeconds { get; }
        public double ElapsedSeconds { get; }
        public bool IsComplete => ElapsedSeconds >= DurationSeconds;

        public AnimationTimeline Advance(double deltaSeconds)
        {
            EnsureInitialized();
            if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0.0)
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            return new AnimationTimeline(DurationSeconds, ElapsedSeconds, Math.Min(DurationSeconds, ElapsedSeconds + deltaSeconds));
        }

        public double SampleTime(float interpolationAlpha)
        {
            EnsureInitialized();
            if (!float.IsFinite(interpolationAlpha)) throw new ArgumentOutOfRangeException(nameof(interpolationAlpha));
            double alpha = Math.Clamp(interpolationAlpha, 0f, 1f);
            return Math.Min(PreviousElapsedSeconds + (ElapsedSeconds - PreviousElapsedSeconds) * alpha, DurationSeconds);
        }

        public float SampleProgress(float interpolationAlpha) =>
            (float)(SampleTime(interpolationAlpha) / DurationSeconds);

        private void EnsureInitialized()
        {
            if (DurationSeconds <= 0.0)
                throw new InvalidOperationException("The animation timeline was not initialized.");
        }
    }
}
