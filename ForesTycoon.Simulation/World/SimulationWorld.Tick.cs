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
        if (generationWork != null || CommandPending || RuleExportPending)
            throw new InvalidOperationException("Finish foreground work before using synchronous Update; interactive hosts must use ContinueUpdate.");
        using var context = ForestSpeciesBook.EnterContext(worldSpecies);
        while (!ContinueUpdate(fixedDeltaSeconds, 256)) { }
        // Headless hosts: orders the foresters finished in this tick run now, as the game runs them between ticks.
        while (SupervisedReady && !ForestDayPending && !RulesBlockCommands && commands.Count == 0) ContinueCommands(256);
        if (ContinueRivals()) ExecutePendingCommands();
    }

    private IEnumerator<int> updateWork;
    private EnvironmentSample tickStartEnvironment;
    private bool tickStartDeer;
    internal EnvironmentSample PresentationEnvironment => UpdatePending ? tickStartEnvironment : EnvironmentSample.From(Environment);
    internal bool PresentationDeer => UpdatePending ? tickStartDeer : wildlife.Animals.Exists(a => a is WildlifeSystem.Deer && !a.Removed);
    private double updateDelta;
    private readonly TickProfiler tickProfiler = new(TimeProvider.System);
    private ref bool pendingForestRateRefresh => ref state.PendingForestRateRefresh;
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
        if (generationWork != null || CommandPending || RuleExportPending) return false;
        updateDelta = fixedDeltaSeconds;
        if (updateWork == null) {
            forest.BeginHarvestPresentation();
            tickStartEnvironment = PresentationEnvironment;
            tickStartDeer = PresentationDeer;
            tickProfiler.BeginTick(ProfileUpdates);
            updateWork = UpdateWork(fixedDeltaSeconds).GetEnumerator();
            updateEstate = 0;
        }
        LastUpdateWorkUnits = 0;
        tickProfiler.Resume();
        int outside = Logistics.Acting.Number;
        Logistics.Act(updateEstate);
        try {
            while (LastUpdateWorkUnits < budget) {
                SimulationWork.TakeWait();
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
                // Polls of background jobs are not work: counting them would make the slice depend on machine speed.
                if (!SimulationWork.TakeWait()) LastUpdateWorkUnits += Math.Max(1, updateWork.Current);
            }
            tickProfiler.Suspend();
            return false;
        }
        catch when (updateWork != null) { updateWork.Dispose(); updateWork = null; faulted = true; throw; }
        finally { updateEstate = Logistics.Acting.Number; Logistics.Act(outside); }
    }

    /// <summary>Requests a snapshot/operation at a complete tick, without draining unfinished work.</summary>
    internal void AtTickBoundary(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (BoundaryPending) tickBoundaryActions.Enqueue(action); else action();
    }

    private IEnumerable<int> UpdateWork(double fixedDeltaSeconds)
    {
        LastRuleStepMilliseconds = null;
        if (pendingForestRateRefresh) {
            foreach (int unit in forest.RefreshEnvironmentRatesWork()) yield return unit;
            pendingForestRateRefresh = false;
        }
        foreach (int unit in dynamics.StepWork(fixedDeltaSeconds, forest.ForestYear * ecosystem.ForestYearSeconds)) yield return unit;
        tickProfiler.Enter(TickPhase.Ecology);
        foreach (int unit in ForestStreamWork(fixedDeltaSeconds)) yield return unit;
        // A capped forest day may straddle ticks. Attribute receipts to the month the player sees.
        StartEstateYearIfDue();
        tickProfiler.Enter(TickPhase.Logistics);
        // Both fleets use the same sampled clock for this logical tick, including dynamic formula hooks.
        Logistics.FollowedTreeId = (ulong)Calendar.FollowedTree;
        vehicles.TimeScale = Tuning[Tune.VehicleTimeScale];
        vehicles.Spec = Tuning.SampleTruck();
        foreach (int unit in Logistics.UpdateWork(fixedDeltaSeconds * vehicles.TimeScale)) yield return unit;
        tickProfiler.Enter(TickPhase.Rules);
        // Machinery moves in logistics. Its passages affect the road before the timed rules read it.
        foreach (int unit in TrafficWork()) yield return unit;
        foreach (int unit in Environment.RefreshVegetationWork()) yield return unit;
        tickProfiler.Enter(TickPhase.Wildlife);
        double wildlifeTimeScale = behaviorPolicy.Gameplay.Evaluate("wildlife.timeScale", forest.ForestYear, wildlife.Animals.Count);
        foreach (int unit in wildlife.UpdateWork(fixedDeltaSeconds * wildlifeTimeScale, map, forest, Environment)) yield return unit;
        tickProfiler.Enter(TickPhase.Systems);
        foreach (int unit in systems.UpdateWork(fixedDeltaSeconds)) yield return unit;
        Logistics.Act(0);
        // VehicleSystem moves trucks here. Drain their passages before publishing the completed tick.
        foreach (int unit in TrafficWork()) yield return unit;
        tickProfiler.Enter(TickPhase.Presentation);
        foreach (int unit in PublishPresentationWork()) yield return unit;
        forest.EndHarvestPresentation();
        Logistics.Traffic.Sample(Logistics, map.NavigationVersion);
        worldTick++;
    }

    // Two clocks, as in Transport Tycoon: motion runs every operational tick, the forest calendar runs whole days in
    // its own stream. In the game each tick lends the stream a capped number of work units; when it falls behind, the
    // debt is capped and the calendar simply slows. Other hosts run it uncapped.
    // shortcut: in the game a day in flight is visible to machines between ticks, and where the cap cuts a day can shift
    // with hash-set iteration order, so a lagging game is not bit-reproducible (saves are full snapshots, uncapped runs
    // are exact); upgrade to double-buffered forest state if a rule ever needs a whole-day snapshot.
    private IEnumerator<int> forestWork;
    private ref double forestDebtSeconds => ref state.ForestDebtSeconds;
    private Func<bool> structureHeld;
    internal int DaysRun { get; private set; }
    internal long ForestUnitsRun { get; private set; }
    /// <summary>Presentation only: the calendar speed the host measured (<see cref="ForestTempoMeter"/>).</summary>
    internal double MeasuredCalendarSpeed { get; set; } = 1;
    internal bool ForestDayPending => forestWork != null;
    /// <summary>Set by the game window only: caps the forest stream per tick. Every other host runs it uncapped, so
    /// slicing, saving and replay stay exact.</summary>
    internal bool ForestStreamCapped { get; set; }
    internal double ForestDebtSeconds => forestDebtSeconds;
    /// <summary>Test hook: overrides <see cref="ForestUnitsPerTick"/>.</summary>
    internal int? ForestAllotmentOverride { get; set; }

    /// <summary>
    /// Work units the forest stream may use per operational tick, whatever the speed. A day costs 16k units on a
    /// small world and 127k on the opening scene, so 1x always keeps up and faster speeds go as far as this cap lets them.
    /// A rule pass the stream has started still finishes in the same tick, above the cap.
    /// Measured on the opening scene (RTX 5060 machine): 20k reached 21x, 40k 35x, 60k 44x at 48x requested; with 40k the
    /// game held 7.7 ticks/s at a 14.7 ms p99 frame, leaving room for slower machines.
    /// </summary>
    internal const int ForestUnitsPerTick = 40000;

    private IEnumerable<int> ForestStreamWork(double fixedDeltaSeconds)
    {
        // Passages recorded since the last tick wear the road before the day's timed rules read it.
        foreach (int unit in TrafficWork()) yield return unit;
        // A save made inside a rule step (older saves) restores it pending with no day in flight: finish it first.
        if (forestWork == null && ruleEngine.StepPending) foreach (int unit in WeatherRoadsWork(0)) yield return unit;
        // Rebound every tick: a restored or regenerated ecosystem replaces the forest object.
        forest.StructureHeld = structureHeld ??= () => forestWork != null;
        double owed = fixedDeltaSeconds * EffectiveCalendarSpeed;
        // The cap follows the current speed: after slowing down from a lagging 48x, at most one day is left to catch up.
        forestDebtSeconds = Math.Min(forestDebtSeconds + owed, DaySeconds + 2 * owed);
        int budget = ForestAllotmentOverride ?? (ForestStreamCapped ? ForestUnitsPerTick : int.MaxValue);
        // The rule engine is shared with this tick's machine and wildlife rules: a started rule pass finishes here.
        while (budget > 0 || ruleEngine.Busy) {
            if (forestWork == null) {
                if (forestDebtSeconds < DaySeconds - 1e-9) yield break;
                forestDebtSeconds = Math.Max(0, forestDebtSeconds - DaySeconds);
                forestWork = DayWork().GetEnumerator();
            }
            // Capped: a fixed batch keeps unit counts independent of the frame's slice. Uncapped: honour the host's slice.
            SimulationWork.TakeWait();
            if (!(ForestStreamCapped ? SimulationWork.MoveNextFixed(forestWork, 32) : forestWork.MoveNext())) { forestWork.Dispose(); forestWork = null; DaysRun++; continue; }
            int units = Math.Max(1, forestWork.Current);
            // Polls of background jobs depend on machine speed: they must not spend the day's deterministic budget.
            if (SimulationWork.TakeWait()) { yield return SimulationWork.Wait(); continue; }   // pass the wait on, still marked
            budget -= units; ForestUnitsRun += units;
            yield return units;
        }
    }

    private IEnumerable<int> DayWork()
    {
        double day = DaySeconds;
        int previousQuarter = (int)Math.Floor(forest.ForestYear * 4 + 1e-9);
        foreach (int unit in ecosystem.UpdateWork(day)) yield return unit;
        StartEstateYearIfDue();
        // Water and weather first, then the day's rule step reads them.
        foreach (int unit in WeatherRoadsWork(day)) yield return unit;
        Logistics.AdvanceFenceWear(day / ecosystem.ForestYearSeconds);
        foreach (int unit in AnnualSurveysWork()) yield return unit;
        if ((int)Math.Floor(forest.ForestYear * 4 + 1e-9) > previousQuarter)
            foreach (int number in Logistics.MaintainedFences) {
                if (Logistics.FenceDamage(number) > 0) RepairFence(Logistics.Compartments[number - 1]);
                yield return 1;
            }
    }

    /// <summary>Saves hold whole days: finish the day in flight. A save therefore moves that day's end a little earlier.</summary>
    /// <summary>Lets orders given while paused run: no tick comes to finish the day they wait for.</summary>
    internal void CompleteForestDayForCommands()
    {
        if (commands.Count > 0 && !BoundaryPending) CompleteForestDay();
    }

    private void CompleteForestDay()
    {
        if (forestWork == null) return;
        using var context = ForestSpeciesBook.EnterContext(worldSpecies);
        while (SimulationWork.MoveNextFixed(forestWork, 32)) { }
        forestWork.Dispose(); forestWork = null; DaysRun++;
    }
}
