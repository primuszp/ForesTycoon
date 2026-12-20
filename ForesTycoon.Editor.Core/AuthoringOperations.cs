#nullable enable
using System;
using System.IO;
using System.Linq;
using ForesTycoon.Rules;

namespace ForesTycoon.Editor.Core;

internal static class AuthoringOperations
{
    internal const int GraphNodeLimit = 256;
    internal const int ControllerStateLimit = 128, TransitionLimit = 64, ConditionLimit = 16, TemplateLimit = 1024;
    internal static RuleTemplate Template(BehaviorGraph graph) => new() { Id = Guid.NewGuid().ToString("N"), Name = graph.Name,
        Graph = new BehaviorModel { Graphs = new() { graph } }.Clone().Graphs[0] };
    internal static RuleTemplate Template(BehaviorController controller) => new() { Id = Guid.NewGuid().ToString("N"), Name = controller.Name,
        Controller = new BehaviorModel { Controllers = new() { controller } }.Clone().Controllers[0] };

    internal static RuleTemplate PrepareInstance(RuleTemplate template, ulong? objectId)
    {
        if (template.Graph is { } graph) {
            var copy = new BehaviorModel { Graphs = new() { graph } }.Clone().Graphs[0];
            copy.Id = Guid.NewGuid().ToString("N"); copy.ObjectId = objectId; copy.Name = template.Name;
            return new() { Name = template.Name, Graph = copy };
        } else if (template.Controller is { } controller) {
            var copy = new BehaviorModel { Controllers = new() { controller } }.Clone().Controllers[0];
            copy.Id = Guid.NewGuid().ToString("N"); copy.ObjectId = objectId; copy.Name = template.Name;
            return new() { Name = template.Name, Controller = copy };
        } else throw new InvalidDataException("A sablonhoz nincs gráf.");
    }

    internal static void InstallInstance(BehaviorModel model, RuleTemplate instance)
    {
        if (instance.Graph is { } graph) {
            model.Graphs.RemoveAll(g => g.Hook == graph.Hook && g.Kind == graph.Kind && g.ObjectId == graph.ObjectId);
            model.Graphs.Add(graph);
        } else if (instance.Controller is { } controller) {
            model.Controllers.RemoveAll(c => c.Kind == controller.Kind && c.ObjectId == controller.ObjectId);
            model.Controllers.Add(controller);
        } else throw new InvalidDataException("A sablonhoz nincs gráf.");
    }
    internal static string[] StockConsumers(RuleProject document, string stock)
    {
        string key = "stock." + stock;
        bool Reads(BehaviorGraph? graph) => graph?.Nodes.Any(n => n.Operation == BehaviorOperation.NamedValue && n.Key == key) == true;
        return document.Dynamics.Flows.Where(f => f.From == stock || f.To == stock || Reads(f.Rate)).Select(f => f.Name)
            .Concat(document.Behaviors.Graphs.Where(Reads).Select(g => g.Name))
            .Concat(document.Rules.Where(r => RuleFieldAnalysis.Reads(r).Contains(key)).Select(r => r.Name))
            .Concat(document.World?.Missions.Where(m => m.Metric == key).Select(m => m.Title) ?? Enumerable.Empty<string>())
            .Distinct().ToArray();
    }
}
