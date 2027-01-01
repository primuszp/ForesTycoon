using System;
using System.Collections.Generic;
using ForesTycoon.Rules;

namespace ForesTycoon;

partial class SimulationWorld
{
    private WorldState state = new();

    /// <summary>
    /// Everything a load or a new map replaces. A new field of the estate belongs here and nowhere else:
    /// <see cref="Adopt"/> swaps the whole object, so nothing can be forgotten.
    /// </summary>
    private sealed class WorldState
    {
        internal TerrainMap Map;
        internal WildlifeSystem Wildlife = new();
        internal ForestTransport Transport;
        internal WorldCommandQueue Commands = new();
        internal WorldSystemCollection Systems = new();
        internal List<WorldCommandRecord> Journal = new();
        internal WorldEffectSystem Effects;
        internal DisasterSystem Disasters;
        internal Ecosystem Ecosystem;
        internal object Species;
        internal ForesTycoon.Rules.SpeciesDefinition[] SpeciesDefinitions;
        internal ulong Tick;
        internal ForestryActionResult LastForestryAction;
        internal double Expenses;
        internal double RoadWeatherSeconds;
        internal IReadOnlyList<ActorSoundSample> MachineSounds = Array.Empty<ActorSoundSample>();
        internal ForestryAreaSummary LastForestryArea;
        internal bool Faulted;
        internal ulong ReplayedTicks;
        internal RuleValueBinding RuleValues;
        internal PresentationProfile Presentation = PresentationProfile.Default;
        internal DynamicsRuntime Dynamics;
        internal RuleEngine RuleEngine;
        internal string RuleProjectName = "ForesTycoon szabályrendszer";
        internal WorldScenario Scene;
        internal GameTuning Tuning = GameTuning.Default;
        internal WorldBehaviorPolicy Behaviors = new(WorldBehaviorPolicy.DefaultDocument());
        internal ForestCalendar Calendar = ForestCalendar.Default;
        internal EstateYear EstateYear = new(1, 0, 0, 0, 0, 0);
        internal int ConnectedCompartments;
        internal CareerProgress Career;
        internal (EstateYear Closed, EstateYear Opened)? YearClosing;
        internal CoverageVersion? PublishedCoverage;
        internal Dictionary<int, RoadMaintenanceState> RoadMaintenance = new();
        internal Queue<TrafficPassage> Passages = new();
        internal TrafficPassage ActivePassage;
        internal bool PendingForestRateRefresh;
        internal double ForestDebtSeconds;
        internal List<string> SceneProblems = new();
    }

    /// <summary>Half-done work belongs to the state it started on; its enumerators close over it.</summary>
    private void DropRunningWork()
    {
        updateWork?.Dispose(); updateWork = null;
        forestWork?.Dispose(); forestWork = null;
        supervisedWork?.Dispose(); supervisedWork = null;
    }
}
