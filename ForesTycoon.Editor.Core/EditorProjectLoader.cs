using System;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

/// <summary>Reopens repairable editor drafts of the current project version.</summary>
internal static class EditorProjectLoader
{
    /// <summary>Import and reopening accept the same templates, so a saved library can always be opened again.</summary>
    internal static bool ValidTemplate(RuleTemplate template) => template is { Id: not null, Name: not null }
        && (template.Graph != null || template.Controller != null)
        && (template.Graph == null || !InvalidGraph(template.Graph)) && (template.Controller == null || !InvalidController(template.Controller));
    private static bool InvalidGraph(BehaviorGraph graph) => graph == null || graph.Id == null || graph.Name == null || InvalidNodes(graph);
    private static bool InvalidNodes(BehaviorGraph graph) => graph.Nodes == null || graph.Nodes.Count > AuthoringOperations.GraphNodeLimit
        || graph.Nodes.Any(n => n == null || n.Id == null || n.Name == null || !Enum.IsDefined(n.Operation) || !float.IsFinite(n.X) || !float.IsFinite(n.Y));
    private static bool InvalidController(BehaviorController c) => c == null || c.Id == null || c.Name == null
        || c.Kind is not ("forwarder" or "processor" or "truck") || c.States == null || c.States.Count > AuthoringOperations.ControllerStateLimit
        || c.States.Any(s => s == null || s.Id == null || s.Name == null || !Enum.IsDefined(s.Action) || !float.IsFinite(s.X) || !float.IsFinite(s.Y)
            || s.Transitions == null || s.Transitions.Count > AuthoringOperations.TransitionLimit || s.Transitions.Any(t => t == null || t.Target == null
                || t.Conditions == null || t.Conditions.Count > AuthoringOperations.ConditionLimit || t.Conditions.Any(x => x == null || !Enum.IsDefined(x.Trigger))));

    internal static RuleProject Prepare(RuleProject project)
    {
        if (project != null && project.Schema == "forest-rule-project" && project.Version < RuleProject.CurrentVersion)
            throw new InvalidDataException($"A projekt régebbi formátumú ({project.Version}. verzió, a mostani a {RuleProject.CurrentVersion}.), ezért ez a program nem tudja megnyitni.");
        if (project == null || !project.HasCurrentHeader() || project.Behaviors.Controllers == null || project.Behaviors.Controllers.Count > 512
            || project.Dynamics?.Stocks == null || project.Dynamics.Stocks.Count > 256 || project.Dynamics.Flows == null || project.Dynamics.Flows.Count > 512
            || project.Authoring != null && (project.Authoring.Entries == null || project.Authoring.Templates == null || project.Authoring.Entries.Count > 2048 || project.Authoring.Templates.Count > AuthoringOperations.TemplateLimit
                || project.Authoring.Entries.Any(e => e.Value == null || e.Value.Notes == null) || !project.Authoring.Templates.All(ValidTemplate)))
            throw new InvalidDataException("Hiányos vagy túl nagy szerkesztési projekt.");
        static bool InvalidEffect(RuleEffect effect) => effect == null || effect.Target == null || effect.Formula == null
            || effect.Computation != null && InvalidNodes(effect.Computation)
            || effect.Influence is { } influence && (influence.Terms == null || influence.Terms.Any(t => t == null
                || t.Conditions == null || t.Conditions.Contains(null) || t.Factors == null || t.Factors.Contains(null)));
        if (project.Behaviors.Graphs.Any(InvalidGraph)
            || project.Dynamics.Stocks.Any(s => s == null || s.Id == null || s.Name == null || s.Unit == null)
            || project.Dynamics.Flows.Any(f => f == null || f.Id == null || f.Name == null || f.From == null || f.To == null
                || f.Rate == null || InvalidNodes(f.Rate) || f.Rate.Hook != "flow." + f.Id || f.Rate.Kind != "dynamics")
            || project.Behaviors.Controllers.Any(InvalidController)
            || project.Fields?.Contains(null) == true
            || project.Rules?.Any(r => r == null || r.Id == null || r.Name == null || r.Scope == null || r.Condition == null
                || r.ConditionGraph != null && InvalidNodes(r.ConditionGraph) || r.Effects == null || r.Effects.Any(InvalidEffect)) == true)
            throw new InvalidDataException("Hibás szerkesztési objektum vagy nem támogatott kötés.");
        // Check a copy against current hooks; reopening a draft must not compile it.
        project = project.Clone();
        project.World?.PrepareCollections();
        SimulationWorld.CompleteRuleProject(project);
        foreach (var graph in project.Behaviors.Graphs)
            if (!WorldBehaviorPolicy.Hooks.Any(h => h.Id == graph.Hook && h.Kind == graph.Kind))
                throw new InvalidDataException($"Nem támogatott kötés: {graph.Hook} ({graph.Kind}). Gráf: {graph.Name} [{graph.Id}].");
        // Missing ports, expression cycles and incomplete outputs can be reopened and repaired.
        // The runtime compiler still rejects them at publish/apply time.
        return project;
    }
}
