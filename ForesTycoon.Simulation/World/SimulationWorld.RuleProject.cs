using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ForesTycoon.Rules;

namespace ForesTycoon;

partial class SimulationWorld
{
    // Compiled programs survive a world publication. Only this small indirection changes owner.
    private sealed class RuleValueBinding(SimulationWorld world)
    {
        internal SimulationWorld World = world;
        internal double ReadWorld(string key) => World.ReadWorldValue(key);
        internal double ReadRule(string key) => World.ReadRuleValue(key);
    }
    private ref RuleValueBinding ruleValues => ref state.RuleValues;

    internal PresentationProfile Presentation { get => state.Presentation; private set => state.Presentation = value; }
    private ref DynamicsRuntime dynamics => ref state.Dynamics;
    private ref RuleEngine ruleEngine => ref state.RuleEngine;
    internal RuleEngine RuleBook => ruleEngine;
    private ref string ruleProjectName => ref state.RuleProjectName;
    internal string ActiveRuleProjectName => ruleProjectName;
    internal RuleProject RuleProjectDocument => new() { Name = ruleProjectName,
        Presentation = Presentation.Capture(), Tuning = Tuning.ToValues(), Behaviors = BehaviorDocument, Dynamics = dynamics.Document,
        Rules = RuleEngine.Clone(ruleEngine.Rules), RemovedStarters = ruleEngine.RemovedStarters.ToList(), Fields = RuleEngine.CloneFields(ruleEngine.Fields),
        World = ruleProjectWorld == null ? null : RuleProject.FromJson(new RuleProject { World = ruleProjectWorld }.ToJson()).World };
    /// <summary>The world map of the active project: used by the next new world, never applied to the running one.</summary>
    private ref WorldScenario ruleProjectWorld => ref state.Scene;
    internal IReadOnlyDictionary<string, double> DynamicsValues => dynamics.Values;
    internal string DynamicsError => dynamics.LastError;
    internal double ReadRuleValue(string key) => key.StartsWith("stock.", StringComparison.Ordinal) ? dynamics.Read(key)
        : key.StartsWith("tuning.", StringComparison.Ordinal) && GameTuning.Spec(key[7..]) is TuningSpec spec ? Tuning[spec.Key] : ReadWorldValue(key);
    internal static RuleProject DefaultRuleProject()
    {
        return RuleProject.CreateDefault();
    }
    internal static void ValidateRuleProject(RuleProject project)
    {
        _ = PrepareRuleProject(project, _ => 0, prepareExecutables: false);
    }
    /// <summary>Fills absent lists; for the runtime also binds every hook the draft leaves out to an inactive graph.</summary>
    internal static void CompleteRuleProject(RuleProject project, bool forRuntime = false)
    {
        project.Rules ??= new(); project.Fields ??= new(); project.RemovedStarters ??= new();
        if (!forRuntime) return;
        var graphs = project.Behaviors.Graphs;
        foreach (var hook in WorldBehaviorPolicy.Hooks)
            if (!graphs.Any(g => g != null && g.Hook == hook.Id && g.Kind == hook.Kind && !g.ObjectId.HasValue))
                // Projects written before following was introduced have neither a value nor a hook.
                graphs.Add(hook.Id is "tuning.StandstillGap" or "tuning.FollowingTime" or "tuning.FollowingAcceleration"
                    or "tuning.ComfortableBraking" or "tuning.LateralAcceleration" && project.Tuning?.ContainsKey(hook.Id[7..]) != true
                    ? RuleProject.DefaultGraph(hook) : WorldBehaviorPolicy.InactiveGraph(hook));
    }
    internal static RuleProject NormalizeRuleProject(RuleProject project)
    {
        var prepared = PrepareRuleProject(project, _ => 0, prepareExecutables: false);
        prepared.Document.Tuning = prepared.Tuning.ToValues();
        return prepared.Document;
    }
    private static (RuleProject Document, GameTuning Tuning, DynamicsRuntime Dynamics, WorldBehaviorPolicy Policy, RuleEngine Engine)
        PrepareRuleProject(RuleProject project, Func<string, double> readWorld, Func<string, double> readRule = null, bool prepareExecutables = true)
    {
        ArgumentNullException.ThrowIfNull(project);
        var copy = project.Clone();
        if (!copy.HasCurrentHeader() || string.IsNullOrWhiteSpace(copy.Name)) throw new InvalidDataException("Ismeretlen vagy hiányos szabályprojekt.");
        copy.World?.Validate();
        foreach (var species in copy.World?.Species ?? new()) _ = ShapeOverride(species);
        CompleteRuleProject(copy, forRuntime: true);
        _ = new PresentationProfile(copy.Presentation);
        var tuning = GameTuning.FromOverrides(copy.Tuning);
        var runtime = new DynamicsRuntime(copy.Dynamics, RuleWorldFields, readWorld);
        var keys = DynamicsRuntime.Keys(copy.Dynamics, RuleWorldFields);
        if (copy.World != null)
            foreach (var goal in copy.World.Missions)
                if (!keys.Contains(goal.Metric))
                    throw new InvalidDataException($"{goal.Title}: ismeretlen küldetésmutató ({goal.Metric}).");
        var policy = new WorldBehaviorPolicy(copy.Behaviors, keys, runtime.Read, prepareExecutables);
        var engine = new RuleEngine(copy.Rules, copy.Fields, copy.Dynamics.Stocks.Select(s => s.Id), readRule ?? (_ => 0), prepareExecutables) { RemovedStarters = copy.RemovedStarters };
        return (copy, tuning, runtime, policy, engine);
    }
    internal SetRuleProjectCommand QueueRuleProject(RuleProject project)
    {
        var command = new SetRuleProjectCommand(project);
        Enqueue(command);
        return command;
    }
    private void ApplyRuleProject(RuleProject project)
    {
        var next = PrepareRuleProject(project, ruleValues.ReadWorld, ruleValues.ReadRule);
        SimulationWork.Complete(next.Engine.PreserveWork(ruleEngine, this));
        InstallRuleProject(next);
    }

