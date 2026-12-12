using System;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

/// <summary>Reopens repairable editor drafts using the same version migrations as the game.</summary>
internal static class EditorProjectLoader
{
    internal static RuleProject Prepare(RuleProject project)
    {
        if (project == null || project.Schema != "forest-rule-project" || project.Version < 1 || project.Version > RuleProject.CurrentVersion || project.Name == null
            || project.Tuning == null
            || project.Behaviors?.Graphs == null || project.Behaviors.Graphs.Count > 512 || project.Behaviors.Controllers == null || project.Behaviors.Controllers.Count > 512
            || project.Dynamics?.Stocks == null || project.Dynamics.Stocks.Count > 256 || project.Dynamics.Flows == null || project.Dynamics.Flows.Count > 512
            || project.Authoring != null && (project.Authoring.Entries == null || project.Authoring.Templates == null || project.Authoring.Entries.Count > 2048 || project.Authoring.Templates.Count > 1024
                || project.Authoring.Entries.Any(e => e.Value == null || e.Value.Notes == null) || project.Authoring.Templates.Any(t => t == null || t.Name == null || t.Id == null || t.Graph == null && t.Controller == null)))
            throw new InvalidDataException("Hiányos vagy túl nagy szerkesztési projekt.");
        static bool InvalidNodes(BehaviorGraph graph) => graph.Nodes == null || graph.Nodes.Count > AuthoringOperations.GraphNodeLimit
            || graph.Nodes.Any(n => n == null || n.Id == null || n.Name == null || !Enum.IsDefined(n.Operation) || !float.IsFinite(n.X) || !float.IsFinite(n.Y));
        static bool InvalidController(BehaviorController c) => c == null || c.Id == null || c.Name == null
            || c.Kind is not ("forwarder" or "processor" or "truck") || c.States == null || c.States.Count > 128
            || c.States.Any(s => s == null || s.Id == null || s.Name == null || !Enum.IsDefined(s.Action) || !float.IsFinite(s.X) || !float.IsFinite(s.Y)
                || s.Transitions == null || s.Transitions.Count > 64 || s.Transitions.Any(t => t == null || t.Target == null
                    || t.Conditions == null || t.Conditions.Count > 16 || t.Conditions.Any(x => x == null || !Enum.IsDefined(x.Trigger))));
        static bool InvalidEffect(RuleEffect effect) => effect == null || effect.Target == null || effect.Formula == null
            || effect.Computation != null && InvalidNodes(effect.Computation)
            || effect.Influence is { } influence && (influence.Terms == null || influence.Terms.Any(t => t == null
                || t.Conditions == null || t.Conditions.Contains(null) || t.Factors == null || t.Factors.Contains(null)));
        if (project.Behaviors.Graphs.Any(g => g == null || g.Id == null || g.Name == null || InvalidNodes(g))
            || project.Dynamics.Stocks.Any(s => s == null || s.Id == null || s.Name == null || s.Unit == null)
            || project.Dynamics.Flows.Any(f => f == null || f.Id == null || f.Name == null || f.From == null || f.To == null
                || f.Rate == null || InvalidNodes(f.Rate) || f.Rate.Hook != "flow." + f.Id || f.Rate.Kind != "dynamics")
            || project.Behaviors.Controllers.Any(InvalidController)
            || project.Authoring?.Templates.Any(t => t.Graph != null && InvalidNodes(t.Graph) || t.Controller != null && InvalidController(t.Controller)) == true
            || project.Fields?.Contains(null) == true
            || project.Rules?.Any(r => r == null || r.Id == null || r.Name == null || r.Scope == null || r.Condition == null
                || r.ConditionGraph != null && InvalidNodes(r.ConditionGraph) || r.Effects == null || r.Effects.Any(InvalidEffect)) == true)
            throw new InvalidDataException("Hibás szerkesztési objektum vagy nem támogatott kötés.");
        // Migrate a copy before checking current hooks; reopening a draft must not compile it.
        project = project.Clone();
        project.World?.PrepareCollections();
        SimulationWorld.MigrateRuleProject(project);
        foreach (var graph in project.Behaviors.Graphs)
            if (!WorldBehaviorPolicy.Hooks.Any(h => h.Id == graph.Hook && h.Kind == graph.Kind))
                throw new InvalidDataException($"Nem támogatott kötés: {graph.Hook} ({graph.Kind}). Gráf: {graph.Name} [{graph.Id}].");
        // Missing ports, expression cycles and incomplete outputs can be reopened and repaired.
        // The runtime compiler still rejects them at publish/apply time.
        return project;
    }
}
