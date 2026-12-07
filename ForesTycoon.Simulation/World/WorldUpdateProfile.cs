using System;

namespace ForesTycoon;

internal enum TickPhase { Dynamics, Ecology, Logistics, Rules, Wildlife, Systems, Maintenance, Presentation }

internal readonly record struct WorldUpdateProfile(double DynamicsMs, double EcologyMs, double FleetMs,
    double RulesMs, double WildlifeMs, double SystemsMs, double MaintenanceMs, double PresentationMs)
{
    public double EnvironmentForestMs => DynamicsMs + EcologyMs;
    public double LogisticsMs => FleetMs + RulesMs;
    public double OtherSystemsMs => SystemsMs + MaintenanceMs + PresentationMs;
}

/// <summary>Accumulates active execution time at phase transitions; suspended slices own no time.</summary>
internal sealed class TickProfiler
{
    private static readonly string[] Names = Array.ConvertAll(Enum.GetNames<TickPhase>(), n => n.ToLowerInvariant());
    private readonly long[] elapsed = new long[Names.Length];
    private readonly TimeProvider clock;
    private long since;
    private TickPhase phase;
    internal string PhaseName => Names[(int)phase];
    internal bool Enabled { get; private set; }

    internal TickProfiler(TimeProvider clock) => this.clock = clock;

    internal void BeginTick(bool enabled)
    {
        Enabled = enabled;
        phase = TickPhase.Dynamics;
        if (enabled) Array.Clear(elapsed);
    }

    internal void Resume() { if (Enabled) since = clock.GetTimestamp(); }

    internal void Enter(TickPhase next)
    {
        if (Enabled) Accumulate();
        phase = next;
    }

    internal void Suspend() { if (Enabled) Accumulate(); }

    private void Accumulate()
    {
        long now = clock.GetTimestamp();
        elapsed[(int)phase] += now - since;
        since = now;
    }

    internal WorldUpdateProfile Snapshot() => new(Ms(TickPhase.Dynamics), Ms(TickPhase.Ecology), Ms(TickPhase.Logistics),
        Ms(TickPhase.Rules), Ms(TickPhase.Wildlife), Ms(TickPhase.Systems), Ms(TickPhase.Maintenance), Ms(TickPhase.Presentation));

    private double Ms(TickPhase value) => clock.GetElapsedTime(0, elapsed[(int)value]).TotalMilliseconds;
}