    private void InstallRuleProject((RuleProject Document, GameTuning Tuning, DynamicsRuntime Dynamics, WorldBehaviorPolicy Policy, RuleEngine Engine) next)
    {
        if (UpdatePending) throw new InvalidOperationException("A rule project is applied at a complete tick boundary.");
        if (dynamics != null) next.Dynamics.Preserve(dynamics);
        next.Policy.Controllers.PreserveUnchanged(behaviorPolicy.Controllers);
        bool refresh = ruleEngine == null || GrowthSignature(ruleEngine.Rules) != GrowthSignature(next.Engine.Rules)
            || ResponseSignature(behaviorPolicy.Document) != ResponseSignature(next.Policy.Document);
        Presentation = new PresentationProfile(next.Document.Presentation);
        dynamics = next.Dynamics; behaviorPolicy = next.Policy; ruleEngine = next.Engine; ruleProjectName = next.Document.Name;
        wildlife.InvalidateRules();
        // A rules-only project keeps the running scene (its map and missions); a project with a world replaces it.
        ruleProjectWorld = next.Document.World ?? ruleProjectWorld;
        if (next.Document.World != null) worldSpeciesDefinitions = next.Document.World.Species?.ToArray();
        // Refresh terrain colours and the truck binding together on a live project change.
        SceneResources?.BindQueries();
        // Species numbers are world content the rules read; a project change installs them for the whole process.
        var previousSpecies = ForestSpeciesBook.CaptureContext();
        worldSpecies = ForestSpeciesBook.Apply(SpeciesEdits(ruleProjectWorld ?? (worldSpeciesDefinitions == null ? null : new WorldScenario { Species = worldSpeciesDefinitions.ToList() })));
        refresh |= !ReferenceEquals(previousSpecies, worldSpecies);
        // Springs are part of the hydrology the rules run: a project change moves, adds or stops them at once.
        Environment.Springs = ruleProjectWorld?.Springs;
        BindBehaviors(); ApplyTuning(next.Tuning);
        if (refresh) { pendingForestRateRefresh = true; Environment.InvalidateVegetation(); }
        LastRuleSample = "Szabályprojekt alkalmazva; a következő események ezt futtatják.";
    }

    /// <summary>A fresh estate under this world's compiled rules, for a trial that starts over; only one of the two may run on.</summary>
    internal SimulationWorld Restarted(TerrainMap map, GameTuning tuning = null)
    {
        var next = new SimulationWorld(map, EcologyTime.DefaultGameSecondsPerYear, SoilLandscapeDefinition.Default, ClimateDefinition.Default, deferRules: true);
        next.Presentation = Presentation; next.dynamics = dynamics; next.behaviorPolicy = behaviorPolicy; next.ruleEngine = ruleEngine;
        next.ruleProjectName = ruleProjectName;
        // The compiled programs read values through this binding, so it goes along and points at the running world.
        next.ruleValues = ruleValues; ruleValues.World = next;
        next.BindBehaviors(); next.ApplyTuning(tuning ?? Tuning);
        return next;
    }

    private IEnumerable<int> ApplyRuleProjectWork(RuleProject project) => CompileProjectWork(() => project);
    private IEnumerable<int> ApplyRuleProjectJsonWork(string json) => CompileProjectWork(() => RuleProject.FromJson(json));
    private IEnumerable<int> CompileProjectWork(Func<RuleProject> source)
    {
        var preparing = Task.Run(() => {
            var project = source();
            return PrepareRuleProject(project, ruleValues.ReadWorld, ruleValues.ReadRule);
        });
        while (SimulationWork.TaskPending(preparing)) yield return SimulationWork.Wait();
        var next = preparing.GetAwaiter().GetResult();
        foreach (int unit in next.Engine.PreserveWork(ruleEngine, this)) yield return unit;
        InstallRuleProject(next);
    }

    private static string ResponseSignature(BehaviorModel model) => System.Text.Json.JsonSerializer.Serialize(model.Graphs.Where(g => EcologyResponseProgram.Hooks.Any(h => h.Id == g.Hook && h.Kind == g.Kind)));
    private static string GrowthSignature(IEnumerable<WorldRule> rules) => System.Text.Json.JsonSerializer.Serialize(rules.Where(r => r.Schedule == "growth"));

    private void InitializeRuleProject()
    {
        dynamics = new(new DynamicsModel(), RuleWorldFields, ruleValues.ReadWorld);
        ApplyRuleProject(DefaultRuleProject());
    }
}
