using System;
using System.Collections.Generic;

namespace ForesTycoon;

partial class SimulationWorld
{
    internal bool ProfileUpdates { get; set; }
    internal Dictionary<string, double> EcologyWorkProfile { get => ecosystem.WorkProfile; set => ecosystem.WorkProfile = value; }
    internal WorldUpdateProfile LastUpdateProfile { get; private set; }
    /// <summary>With <see cref="ProfileUpdates"/>: what the rule step of the last update cost (null when none ran).</summary>
    internal double? LastRuleStepMilliseconds { get; private set; }

    // Synchronous simulation adapter for headless replay/tests. Interactive hosts use ContinueUpdate.
    public void Update(double fixedDeltaSeconds)
    {
        SimulationWork.RequireSynchronousContext(); EnsureAvailable();
        if (generationWork != null || commands.WorkPending || RuleExportPending)
            throw new InvalidOperationException("Finish foreground work before using synchronous Update; interactive hosts must use ContinueUpdate.");
        using var context = ForestSpeciesBook.EnterContext(worldSpecies);
        while (!ContinueUpdate(fixedDeltaSeconds, 256)) { }
    }

    private IEnumerator<int> updateWork;
    private EnvironmentSample tickStartEnvironment;
    private bool tickStartDeer;
    internal EnvironmentSample PresentationEnvironment => UpdatePending ? tickStartEnvironment : EnvironmentSample.From(Environment);
    internal bool PresentationDeer => UpdatePending ? tickStartDeer : wildlife.Animals.Exists(a => a is WildlifeSystem.Deer && !a.Removed);
    private double updateDelta;
    private readonly TickProfiler tickProfiler = new(TimeProvider.System);
    private bool pendingForestRateRefresh;
    internal string ActiveWorkProcess => tickProfiler.PhaseName;
    internal bool UpdatePending => updateWork != null;
    private readonly Queue<Action> tickBoundaryActions = new();
    internal int LastUpdateWorkUnits { get; private set; }

    /// <summary>Runs at most budget deterministic work units. The logical tick commits only on completion.</summary>
    internal bool ContinueUpdate(double fixedDeltaSeconds, int budget = 64)
    {
        using var context = ForestSpeciesBook.EnterContext(worldSpecies);
        return ContinueUpdateCore(fixedDeltaSeconds, budget);
    }

    private bool ContinueUpdateCore(double fixedDeltaSeconds, int budget)
    {
        EnsureAvailable(); VerifyPresentationAccess();
        if (!double.IsFinite(fixedDeltaSeconds) || fixedDeltaSeconds < 0 || budget <= 0)
            throw new ArgumentOutOfRangeException(nameof(fixedDeltaSeconds));
        if (updateWork != null && fixedDeltaSeconds != updateDelta)
            throw new InvalidOperationException("A pending tick must retain its time step.");
        if (generationWork != null || commands.WorkPending || RuleExportPending) return false;
        updateDelta = fixedDeltaSeconds;
        if (updateWork == null) {
            forest.BeginHarvestPresentation();
            tickStartEnvironment = PresentationEnvironment;
            tickStartDeer = PresentationDeer;
            tickProfiler.BeginTick(ProfileUpdates);
            updateWork = UpdateWork(fixedDeltaSeconds).GetEnumerator();
        }
        LastUpdateWorkUnits = 0;
        tickProfiler.Resume();
        try {
            while (LastUpdateWorkUnits < budget) {
                bool more = SimulationWork.MoveNext(updateWork, budget - LastUpdateWorkUnits);
                if (!more) {
                    updateWork.Dispose(); updateWork = null;
                    tickProfiler.Suspend();
                    if (tickProfiler.Enabled) {
                        LastUpdateProfile = tickProfiler.Snapshot();
                        LastRuleStepMilliseconds = LastUpdateProfile.RulesMs > 0 ? LastUpdateProfile.RulesMs : null;
                    }
                    PublishBoundaryActions();
                    return true;
                }
                LastUpdateWorkUnits += Math.Max(1, updateWork.Current);
            }
            tickProfiler.Suspend();
            return false;
        }
        catch when (updateWork != null) { updateWork.Dispose(); updateWork = null; faulted = true; throw; }
    }

    /// <summary>Requests a snapshot/operation at a complete tick, without draining unfinished work.</summary>
    internal void AtTickBoundary(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (BoundaryPending) tickBoundaryActions.Enqueue(action); else action();
    }

    private IEnumerable<int> UpdateWork(double fixedDeltaSeconds)
    {
        double forestSeconds = fixedDeltaSeconds * EffectiveCalendarSpeed;
        LastRuleStepMilliseconds = null;
        if (pendingForestRateRefresh) {
            foreach (int unit in forest.RefreshEnvironmentRatesWork()) yield return unit;
            pendingForestRateRefresh = false;
        }
        foreach (int unit in dynamics.StepWork(fixedDeltaSeconds, forest.ForestYear * ecosystem.ForestYearSeconds)) yield return unit;
        tickProfiler.Enter(TickPhase.Ecology);
        int previousQuarter = (int)Math.Floor(forest.ForestYear * 4 + 1e-9);
        // Periodic water and weather rules feed the next ecological interval. Keep their
        // samples interleaved even when a single operational tick spans several forest seconds.
        double lastForestInterval = forestSeconds;
        if (forestSeconds > fixedDeltaSeconds) {
            double untilRules = RuleStepSeconds - roadWeatherSeconds;
            while (lastForestInterval > untilRules) {
                foreach (int unit in ecosystem.UpdateWork(untilRules)) yield return unit;
                foreach (int unit in WeatherRoadsWork(untilRules)) yield return unit;
                lastForestInterval -= untilRules;
                untilRules = RuleStepSeconds;
            }
        }
        foreach (int unit in ecosystem.UpdateWork(lastForestInterval)) yield return unit;
        tickProfiler.Enter(TickPhase.Logistics);
        Logistics.AdvanceFenceWear(forestSeconds / ecosystem.ForestYearSeconds);
        // Both fleets use the same sampled clock for this logical tick, including dynamic formula hooks.
        Logistics.FollowedTreeId = (ulong)Calendar.FollowedTree;
        vehicles.TimeScale = Tuning[Tune.VehicleTimeScale];
        vehicles.Spec = Tuning.SampleTruck();
        foreach (int unit in Logistics.UpdateWork(fixedDeltaSeconds * vehicles.TimeScale)) yield return unit;
        tickProfiler.Enter(TickPhase.Rules);
        // Machinery moves in logistics. Its passages affect the road before the timed rules read it.
        foreach (int unit in TrafficWork()) yield return unit;
        foreach (int unit in Environment.RefreshVegetationWork()) yield return unit;
        foreach (int unit in WeatherRoadsWork(lastForestInterval)) yield return unit;
        tickProfiler.Enter(TickPhase.Wildlife);
        double wildlifeTimeScale = behaviorPolicy.Gameplay.Evaluate("wildlife.timeScale", forest.ForestYear, wildlife.Animals.Count);
        foreach (int unit in wildlife.UpdateWork(fixedDeltaSeconds * wildlifeTimeScale, map, forest, Environment)) yield return unit;
        tickProfiler.Enter(TickPhase.Systems);
        foreach (int unit in systems.UpdateWork(fixedDeltaSeconds)) yield return unit;
        // VehicleSystem moves trucks here. Drain their passages before publishing the completed tick.
        foreach (int unit in TrafficWork()) yield return unit;
        tickProfiler.Enter(TickPhase.Maintenance);
        if ((int)Math.Floor(forest.ForestYear * 4 + 1e-9) > previousQuarter)
            foreach (int number in Logistics.MaintainedFences) {
                if (Logistics.FenceDamage(number) > 0) RepairFence(Logistics.Compartments[number - 1]);
                yield return 1;
            }
        tickProfiler.Enter(TickPhase.Presentation);
        foreach (int unit in PublishPresentationWork()) yield return unit;
        forest.EndHarvestPresentation();
        worldTick++;
    }
}
